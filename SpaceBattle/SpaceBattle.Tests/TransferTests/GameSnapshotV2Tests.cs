using System.Text.Json;
using App;
using App.Scopes;
using NSubstitute;
using SpaceBattle.Lib;
using Xunit;
using SpaceBattle.Server.Api;
using SpaceBattle.Server.Transfer;

namespace SpaceBattle.Test
{
    [Collection("Benchmarks")]
    public class GameSnapshotV2Tests : IDisposable
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private readonly object _rootScope;
        private readonly object _serverScope;
        private readonly List<Exception> _exceptions = new List<Exception>();

        public GameSnapshotV2Tests()
        {
            try
            {
                _ = Ioc.Resolve<object>("IoC.Scope.Current");
            }
            catch
            {
                new InitCommand().Execute();
            }

            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
            _rootScope = Ioc.Resolve<object>("IoC.Scope.Current");
            _serverScope = Ioc.Resolve<object>("IoC.Scope.Create", _rootScope);

            var connections = new GameConnectionRegistry();
            var baseInitializer = new DelegatingCommand(() =>
            {
                new RegisterIoCDependencySnapshotCodecs().Execute();
                new RegisterIoCDependencyAdapter(typeof(IMovingObject)).Execute();
                new RegisterIoCDependencyAdapter(typeof(IRotatingObject)).Execute();
                new RegisterIoCDependencyMoveCommand().Execute();
                new RegisterIoCDependencyRotateCommand().Execute();
                new RegisterIoCDependencyCommandInjectable().Execute();
                new RegisterIoCDependencyMacroCommand().Execute();
                new RegisterIoCDependencyAuthorizeCommand().Execute();
                new RegisterIoCDependencyGameRules().Execute();
                RegisterIoCDependencyTransferableGame.RegisterQuarantineDefaults(TimeSpan.FromMilliseconds(10));
                Ioc.Resolve<ICommand>(
                    "IoC.Register",
                    "Commands.Empty",
                    (Func<object[], object>)(_ => new DelegatingCommand(() => { }))).Execute();
                new RegisterIoCDependencyEndpointGameBase(
                    connections,
                    (_, ex) =>
                    {
                        lock (_exceptions)
                        {
                            _exceptions.Add(ex);
                        }
                    }).Execute();
            });

            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", _serverScope).Execute();
            new RegisterIoCDependencyEndpoint().Execute();
            new RegisterIoCDependencyServerThread().Execute();
            Ioc.Resolve<ICommand>(
                "IoC.Register",
                "Exception.Handle",
                (Func<object[], object>)(args => new DelegatingCommand(() =>
                {
                    lock (_exceptions)
                    {
                        _exceptions.Add((Exception)args[1]);
                    }
                }))).Execute();
            new RegisterIoCDependencyScopeHierarchy(_rootScope, baseInitializer).Execute();
            new RegisterIoCDependencyTransferableGame().Execute();
        }

        public void Dispose()
        {
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

        [Fact]
        public void ActiveActionRegistry_RegisterUnregisterDrainByItemDrainByPropertyAndDrainAll_WorkCorrectly()
        {
            var registry = new ActiveActionRegistry();
            var inj1 = Substitute.For<ICommandInjecting>();
            var inj1Replacement = Substitute.For<ICommandInjecting>();
            var inj2 = Substitute.For<ICommandInjecting>();
            var inj3 = Substitute.For<ICommandInjecting>();

            Assert.Throws<ArgumentNullException>(() => registry.Register(null!, inj1));
            Assert.Throws<ArgumentException>(() => registry.Register(new ActiveActionDescriptor { BridgeId = "", ActionType = "A" }, inj1));
            Assert.Throws<ArgumentException>(() => registry.Register(new ActiveActionDescriptor { BridgeId = "b1", ActionType = "" }, inj1));
            Assert.Throws<ArgumentNullException>(() => registry.Register(new ActiveActionDescriptor { BridgeId = "b1", ActionType = "A" }, null!));
            Assert.Throws<ArgumentException>(() => registry.Unregister(" "));
            Assert.Throws<ArgumentNullException>(() => registry.Drain(1, null!));

            Assert.Empty(registry.Active);
            Assert.Empty(registry.DrainAll());

            var d1 = new ActiveActionDescriptor { BridgeId = "b1", GameItemId = 1, ActionType = "Macro.Move", PropertyKey = "MoveCommand" };
            var d2 = new ActiveActionDescriptor { BridgeId = "b2", GameItemId = 1, ActionType = "Macro.Rotate", PropertyKey = "RotateCommand" };
            var d3 = new ActiveActionDescriptor { BridgeId = "b3", GameItemId = 2, ActionType = "Macro.Move", PropertyKey = "MoveCommand" };

            registry.Register(d1, inj1);
            registry.Register(d1, inj1Replacement);
            registry.Register(d2, inj2);
            registry.Register(d3, inj3);

            Assert.Equal(3, registry.Active.Count);
            Assert.False(registry.Unregister("missing"));

            var propDrained = registry.Drain(1, "MoveCommand");
            Assert.Equal(new[] { inj1Replacement }, propDrained);
            Assert.Equal(2, registry.Active.Count);

            var itemDrained = registry.Drain(1);
            Assert.Equal(new[] { inj2 }, itemDrained);
            Assert.Single(registry.Active);

            Assert.True(registry.Unregister("b3"));
            Assert.Empty(registry.Active);

            registry.Register(d3, inj3);
            Assert.Equal(new[] { inj3 }, registry.DrainAll());
            Assert.Empty(registry.Active);
        }

        [Fact]
        public void GameSnapshotBuilder_ThrowsWhenTransactionIsActive()
        {
            var rulesJson = """{"version":"1.0.0","entities":[],"actions":{}}""";
            var thread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            var game = Ioc.Resolve<TransferableGame>("Game.Create.Transferable", thread, 4, "Declarative", "g-tx", rulesJson);

            game.Transactions.Begin();
            try
            {
                SnapshotValueCodecs codecs = null!;
                new InSeparateScopeCommand(
                    game.Scope,
                    new DelegatingCommand(() => codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs"))).Execute();

                Assert.Throws<InvalidOperationException>(() => GameSnapshotBuilder.Build(game, codecs));
            }
            finally
            {
                game.Transactions.Rollback();
            }
        }

        [Theory]
        [InlineData("{\"schema_version\":1,\"game_id\":\"g1\",\"rules\":\"Standard\",\"command_limit\":1}")]
        [InlineData("{\"game_id\":null,\"rules\":\"Standard\",\"command_limit\":1}")]
        [InlineData("{\"game_id\":\" \",\"rules\":\"Standard\",\"command_limit\":1}")]
        [InlineData("{\"game_id\":\"g1\",\"rules_version\":\"\",\"rules\":\"Standard\",\"command_limit\":1}")]
        [InlineData("{\"game_id\":\"g1\",\"rules\":\"Standard\",\"rules_config\":null,\"command_limit\":1}")]
        [InlineData("{\"game_id\":\"g1\",\"rules\":\"Standard\",\"current_step\":-1,\"command_limit\":1}")]
        [InlineData("{\"game_id\":\"g1\",\"rules\":\"Standard\",\"next_entity_id\":0,\"command_limit\":1}")]
        [InlineData("{\"game_id\":\"g1\",\"rules\":\"Standard\",\"command_limit\":1,\"players\":null}")]
        [InlineData("{\"game_id\":\"g1\",\"rules\":\"Standard\",\"command_limit\":1,\"players\":[\" \"]}")]
        [InlineData("{\"game_id\":\"g1\",\"rules\":\"Standard\",\"command_limit\":1,\"active_actions\":null}")]
        [InlineData("{\"game_id\":\"g1\",\"rules\":\"Standard\",\"command_limit\":1,\"active_actions\":[null]}")]
        [InlineData("{\"game_id\":\"g1\",\"rules\":\"Standard\",\"command_limit\":1,\"active_actions\":[{\"bridge_id\":\"\",\"action_type\":\"A\"}]}")]
        [InlineData("{\"game_id\":\"g1\",\"rules\":\"Standard\",\"command_limit\":1,\"active_actions\":[{\"bridge_id\":\"b\",\"action_type\":\"\"}]}")]
        [InlineData("{\"game_id\":\"g1\",\"rules\":\"Standard\",\"command_limit\":1,\"active_actions\":[{\"bridge_id\":\"b\",\"action_type\":\"A\",\"property_key\":null}]}")]
        [InlineData("{\"game_id\":\"g1\",\"rules\":\"Standard\",\"command_limit\":1,\"active_actions\":[{\"bridge_id\":\"b\",\"action_type\":\"A\",\"args\":null}]}")]
        public void Deserialize_InvalidV2Fields_ThrowsInvalidOperationException(string json)
        {
            Assert.Throws<InvalidOperationException>(() => GameSnapshotSerializer.Deserialize(json));
        }

        [Fact]
        public void GameRestore_MaintainsDepthFourScope_PreservesEliminatedPlayers_SyncsNextEntityId_RestoresTransactionalItems_AndRecreatesRepeatingBridgesWithAndWithoutArgs()
        {
            var rulesJson = """
                {
                  "version": "2.1.0",
                  "entities": [
                    {
                      "id": 1,
                      "properties": {
                        "OwnerId": { "type": "System.String", "value": "player-2" },
                        "Position": { "type": "SpaceBattle.Lib.Vector", "value": [0, 0] },
                        "Angle": { "type": "SpaceBattle.Lib.Angle", "value": [0, 8] },
                        "Speed": { "type": "System.Int32", "value": 2 },
                        "CustomBoost": { "type": "System.Int32", "value": 0 },
                        "Shield": { "type": "System.String", "value": "on" }
                      }
                    },
                    {
                      "id": 9,
                      "properties": {
                        "OwnerId": { "type": "System.String", "value": "player-1" },
                        "Position": { "type": "SpaceBattle.Lib.Vector", "value": [50, 50] }
                      }
                    },
                    {
                      "id": 10,
                      "properties": {
                        "OwnerId": { "type": "System.String", "value": "" },
                        "Position": { "type": "SpaceBattle.Lib.Vector", "value": [10, 10] }
                      }
                    }
                  ],
                  "actions": {
                    "Move": { "steps": ["Commands.Move"], "order": [] }
                  }
                }
                """;

            var holder = Ioc.Resolve<ScopeParentHolder>("Server.Scope.Holder");
            var baseDict = (IDictionary<string, Func<object[], object>>)holder.Current;
            baseDict["Commands.AddBoost"] = args =>
            {
                var item = (IDictionary<string, object>)args[0];
                var cmdArgs = (CommandArguments)args[1];
                var delta = cmdArgs.Get<int>("Delta");
                return new DelegatingCommand(() => item["CustomBoost"] = (int)item["CustomBoost"] + delta);
            };
            baseDict["Commands.BoomAction"] = _ => new DelegatingCommand(() => throw new InvalidOperationException("repeater-boom"));

            var threadA = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            var game = Ioc.Resolve<TransferableGame>("Game.Create.Transferable", threadA, 10, "", "game-42", rulesJson);

            var depth = 1;
            var cursor = game.Scope;
            while (cursor != _rootScope)
            {
                var dict = (IDictionary<string, Func<object[], object>>)cursor;
                cursor = dict["IoC.Scope.Parent"](Array.Empty<object>());
                depth++;
            }

            Assert.Equal(4, depth);

            game.Repository.Remove(9);
            new InSeparateScopeCommand(
                game.Scope,
                new DelegatingCommand(() =>
                {
                    Ioc.Resolve<ICommand>(
                        "Commands.InTransaction",
                        new DelegatingCommand(() => game.Repository.Get(1).Remove("Shield"))).Execute();
                })).Execute();
            Assert.False(game.Repository.Get(1).ContainsKey("Shield"));
            game.StepState.Restore(12);
            game.NextEntityId = 105;
            game.IsGameOver = false;

            SnapshotValueCodecs codecs = null!;
            new InSeparateScopeCommand(
                game.Scope,
                new DelegatingCommand(() => codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs"))).Execute();

            Assert.True(codecs.TryWrite(3, out var encodedDelta));

            var dummyInjectable = new CommandInjectableCommand();
            game.ActiveActions.Register(
                new ActiveActionDescriptor
                {
                    BridgeId = "bridge-move",
                    GameItemId = 1,
                    ActionType = "Macro.Move",
                    PropertyKey = "MoveCommand",
                },
                dummyInjectable);
            game.ActiveActions.Register(
                new ActiveActionDescriptor
                {
                    BridgeId = "bridge-boost",
                    GameItemId = 1,
                    ActionType = "Commands.AddBoost",
                    PropertyKey = "",
                    Args = new Dictionary<string, Dictionary<string, JsonElement>> { ["Delta"] = encodedDelta },
                },
                dummyInjectable);
            game.ActiveActions.Register(
                new ActiveActionDescriptor
                {
                    BridgeId = "bridge-missing-entity",
                    GameItemId = 777,
                    ActionType = "Macro.Move",
                    PropertyKey = "MoveCommand",
                },
                dummyInjectable);
            game.ActiveActions.Register(
                new ActiveActionDescriptor
                {
                    BridgeId = "bridge-boom",
                    GameItemId = 1,
                    ActionType = "Commands.BoomAction",
                },
                dummyInjectable);

            game.Journal.Add(new CommandDescription
            {
                Id = "cmd-routed",
                GameId = "game-42",
                PlayerId = "player-2",
                Type = "Macro.Move",
                GameItemId = 1,
                Step = 12,
            });

            var snapshot = GameSnapshotBuilder.Build(game, codecs);
            Assert.Equal("2.1.0", snapshot.RulesVersion);
            Assert.Equal(12, snapshot.CurrentStep);
            Assert.Equal(105, snapshot.NextEntityId);
            Assert.Contains("player-1", snapshot.Players);
            Assert.Contains("player-2", snapshot.Players);

            var json = GameSnapshotSerializer.Serialize(snapshot);

            var fullSnapshot = GameSnapshotBuilder.Build(game, codecs);
            var fullJson = GameSnapshotSerializer.Serialize(new GameSnapshot
            {
                GameId = "game-full-rejected",
                RulesVersion = fullSnapshot.RulesVersion,
                RulesConfig = fullSnapshot.RulesConfig,
                CommandLimit = fullSnapshot.CommandLimit,
            });
            var fullThread = Ioc.Resolve<ServerThread>("Server.Thread.Create", 1);
            Assert.True(fullThread.TryReceive(new DelegatingCommand(() => { })));
            Assert.Throws<InvalidOperationException>(() => Ioc.Resolve<TransferableGame>("Game.Restore", fullJson, fullThread));
            var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
            Assert.False(runtime.Games.ContainsKey("game-full-rejected"));

            var threadB = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            var restored = Ioc.Resolve<TransferableGame>("Game.Restore", json, threadB);

            Assert.Equal("game-42", restored.GameId);
            Assert.Equal("2.1.0", restored.RulesVersion);
            Assert.Equal(12, restored.CurrentStep);
            Assert.Equal(105, restored.NextEntityId);
            Assert.Contains("player-1", restored.Players);
            Assert.Contains("player-2", restored.Players);
            Assert.Equal(new[] { 1, 10 }, restored.Repository.Ids.Order().ToArray());
            Assert.IsType<TransactionalGameItem>(restored.Repository.Get(1));
            Assert.False(restored.Repository.Get(1).ContainsKey("Shield"));
            Assert.True(restored.Repository.Get(1).ContainsKey("MoveCommand"));

            threadB.Start();
            var spinDeadline = DateTime.UtcNow.Add(Timeout);
            while (ReadOnThread(restored, g => ((Vector)g.Repository.Get(1)["Position"])[0]) < 6 && DateTime.UtcNow < spinDeadline)
            {
                Thread.Sleep(5);
            }

            Ioc.Resolve<ICommand>("Server.Thread.Quiesce", threadB).Execute();
            Assert.True(threadB.Join(Timeout));

            Assert.True(((Vector)restored.Repository.Get(1)["Position"])[0] >= 6);
            Assert.True((int)restored.Repository.Get(1)["CustomBoost"] >= 3);
            Assert.Equal(13, restored.CurrentStep);
            Assert.DoesNotContain(restored.ActiveActions.Active, a => a.BridgeId == "bridge-missing-entity");
            Assert.DoesNotContain(restored.ActiveActions.Active, a => a.BridgeId == "bridge-boom");
            lock (_exceptions)
            {
                Assert.Contains(_exceptions, ex => ex.Message == "repeater-boom");
            }
        }

        private static T ReadOnThread<T>(TransferableGame game, Func<TransferableGame, T> reader)
        {
            T result = default!;
            using var done = new ManualResetEventSlim();
            game.Thread.Receive(new DelegatingCommand(() =>
            {
                result = reader(game);
                done.Set();
            }));
            Assert.True(done.Wait(Timeout));
            return result;
        }
    }
}
