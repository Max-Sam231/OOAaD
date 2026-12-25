using System.Text.Json;
using App;
using App.Scopes;
using NSubstitute;
using SpaceBattle.Lib;
using Xunit;

namespace SpaceBattle.Test
{
    public class RulesParserStateRefactoringTests : IDisposable
    {
        private readonly object _baseScope;

        public RulesParserStateRefactoringTests()
        {
            new InitCommand().Execute();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
            var rootScope = Ioc.Resolve<object>("IoC.Scope.Current");
            _baseScope = Ioc.Resolve<object>("IoC.Scope.Create", rootScope);
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", _baseScope).Execute();

            new RegisterIoCDependencySnapshotCodecs().Execute();
            new RegisterIoCDependencyMacroCommand().Execute();
            new RegisterIoCDependencyGameRules().Execute();
            Ioc.Resolve<ICommand>(
                "IoC.Register",
                "Commands.Empty",
                (Func<object[], object>)(_ => Substitute.For<ICommand>())).Execute();
        }

        public void Dispose()
        {
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

        [Fact]
        public void SnapshotValueCodecs_TryWriteAndRead_PreserveNullObjectAndDispatchSemantics()
        {
            var codecs = new SnapshotValueCodecs();
            codecs.Add(
                typeof(int),
                value => JsonSerializer.SerializeToElement((int)value),
                element => element.GetInt32());

            Assert.False(codecs.TryWrite(null, out var nullWritten));
            Assert.Null(nullWritten);

            Assert.False(codecs.TryWrite("unregistered", out var unknownWritten));
            Assert.Null(unknownWritten);

            Assert.True(codecs.TryWrite(42, out var intWritten));
            Assert.NotNull(intWritten);
            Assert.Equal(typeof(int).FullName, intWritten!["type"].GetString());
            Assert.Equal(42, intWritten["value"].GetInt32());
            Assert.Equal(42, codecs.Read(intWritten));

            var missingType = new Dictionary<string, JsonElement>
            {
                ["value"] = JsonSerializer.SerializeToElement(1),
            };
            var missingValue = new Dictionary<string, JsonElement>
            {
                ["type"] = JsonSerializer.SerializeToElement(typeof(int).FullName),
            };
            var unknownType = new Dictionary<string, JsonElement>
            {
                ["type"] = JsonSerializer.SerializeToElement("Missing.Type"),
                ["value"] = JsonSerializer.SerializeToElement(1),
            };

            var exType = Assert.Throws<InvalidOperationException>(() => codecs.Read(missingType));
            var exValue = Assert.Throws<InvalidOperationException>(() => codecs.Read(missingValue));
            var exUnknown = Assert.Throws<InvalidOperationException>(() => codecs.Read(unknownType));

            Assert.Equal("The snapshot contains a value that cannot be read.", exType.Message);
            Assert.Equal("The snapshot contains a value that cannot be read.", exValue.Message);
            Assert.Equal("The snapshot contains a value that cannot be read.", exUnknown.Message);

            var item = codecs.ReadItem(new Dictionary<string, Dictionary<string, JsonElement>>
            {
                ["Speed"] = intWritten,
            });
            Assert.Equal(42, item["Speed"]);
            Assert.Empty(codecs.ReadItem(new Dictionary<string, Dictionary<string, JsonElement>>()));
        }

        [Fact]
        public void GameRulesTextBuilder_ClauseParsers_PreservePriorityMergingAndOrderBroadcast()
        {
            var builder = new GameRulesTextBuilder();
            var parser = new GameRulesParserBuilder(new TopologicalOrderBuilder());

            var rulesText = """
            В игре есть Корабль, Астероид

            BurnFuel до Move
            Корабль может Лететь, Стрелять, Лететь
            Корабль может Стрелять, Тормозить
            Лететь включает Move, BurnFuel
            Тормозить включает Move, BurnFuel, Commands.Stop
            Стрелять включает Macro.SpawnTorpedo
            """;

            var config = parser.Parse(builder.Translate(rulesText, "3.1.0"));

            Assert.Equal("3.1.0", config.Version);
            Assert.Equal(
                "Лететь,Стрелять,Тормозить",
                config.Templates["Корабль"]["AllowedActions"]["value"].GetString());
            Assert.Empty(config.Templates["Астероид"]);

            var fly = Assert.Single(config.Actions, a => a.Name == "Лететь");
            Assert.Equal(new[] { "Commands.BurnFuel", "Commands.Move" }, fly.OrderedSteps);

            var brake = Assert.Single(config.Actions, a => a.Name == "Тормозить");
            Assert.Equal(new[] { "Commands.BurnFuel", "Commands.Move", "Commands.Stop" }, brake.OrderedSteps);

            var shoot = Assert.Single(config.Actions, a => a.Name == "Стрелять");
            Assert.Equal(new[] { "Macro.SpawnTorpedo" }, shoot.OrderedSteps);
        }

        [Theory]
        [InlineData("Корабль может Лететь", "rulesText")]
        [InlineData("В игре есть Корабль\nЛететь включает Move\nЛететь включает BurnFuel", "rulesText")]
        [InlineData("В игре есть Корабль\nFoo до Bar", "rulesText")]
        [InlineData("Неизвестная строка", "rulesText")]
        [InlineData("В игре есть", "rulesText")]
        [InlineData("А может Б может В", "rulesText")]
        [InlineData("А включает Б включает В", "rulesText")]
        [InlineData("А до Б до В", "rulesText")]
        public void GameRulesTextBuilder_ClauseErrors_PreserveArgumentExceptionParamName(string text, string expectedParam)
        {
            var builder = new GameRulesTextBuilder();
            var ex = Assert.Throws<ArgumentException>(() => builder.Translate(text));
            Assert.Equal(expectedParam, ex.ParamName);
        }

        [Fact]
        public void GameRulesTextBuilder_EmptyListElement_ThrowsArgumentException()
        {
            var builder = new GameRulesTextBuilder();
            Assert.Throws<ArgumentException>(() => builder.Translate("В игре есть Корабль, "));
        }

        [Fact]
        public void GameRulesParserBuilder_RootKindError_PreservesJsonParamName()
        {
            var parser = new GameRulesParserBuilder(new TopologicalOrderBuilder());
            var ex = Assert.Throws<ArgumentException>(() => parser.Parse("[]"));
            Assert.Equal("json", ex.ParamName);
        }

        [Fact]
        public void GameRulesParserBuilder_OptionalFieldsEmptyOrderAndMacroEdges_PreserveSemantics()
        {
            var parser = new GameRulesParserBuilder(new TopologicalOrderBuilder());
            var json = """
            {
              "version": "1.2.3",
              "victory_target": "Dreadnought",
              "collisions": {
                "Zebra.Alpha": "Commands.Collision.ZA",
                "Alpha.Beta": "Commands.Collision.AB"
              },
              "entities": [],
              "actions": {
                "First": { "steps": ["Commands.A", "Macro.External"], "order": [] },
                "Second": { "steps": ["Macro.First"] }
              }
            }
            """;

            var config = parser.Parse(json);

            Assert.Equal("Dreadnought", config.VictoryTarget);
            Assert.Equal("Commands.Collision.ZA", config.Collisions["Alpha.Zebra"]);
            Assert.Equal("Commands.Collision.AB", config.Collisions["Alpha.Beta"]);
            Assert.Equal(new[] { "Commands.A", "Macro.External" }, config.Actions[0].OrderedSteps);
            Assert.Equal(new[] { "Macro.First" }, config.Actions[1].OrderedSteps);
        }

        [Fact]
        public void TopologicalOrderBuilder_DeterministicOrderDuplicateEdgesAndErrors_ArePreserved()
        {
            var sorter = new TopologicalOrderBuilder();

            var ordered = sorter.SortActionSteps(
                "Move",
                new[] { "D", "B", "C", "A" },
                new[] { "A before B", "A before B", "A before C", "B before D", "C before D" });
            Assert.Equal(new[] { "A", "B", "C", "D" }, ordered);

            var cycleEx = Assert.Throws<InvalidOperationException>(
                () => sorter.SortActionSteps(
                    "Cycle",
                    new[] { "Tail", "A", "B" },
                    new[] { "Tail before A", "A before B", "B before A" }));
            Assert.Contains("A", cycleEx.Message);
            Assert.Contains("B", cycleEx.Message);
            Assert.DoesNotContain("Tail", cycleEx.Message);

            var selfLoopEx = Assert.Throws<InvalidOperationException>(
                () => sorter.Sort("Self", new[] { "A" }, new[] { ("A", "A") }));
            Assert.Contains("Self-loop detected on 'A'", selfLoopEx.Message);

            var missingNodeEx = Assert.Throws<ArgumentException>(
                () => sorter.Sort("Miss", new[] { "A" }, new[] { ("A", "Z") }));
            Assert.Equal("edges", missingNodeEx.ParamName);
        }

        [Fact]
        public void RegisterGameRulesCommand_MinimalAndFullConfigs_PreserveConditionalRegistrations()
        {
            var minimalScope = Ioc.Resolve<object>("IoC.Scope.Create", _baseScope);
            var reindexCalls = new List<int>();

            new InSeparateScopeCommand(
                minimalScope,
                new DelegatingCommand(() =>
                {
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Game.State.Reindex",
                        (Func<object[], object>)(args => new DelegatingCommand(() => reindexCalls.Add((int)args[0])))).Execute();

                    var minimalConfig = Ioc.Resolve<GameRulesConfig>(
                        "Game.Rules.Parse",
                        "{\"version\":\"1.0.0\",\"entities\":[],\"actions\":{}}");
                    new RegisterGameRulesCommand(minimalConfig).Execute();

                    Assert.Equal("1.0.0", Ioc.Resolve<string>("Game.Rules.Version"));
                    Assert.Equal("Ship", Ioc.Resolve<string>("Game.Victory.TargetType"));
                    Assert.Empty(reindexCalls);
                })).Execute();

            var fullScope = Ioc.Resolve<object>("IoC.Scope.Create", _baseScope);
            var fullReindex = 0;

            new InSeparateScopeCommand(
                fullScope,
                new DelegatingCommand(() =>
                {
                    new RegisterIoCDependencyGameObjectRepository().Execute();
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Game.State.Reindex",
                        (Func<object[], object>)(args => new DelegatingCommand(() => fullReindex = (int)args[0]))).Execute();

                    var fullJson = """
                    {
                      "version": "2.1.0",
                      "victory_target": "Carrier",
                      "templates": {
                        "Probe": {
                          "Speed": { "type": "System.Int32", "value": 7 }
                        }
                      },
                      "collisions": {
                        "Probe.Ship": "Commands.Empty"
                      },
                      "entities": [
                        {
                          "id": 5,
                          "properties": {
                            "Speed": { "type": "System.Int32", "value": 9 }
                          }
                        }
                      ],
                      "actions": {
                        "Ping": { "steps": ["Commands.Empty"] }
                      }
                    }
                    """;

                    var fullConfig = Ioc.Resolve<GameRulesConfig>("Game.Rules.Parse", fullJson);
                    new RegisterGameRulesCommand(fullConfig).Execute();

                    Assert.Equal("Carrier", Ioc.Resolve<string>("Game.Victory.TargetType"));
                    Assert.Equal(7, Ioc.Resolve<IDictionary<string, object>>("Game.Entity.Template.Probe")["Speed"]);
                    Assert.Equal(7, Ioc.Resolve<IDictionary<string, object>>("Game.Entity.Template.Resolve", "Probe")["Speed"]);
                    Assert.Empty(Ioc.Resolve<IDictionary<string, object>>("Game.Entity.Template.Resolve", "Missing"));
                    Assert.Equal(6, fullReindex);
                })).Execute();
        }
    }
}
