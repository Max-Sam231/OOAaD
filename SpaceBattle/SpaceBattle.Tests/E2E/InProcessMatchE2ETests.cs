using App;
using App.Scopes;
using SpaceBattle.Lib;
using SpaceBattle.Server;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Test
{
    public class InProcessMatchE2ETests : IDisposable
    {
        public const string StandardMatchRulesJson = """
            {
              "version": "1.0.0",
              "entities": [
                {
                  "id": 1,
                  "properties": {
                    "ObjectId": { "type": "System.Int32", "value": 1 },
                    "ObjectType": { "type": "System.String", "value": "Ship" },
                    "OwnerId": { "type": "System.String", "value": "player-1" },
                    "Position": { "type": "SpaceBattle.Lib.Vector", "value": [10, 0] },
                    "Angle": { "type": "SpaceBattle.Lib.Angle", "value": [4, 8] },
                    "AngularVelocity": { "type": "SpaceBattle.Lib.Angle", "value": [1, 8] },
                    "Speed": { "type": "System.Int32", "value": 0 },
                    "Fuel": { "type": "System.Int32", "value": 100 },
                    "FuelConsumption": { "type": "System.Int32", "value": 1 },
                    "Ammo": { "type": "System.Int32", "value": 5 },
                    "ProjectileType": { "type": "System.String", "value": "Torpedo" },
                    "ProjectileSpeed": { "type": "System.Int32", "value": 5 },
                    "IsAlive": { "type": "System.Boolean", "value": true }
                  }
                },
                {
                  "id": 2,
                  "properties": {
                    "ObjectId": { "type": "System.Int32", "value": 2 },
                    "ObjectType": { "type": "System.String", "value": "Ship" },
                    "OwnerId": { "type": "System.String", "value": "player-1" },
                    "Position": { "type": "SpaceBattle.Lib.Vector", "value": [10, 5] },
                    "Angle": { "type": "SpaceBattle.Lib.Angle", "value": [4, 8] },
                    "AngularVelocity": { "type": "SpaceBattle.Lib.Angle", "value": [1, 8] },
                    "Speed": { "type": "System.Int32", "value": 0 },
                    "Fuel": { "type": "System.Int32", "value": 100 },
                    "FuelConsumption": { "type": "System.Int32", "value": 1 },
                    "Ammo": { "type": "System.Int32", "value": 5 },
                    "ProjectileType": { "type": "System.String", "value": "Torpedo" },
                    "ProjectileSpeed": { "type": "System.Int32", "value": 5 },
                    "IsAlive": { "type": "System.Boolean", "value": true }
                  }
                },
                {
                  "id": 3,
                  "properties": {
                    "ObjectId": { "type": "System.Int32", "value": 3 },
                    "ObjectType": { "type": "System.String", "value": "Ship" },
                    "OwnerId": { "type": "System.String", "value": "player-2" },
                    "Position": { "type": "SpaceBattle.Lib.Vector", "value": [0, 0] },
                    "Angle": { "type": "SpaceBattle.Lib.Angle", "value": [0, 8] },
                    "AngularVelocity": { "type": "SpaceBattle.Lib.Angle", "value": [1, 8] },
                    "Speed": { "type": "System.Int32", "value": 1 },
                    "Fuel": { "type": "System.Int32", "value": 100 },
                    "FuelConsumption": { "type": "System.Int32", "value": 1 },
                    "Ammo": { "type": "System.Int32", "value": 5 },
                    "ProjectileType": { "type": "System.String", "value": "Torpedo" },
                    "ProjectileSpeed": { "type": "System.Int32", "value": 5 },
                    "IsAlive": { "type": "System.Boolean", "value": true }
                  }
                }
              ],
              "actions": {
                "Move": {
                  "steps": ["Commands.CheckFuel", "Commands.BurnFuel", "Commands.Move", "Commands.UpdateSector", "Commands.CheckSectorCollisions"],
                  "order": [
                    "Commands.CheckFuel before Commands.BurnFuel",
                    "Commands.BurnFuel before Commands.Move",
                    "Commands.Move before Commands.UpdateSector",
                    "Commands.UpdateSector before Commands.CheckSectorCollisions"
                  ]
                },
                "Rotate": { "steps": ["Commands.Rotate"], "order": [] },
                "Shoot": {
                  "steps": ["Commands.CheckAmmo", "Commands.ConsumeAmmo", "Commands.SpawnEntity"],
                  "order": [
                    "Commands.CheckAmmo before Commands.ConsumeAmmo",
                    "Commands.ConsumeAmmo before Commands.SpawnEntity"
                  ]
                }
              }
            }
            """;

        private readonly ServerRuntimeContext _context;

        public InProcessMatchE2ETests()
        {
            _context = ServerRegisterController.Initialize(["--urls", "http://127.0.0.1:0"], null);
        }

        public void Dispose()
        {
            _context.ServerRuntime.StopAllThreads(hard: false);
            _context.ServerRuntime.DisposeRemoteChannelsAsync().GetAwaiter().GetResult();
            new InitCommand().Execute();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

        public static List<CommandDescription> BuildPlayer2VictoryScript(string gameId)
        {
            var script = new List<CommandDescription>();
            long step = 0;

            void Add(string type)
            {
                script.Add(new CommandDescription
                {
                    Id = $"p2-{step}",
                    GameId = gameId,
                    PlayerId = "player-2",
                    Type = type,
                    GameItemId = 3,
                    Step = step,
                });
                step++;
            }

            Add("Macro.Shoot");
            Add("Macro.Rotate");
            Add("Macro.Rotate");
            Add("Macro.Move");
            Add("Macro.Move");
            Add("Macro.Move");
            Add("Macro.Move");
            Add("Macro.Move");
            Add("Macro.Rotate");
            Add("Macro.Rotate");
            Add("Macro.Rotate");
            Add("Macro.Rotate");
            Add("Macro.Rotate");
            Add("Macro.Rotate");
            Add("Macro.Shoot");

            return script;
        }

        private TransferableGame CreateMatch(string gameId, string rulesJson)
        {
            TransferableGame created = null!;
            new InSeparateScopeCommand(
                _context.ServerScope,
                new DelegatingCommand(() =>
                {
                    var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                    var worker = runtime.Threads[0];
                    created = Ioc.Resolve<TransferableGame>(
                        "Game.Create.Transferable",
                        worker,
                        32,
                        "Custom",
                        gameId,
                        rulesJson);
                })).Execute();
            return created;
        }

        private static MatchState ReadMatchState(TransferableGame game)
        {
            MatchState state = null!;
            new InSeparateScopeCommand(
                game.Scope,
                new DelegatingCommand(() => state = Ioc.Resolve<MatchState>("Game.Match.State"))).Execute();
            return state;
        }

        [Fact]
        public async Task Player1Silent_Player2DestroysBothShipsAndWins()
        {
            var game = CreateMatch("match-e2e-1", StandardMatchRulesJson);
            var player1 = ScriptedProxyAgent.Silent("player-1");
            var player2 = ScriptedProxyAgent.Scripted("player-2", BuildPlayer2VictoryScript("match-e2e-1"));

            Assert.Empty(player1.PlayInProcess(_context.Router));
            var statuses = player2.PlayInProcess(_context.Router);
            Assert.All(statuses, s => Assert.Equal(MessageRoutingStatus.Accepted, s));

            var state = ReadMatchState(game);
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!state.IsGameOver && DateTime.UtcNow < deadline)
            {
                await Task.Delay(15);
            }

            Assert.True(state.IsGameOver);
            Assert.Equal("player-2", state.WinnerPlayerId);
            Assert.Contains("player-1", state.Players);
            Assert.Contains("player-2", state.Players);
        }

        [Fact]
        public async Task AuthorizeCommand_RejectsForeignShipControl_AndTwoDifferentRuleSetsCoexist()
        {
            const string customRulesJson = """
                {
                  "version": "2.0.0",
                  "victory_target": "Cruiser",
                  "entities": [
                    {
                      "id": 1,
                      "properties": {
                        "ObjectId": { "type": "System.Int32", "value": 1 },
                        "ObjectType": { "type": "System.String", "value": "Cruiser" },
                        "OwnerId": { "type": "System.String", "value": "alpha" },
                        "Position": { "type": "SpaceBattle.Lib.Vector", "value": [0, 0] },
                        "Angle": { "type": "SpaceBattle.Lib.Angle", "value": [0, 8] },
                        "Speed": { "type": "System.Int32", "value": 2 },
                        "Fuel": { "type": "System.Int32", "value": 1 },
                        "FuelConsumption": { "type": "System.Int32", "value": 5 },
                        "IsAlive": { "type": "System.Boolean", "value": true }
                      }
                    }
                  ],
                  "actions": {
                    "Move": {
                      "steps": ["Commands.CheckFuel", "Commands.BurnFuel", "Commands.Move"],
                      "order": ["Commands.CheckFuel before Commands.BurnFuel", "Commands.BurnFuel before Commands.Move"]
                    }
                  }
                }
                """;

            var match1 = CreateMatch("coexist-1", StandardMatchRulesJson);
            var match2 = CreateMatch("coexist-2", customRulesJson);

            var illegalAgent = ScriptedProxyAgent.Scripted(
                "player-2",
                new[]
                {
                    new CommandDescription
                    {
                        Id = "illegal-1",
                        GameId = "coexist-1",
                        PlayerId = "player-2",
                        Type = "Macro.Move",
                        GameItemId = 1,
                        Step = 0,
                    },
                });
            Assert.Equal(MessageRoutingStatus.Accepted, illegalAgent.PlayInProcess(_context.Router)[0]);

            var noFuelAgent = ScriptedProxyAgent.Scripted(
                "alpha",
                new[]
                {
                    new CommandDescription
                    {
                        Id = "nofuel-1",
                        GameId = "coexist-2",
                        PlayerId = "alpha",
                        Type = "Macro.Move",
                        GameItemId = 1,
                        Step = 0,
                    },
                });
            Assert.Equal(MessageRoutingStatus.Accepted, noFuelAgent.PlayInProcess(_context.Router)[0]);

            IServerExceptionRecording exceptions = null!;
            new InSeparateScopeCommand(
                _context.ServerScope,
                new DelegatingCommand(() => exceptions = Ioc.Resolve<IServerExceptionRecording>("Server.Exceptions"))).Execute();

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (exceptions.Snapshot().Count < 2 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(15);
            }

            Assert.Equal(2, exceptions.Snapshot().Count);
            Assert.Equal("1.0.0", match1.RulesVersion);
            Assert.Equal("2.0.0", match2.RulesVersion);

            Assert.Equal(new Vector(10, 0), (Vector)match1.Repository.Get(1)["Position"]);
            Assert.Equal(1, (int)match2.Repository.Get(1)["Fuel"]);
            Assert.Equal(new Vector(0, 0), (Vector)match2.Repository.Get(1)["Position"]);
        }
    }
}
