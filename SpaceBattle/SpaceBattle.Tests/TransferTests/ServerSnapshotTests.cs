using System.Net;
using App;
using App.Scopes;
using SpaceBattle.Lib;
using SpaceBattle.Server;
using Xunit;
using SpaceBattle.Server.Api;
using SpaceBattle.Server.Transfer;

namespace SpaceBattle.Test
{
    [Collection("Benchmarks")]
    public class ServerSnapshotTests : IDisposable
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

        private readonly List<string> _tempDirs = new List<string>();

        public void Dispose()
        {
            EnsureInitialized();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();

            foreach (var dir in _tempDirs)
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
        }

        private static void EnsureInitialized()
        {
            try
            {
                _ = Ioc.Resolve<object>("IoC.Scope.Current");
            }
            catch
            {
                new InitCommand().Execute();
            }
        }

        private string CreateTempDir()
        {
            var dir = Path.Combine(Path.GetTempPath(), "SpaceBattle.SnapshotTests." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            _tempDirs.Add(dir);
            return dir;
        }

        [Fact]
        public void AtomicSnapshotFileStore_WritesOverwritesAndValidatesArguments()
        {
            var store = SnapshotFileStoreFactory.CreateAtomic();
            var dir = CreateTempDir();
            var nestedFile = Path.Combine(dir, "sub", "server-snapshot.json");

            Assert.Throws<ArgumentException>(() => store.WriteAtomic(" ", "{}"));
            Assert.Throws<ArgumentNullException>(() => store.WriteAtomic(nestedFile, null!));
            Assert.Throws<ArgumentException>(() => store.ReadAll(" "));

            store.WriteAtomic(nestedFile, "{\"v\":1}");
            Assert.Equal("{\"v\":1}", store.ReadAll(nestedFile));

            store.WriteAtomic(nestedFile, "{\"v\":2}");
            Assert.Equal("{\"v\":2}", store.ReadAll(nestedFile));
        }

        [Theory]
        [InlineData("{")]
        [InlineData("null")]
        [InlineData("{\"schema_version\":2,\"rules_version\":\"1.0\",\"thread_count\":1}")]
        [InlineData("{\"schema_version\":1,\"rules_version\":\"\",\"thread_count\":1}")]
        [InlineData("{\"schema_version\":1,\"rules_version\":\"1.0\",\"thread_count\":0}")]
        [InlineData("{\"schema_version\":1,\"rules_version\":\"1.0\",\"thread_count\":1,\"game_to_thread_map\":null}")]
        [InlineData("{\"schema_version\":1,\"rules_version\":\"1.0\",\"thread_count\":1,\"games\":null}")]
        [InlineData("{\"schema_version\":1,\"rules_version\":\"1.0\",\"thread_count\":1,\"game_to_thread_map\":{\"g1\":0},\"games\":[]}")]
        [InlineData("{\"schema_version\":1,\"rules_version\":\"1.0\",\"thread_count\":1,\"game_to_thread_map\":{\"g1\":0},\"games\":[null]}")]
        [InlineData("{\"schema_version\":1,\"rules_version\":\"1.0\",\"thread_count\":1,\"game_to_thread_map\":{\"g1\":0},\"games\":[{\"thread_index\":0,\"snapshot\":null}]}")]
        [InlineData("{\"schema_version\":1,\"rules_version\":\"1.0\",\"thread_count\":1,\"game_to_thread_map\":{\"g1\":5},\"games\":[{\"thread_index\":5,\"snapshot\":{\"game_id\":\"g1\",\"rules\":\"Standard\",\"command_limit\":1}}]}")]
        [InlineData("{\"schema_version\":1,\"rules_version\":\"1.0\",\"thread_count\":2,\"game_to_thread_map\":{\"other\":0},\"games\":[{\"thread_index\":0,\"snapshot\":{\"game_id\":\"g1\",\"rules\":\"Standard\",\"command_limit\":1}}]}")]
        [InlineData("{\"schema_version\":1,\"rules_version\":\"1.0\",\"thread_count\":2,\"game_to_thread_map\":{\"g1\":0},\"games\":[{\"thread_index\":1,\"snapshot\":{\"game_id\":\"g1\",\"rules\":\"Standard\",\"command_limit\":1}}]}")]
        public void ServerSnapshotSerializer_RejectsInvalidJsonAndMalformedPayloads(string json)
        {
            Assert.Throws<InvalidOperationException>(() => ServerSnapshotSerializer.Deserialize(json));
        }

        [Fact]
        public void CaptureTimeoutRestoresIngressFlag_AndRestoreRejectsUnsupportedRulesVersion()
        {
            EnsureInitialized();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
            var rootScope = Ioc.Resolve<object>("IoC.Scope.Current");
            var serverScope = Ioc.Resolve<object>("IoC.Scope.Create", rootScope);

            var connections = new GameConnectionRegistry();
            var baseInitializer = new DelegatingCommand(() =>
            {
                new RegisterIoCDependencySnapshotCodecs().Execute();
                new RegisterIoCDependencyGameRules().Execute();
                RegisterIoCDependencyTransferableGame.RegisterQuarantineDefaults(TimeSpan.FromMilliseconds(10));
                Ioc.Resolve<ICommand>("IoC.Register", "Commands.Empty", (Func<object[], object>)(_ => new DelegatingCommand(() => { }))).Execute();
                new RegisterIoCDependencyEndpointGameBase(connections, (_, _) => { }).Execute();
            });

            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", serverScope).Execute();
            new RegisterIoCDependencyEndpoint().Execute();
            new RegisterIoCDependencyServerThread().Execute();
            Ioc.Resolve<ICommand>("IoC.Register", "Exception.Handle", (Func<object[], object>)(_ => new DelegatingCommand(() => { }))).Execute();
            new RegisterIoCDependencyScopeHierarchy(rootScope, baseInitializer).Execute();
            new RegisterIoCDependencyTransferableGame().Execute();

            var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
            var router = Ioc.Resolve<IGameRouter>("Server.Router");
            runtime.ProxyDrainTimeout = TimeSpan.FromMilliseconds(30);

            Assert.Throws<ArgumentException>(() => new CaptureServerSnapshotCommand(" ", runtime));
            Assert.Throws<ArgumentNullException>(() => new CaptureServerSnapshotCommand("snap.json", null!));
            Assert.Throws<ArgumentException>(() => new RestoreServerFromSnapshotCommand(" ", runtime, router));
            Assert.Throws<ArgumentNullException>(() => new RestoreServerFromSnapshotCommand("snap.json", null!, router));
            Assert.Throws<ArgumentNullException>(() => new RestoreServerFromSnapshotCommand("snap.json", runtime, null!));

            var stuckThread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            runtime.EnsureThreadTracked(stuckThread);
            stuckThread.State.RegisterActiveProxy();

            var snapPath = Path.Combine(CreateTempDir(), "timeout.json");
            Assert.Throws<TimeoutException>(() => Ioc.Resolve<ICommand>("Server.Snapshot.Capture", snapPath).Execute());

            var isPaused = Ioc.Resolve<Func<bool>>("Server.Ingress.Paused");
            Assert.False(isPaused());
            stuckThread.State.UnregisterActiveProxy();

            runtime.Threads.Clear();
            runtime.Registries.Clear();
            using var joinBlockedEntered = new ManualResetEventSlim();
            using var releaseJoinBlocked = new ManualResetEventSlim();
            var slowThread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            runtime.EnsureThreadTracked(slowThread);
            runtime.ThreadJoinTimeout = TimeSpan.FromMilliseconds(20);
            slowThread.Receive(new DelegatingCommand(() =>
            {
                joinBlockedEntered.Set();
                releaseJoinBlocked.Wait(Timeout);
            }));
            slowThread.Start();
            Assert.True(joinBlockedEntered.Wait(Timeout));

            Assert.Throws<TimeoutException>(() => Ioc.Resolve<ICommand>("Server.Snapshot.Capture", snapPath).Execute());
            Assert.False(isPaused());

            releaseJoinBlocked.Set();
            Assert.True(slowThread.Join(Timeout));
            runtime.ResetForRestore();
            runtime.ThreadJoinTimeout = TimeSpan.FromSeconds(5);

            var rulesJson = """{"version":"3.0.0","entities":[],"actions":{}}""";
            var validSnap = new ServerSnapshot
            {
                SchemaVersion = 1,
                RulesVersion = "3.0.0",
                ThreadCount = 1,
                GameToThreadMap = new Dictionary<string, int> { ["g1"] = 0 },
                Games = new List<ServerGameSnapshotEntry>
                {
                    new ServerGameSnapshotEntry
                    {
                        ThreadIndex = 0,
                        Snapshot = new GameSnapshot
                        {
                            SchemaVersion = 2,
                            GameId = "g1",
                            RulesVersion = "3.0.0",
                            RulesConfig = rulesJson,
                            CommandLimit = 4,
                        },
                    },
                },
            };

            var mismatchPath = Path.Combine(CreateTempDir(), "mismatch.json");
            Ioc.Resolve<ISnapshotFileStore>("Server.Snapshot.Store")
                .WriteAtomic(mismatchPath, ServerSnapshotSerializer.Serialize(validSnap));

            runtime.SupportedRulesVersions.Add("1.0.0");
            Assert.Throws<InvalidOperationException>(
                () => Ioc.Resolve<ICommand>("Server.Snapshot.Restore", mismatchPath).Execute());
        }

        [Fact]
        public async Task ShutdownCaptureAndRestoreServerFromSnapshot_RestoresTwoThreadsThreeGamesActiveActionsAndTransactions()
        {
            var snapPath = Path.Combine(CreateTempDir(), "full-server.json");
            var rulesJson = """
                {
                  "version": "1.0.0",
                  "entities": [
                    {
                      "id": 1,
                      "properties": {
                        "OwnerId": { "type": "System.String", "value": "player-1" },
                        "Position": { "type": "SpaceBattle.Lib.Vector", "value": [0, 0] },
                        "Angle": { "type": "SpaceBattle.Lib.Angle", "value": [0, 8] },
                        "AngularVelocity": { "type": "SpaceBattle.Lib.Angle", "value": [1, 8] },
                        "Speed": { "type": "System.Int32", "value": 2 }
                      }
                    }
                  ],
                  "actions": {
                    "Move": { "steps": ["Commands.Move"], "order": [] },
                    "Rotate": { "steps": ["Commands.Rotate"], "order": [] }
                  }
                }
                """;

            using var cts1 = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var started1 = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);

            var server1 = ServerBootstrap.RunAsync(
                ["--urls", "http://127.0.0.1:0"],
                cts1.Token,
                _ =>
                {
                    var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                    var holder = Ioc.Resolve<ScopeParentHolder>("Server.Scope.Holder");
                    var baseDict = (IDictionary<string, Func<object[], object>>)holder.Current;
                    baseDict["Game.Rules.LegacyNamed"] = _ => new DelegatingCommand(() =>
                    {
                        var repo = Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable");
                        repo.Set(1, Ioc.Resolve<IDictionary<string, object>>(
                            "Game.Item.Create",
                            new Dictionary<string, object>
                            {
                                ["OwnerId"] = "player-1",
                                ["Angle"] = new Angle(0, 8),
                                ["AngularVelocity"] = new Angle(1, 8),
                            }));
                        Ioc.Resolve<ICommand>(
                            "IoC.Register",
                            "Specs.Rotate",
                            (Func<object[], object>)(_ => new[] { "Commands.Rotate" })).Execute();
                        var strategy = new CreateMacroCommandStrategy("Rotate");
                        Ioc.Resolve<ICommand>(
                            "IoC.Register",
                            "Macro.Rotate",
                            (Func<object[], object>)(a => Ioc.Resolve<ICommand>("Commands.InTransaction", strategy.Resolve(a)))).Execute();
                    });

                    Assert.Equal(2, runtime.Threads.Count);

                    var g1 = Ioc.Resolve<TransferableGame>("Game.Create.Transferable", runtime.Threads[0], 4, "", "game-1", rulesJson);
                    var g2 = Ioc.Resolve<TransferableGame>("Game.Create.Transferable", runtime.Threads[1], 4, "", "game-2", rulesJson);
                    var g3 = Ioc.Resolve<TransferableGame>("Game.Create.Transferable", runtime.Threads[0], 4, "LegacyNamed", "game-3", "");

                    var bridge = new CommandInjectableCommand();
                    ICommand? repeater = null;
                    repeater = new DelegatingCommand(() =>
                    {
                        var item = Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly").Get(1);
                        Ioc.Resolve<ICommand>("Macro.Move", item).Execute();
                        Thread.Sleep(5);
                        Ioc.Resolve<ICommandReceiver>("Game.Command.Receiver").Receive(bridge);
                    });
                    bridge.Inject(repeater);
                    g1.ActiveActions.Register(
                        new ActiveActionDescriptor
                        {
                            BridgeId = "b-move-g1",
                            GameItemId = 1,
                            ActionType = "Macro.Move",
                            PropertyKey = "MoveCommand",
                        },
                        bridge);
                    new InSeparateScopeCommand(
                        g1.Scope,
                        new DelegatingCommand(() => Ioc.Resolve<ICommandReceiver>("Game.Command.Receiver").Receive(bridge))).Execute();

                    g2.Journal.Add(new CommandDescription
                    {
                        Id = "pending-rot",
                        GameId = "game-2",
                        PlayerId = "player-1",
                        Type = "Macro.Rotate",
                        GameItemId = 1,
                        Step = 0,
                    });
                    g3.StepState.Restore(7);
                },
                uri => started1.TrySetResult(uri));

            var uri1 = await started1.Task.WaitAsync(cts1.Token);
            await Task.Delay(30, cts1.Token);

            using var http = new HttpClient();
            using (var shutdownResp = await http.PostAsync(
                new Uri(uri1, $"/admin/shutdown?snapshotPath={Uri.EscapeDataString(snapPath)}"),
                null,
                cts1.Token))
            {
                Assert.Equal(HttpStatusCode.OK, shutdownResp.StatusCode);
            }

            await server1.WaitAsync(cts1.Token);
            Assert.True(File.Exists(snapPath));

            using var cts2 = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var started2 = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            ServerRuntimeState? restoredRuntime = null;
            IGameRouter? restoredRouter = null;

            var server2 = ServerBootstrap.RunAsync(
                ["--urls", "http://127.0.0.1:0"],
                cts2.Token,
                _ =>
                {
                    restoredRuntime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                    var holder = Ioc.Resolve<ScopeParentHolder>("Server.Scope.Holder");
                    var baseDict = (IDictionary<string, Func<object[], object>>)holder.Current;
                    baseDict["Game.Rules.LegacyNamed"] = _ => new DelegatingCommand(() =>
                    {
                        var repo = Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable");
                        repo.Set(1, Ioc.Resolve<IDictionary<string, object>>(
                            "Game.Item.Create",
                            new Dictionary<string, object>
                            {
                                ["OwnerId"] = "player-1",
                                ["Angle"] = new Angle(0, 8),
                                ["AngularVelocity"] = new Angle(1, 8),
                            }));
                        Ioc.Resolve<ICommand>(
                            "IoC.Register",
                            "Specs.Rotate",
                            (Func<object[], object>)(_ => new[] { "Commands.Rotate" })).Execute();
                        var strategy = new CreateMacroCommandStrategy("Rotate");
                        Ioc.Resolve<ICommand>(
                            "IoC.Register",
                            "Macro.Rotate",
                            (Func<object[], object>)(a => Ioc.Resolve<ICommand>("Commands.InTransaction", strategy.Resolve(a)))).Execute();
                    });

                    Ioc.Resolve<TransferableGame>("Game.Create.Transferable", restoredRuntime.Threads[0], 4, "LegacyNamed", "pre-existing", "");
                    restoredRouter = Ioc.Resolve<IGameRouter>("Server.Router");
                    Ioc.Resolve<ICommand>("Server.Snapshot.Restore", snapPath).Execute();
                    restoredRuntime.SupportedRulesVersions.Add("1.0.0");
                    Ioc.Resolve<ICommand>("Server.Snapshot.Restore", snapPath).Execute();
                },
                uri => started2.TrySetResult(uri));

            var uri2 = await started2.Task.WaitAsync(cts2.Token);

            Assert.Equal(2, restoredRuntime!.Threads.Count);
            Assert.Equal(3, restoredRuntime.Games.Count);
            Assert.Equal(0, restoredRuntime.Games["game-1"].ThreadIndex);
            Assert.Equal(1, restoredRuntime.Games["game-2"].ThreadIndex);
            Assert.Equal(0, restoredRuntime.Games["game-3"].ThreadIndex);

            var rg1 = restoredRuntime.Games["game-1"].Game;
            var rg2 = restoredRuntime.Games["game-2"].Game;
            var rg3 = restoredRuntime.Games["game-3"].Game;

            Assert.Equal(7, await ReadOnThreadAsync(rg3, g => g.CurrentStep, cts2.Token));
            Assert.IsType<TransactionalGameItem>(await ReadOnThreadAsync(rg1, g => g.Repository.Get(1), cts2.Token));
            Assert.IsType<TransactionalGameItem>(await ReadOnThreadAsync(rg2, g => g.Repository.Get(1), cts2.Token));

            var posAtRestore = await ReadOnThreadAsync(rg1, g => ((Vector)g.Repository.Get(1)["Position"])[0], cts2.Token);
            var waitDeadline = DateTime.UtcNow.AddSeconds(5);
            while (((await ReadOnThreadAsync(rg1, g => ((Vector)g.Repository.Get(1)["Position"])[0], cts2.Token)) <= posAtRestore + 2
                    || (await ReadOnThreadAsync(rg2, g => ((Angle)g.Repository.Get(1)["Angle"]).Numerator, cts2.Token)) != 1)
                   && DateTime.UtcNow < waitDeadline)
            {
                await Task.Delay(10, cts2.Token);
            }

            Assert.True((await ReadOnThreadAsync(rg1, g => ((Vector)g.Repository.Get(1)["Position"])[0], cts2.Token)) > posAtRestore);
            Assert.Equal(new Angle(1, 8), await ReadOnThreadAsync(rg2, g => (Angle)g.Repository.Get(1)["Angle"], cts2.Token));

            Assert.Equal(
                MessageRoutingStatus.Accepted,
                restoredRouter!.Route(new CommandDescription
                {
                    GameId = "game-3",
                    PlayerId = "player-1",
                    Type = "Macro.Rotate",
                    GameItemId = 1,
                    Step = 7,
                }));

            var stepDeadline = DateTime.UtcNow.AddSeconds(5);
            while ((await ReadOnThreadAsync(rg3, g => g.CurrentStep, cts2.Token)) < 8 && DateTime.UtcNow < stepDeadline)
            {
                await Task.Delay(10, cts2.Token);
            }

            Assert.Equal(8, await ReadOnThreadAsync(rg3, g => g.CurrentStep, cts2.Token));

            await http.PostAsync(new Uri(uri2, "/admin/shutdown"), null, cts2.Token);
            await server2.WaitAsync(cts2.Token);
        }

        private static Task<T> ReadOnThreadAsync<T>(
            TransferableGame game,
            Func<TransferableGame, T> reader,
            CancellationToken cancellationToken)
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            game.Thread.Receive(new DelegatingCommand(() => tcs.SetResult(reader(game))));
            return tcs.Task.WaitAsync(cancellationToken);
        }
    }
}
