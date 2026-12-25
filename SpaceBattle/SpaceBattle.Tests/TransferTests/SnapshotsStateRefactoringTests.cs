using System.Net;
using System.Text;
using System.Text.Json;
using App;
using App.Scopes;
using NSubstitute;
using SpaceBattle.Lib;
using SpaceBattle.Server;
using SpaceBattle.Server.Api;
using Xunit;

namespace SpaceBattle.Test
{
    [Collection("Benchmarks")]
    public class SnapshotsStateRefactoringTests : IDisposable
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private readonly List<string> _tempDirs = new List<string>();

        public SnapshotsStateRefactoringTests()
        {
            EnsureInitialized();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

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

        private static void Register(string key, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", key, strategy).Execute();
        }

        private string CreateTempDir()
        {
            var dir = Path.Combine(Path.GetTempPath(), "SpaceBattle.SnapRefactor." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            _tempDirs.Add(dir);
            return dir;
        }

        private static object SetupServerScope(
            out ServerRuntimeState runtime,
            out IGameRouter router,
            Action<string, object[]>? extra = null)
        {
            var rootScope = Ioc.Resolve<object>("IoC.Scope.Current");
            var serverScope = Ioc.Resolve<object>("IoC.Scope.Create", rootScope);
            var connections = new GameConnectionRegistry();
            var baseInitializer = new DelegatingCommand(() =>
            {
                new RegisterIoCDependencySnapshotCodecs().Execute();
                new RegisterIoCDependencyGameRules().Execute();
                RegisterIoCDependencyTransferableGame.RegisterQuarantineDefaults(TimeSpan.FromMilliseconds(10));
                Register("Commands.Empty", _ => new DelegatingCommand(() => { }));
                new RegisterIoCDependencyEndpointGameBase(connections, (_, _) => { }).Execute();
            });

            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", serverScope).Execute();
            new RegisterIoCDependencyEndpoint().Execute();
            new RegisterIoCDependencyServerThread().Execute();
            Register("Exception.Handle", _ => new DelegatingCommand(() => { }));
            new RegisterIoCDependencyScopeHierarchy(rootScope, baseInitializer).Execute();
            new RegisterIoCDependencyTransferableGame().Execute();
            extra?.Invoke("configured", Array.Empty<object>());

            runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
            router = Ioc.Resolve<IGameRouter>("Server.Router");
            return serverScope;
        }

        private static TransferableGame CreateGameOnThread(
            ServerThread thread,
            string gameId,
            string rulesConfig = "",
            string rules = "Legacy")
        {
            var snapshot = new GameSnapshot
            {
                SchemaVersion = 2,
                GameId = gameId,
                RulesVersion = "1.0.0",
                Rules = rules,
                RulesConfig = rulesConfig,
                CurrentStep = 0,
                NextEntityId = 1,
                CommandLimit = 4,
            };
            var json = GameSnapshotSerializer.Serialize(snapshot);
            return Ioc.Resolve<TransferableGame>("Game.Restore", json, thread);
        }

        private static GameSnapshot CreateValidGameSnapshot(
            string gameId = "g1",
            string rules = "Standard",
            string rulesConfig = "",
            string rulesVersion = "1.0.0")
        {
            return new GameSnapshot
            {
                SchemaVersion = 2,
                GameId = gameId,
                RulesVersion = rulesVersion,
                Rules = rules,
                RulesConfig = rulesConfig,
                CurrentStep = 0,
                NextEntityId = 1,
                CommandLimit = 4,
            };
        }

        [Fact]
        public void JournaledCommand_ExecutesOnceAndSkipsDuplicate()
        {
            var journal = new PendingCommandJournal();
            var desc = new CommandDescription
            {
                Id = "cmd-1",
                GameId = "g1",
                Type = "Move",
                Args = new Dictionary<string, Dictionary<string, JsonElement>>(),
            };
            journal.Add(desc);
            var executions = 0;
            var cmd = new JournaledCommand(new DelegatingCommand(() => executions++), journal, "cmd-1");

            cmd.Execute();
            cmd.Execute();

            Assert.Equal(1, executions);
        }

        [Fact]
        public void ForwardRemoteMessageCommand_DispatchesSuccessAndFailure()
        {
            var handled = new List<Exception>();
            Register("Exception.Handle", args =>
            {
                handled.Add((Exception)args[1]);
                return new DelegatingCommand(() => { });
            });

            var transport = Substitute.For<IGameTransferTransport>();
            var desc = new CommandDescription
            {
                Id = "cmd-fwd",
                GameId = "g1",
                Type = "Move",
                Args = new Dictionary<string, Dictionary<string, JsonElement>>(),
            };
            transport.ForwardMessage("http://127.0.0.1:9000", desc)
                .Returns(
                    new TransferResponse { IsSuccess = true, StatusCode = 200, Error = "" },
                    new TransferResponse { IsSuccess = false, StatusCode = 503, Error = "queue_full" });

            var cmd = new ForwardRemoteMessageCommand(transport, "http://127.0.0.1:9000", desc);
            cmd.Execute();
            Assert.Empty(handled);

            cmd.Execute();
            Assert.Single(handled);
            Assert.IsType<InvalidOperationException>(handled[0]);
            Assert.Contains("503", handled[0].Message);
            Assert.Contains("queue_full", handled[0].Message);
        }

        [Fact]
        public async Task AsyncChannelCommandReceiver_AcceptsAndThrowsWhenFull()
        {
            var scope = Ioc.Resolve<object>("IoC.Scope.Current");
            var receiver = AsyncChannelCommandReceiverFactory.Create(1, scope);
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var ranSecond = new ManualResetEventSlim();

            receiver.Receive(new DelegatingCommand(() =>
            {
                entered.Set();
                release.Wait(Timeout);
            }));
            Assert.True(entered.Wait(Timeout));

            receiver.Receive(new DelegatingCommand(() => ranSecond.Set()));
            var ex = Assert.Throws<InvalidOperationException>(
                () => receiver.Receive(new DelegatingCommand(() => { })));
            Assert.Equal("Remote command channel is full.", ex.Message);

            release.Set();
            Assert.True(ranSecond.Wait(Timeout));
            await receiver.DisposeAsync();
        }

        [Fact]
        public void ActiveActionRegistry_DrainsByItemAndByPropertyInOrder()
        {
            var registry = new ActiveActionRegistry();
            var inj1 = Substitute.For<ICommandInjecting>();
            var inj2 = Substitute.For<ICommandInjecting>();
            var inj3 = Substitute.For<ICommandInjecting>();
            var inj4 = Substitute.For<ICommandInjecting>();

            registry.Register(new ActiveActionDescriptor { BridgeId = "b1", GameItemId = 1, ActionType = "Move", PropertyKey = "Velocity" }, inj1);
            registry.Register(new ActiveActionDescriptor { BridgeId = "b2", GameItemId = 1, ActionType = "Rotate", PropertyKey = "AngularVelocity" }, inj2);
            registry.Register(new ActiveActionDescriptor { BridgeId = "b3", GameItemId = 2, ActionType = "Move", PropertyKey = "Velocity" }, inj3);
            registry.Register(new ActiveActionDescriptor { BridgeId = "b4", GameItemId = 1, ActionType = "Move", PropertyKey = "Velocity" }, inj4);

            Assert.Throws<ArgumentNullException>(() => registry.Drain(1, null!));

            var byProperty = registry.Drain(1, "Velocity");
            Assert.Equal(new[] { inj1, inj4 }, byProperty);
            Assert.Equal(2, registry.Active.Count);

            var byItem = registry.Drain(1);
            Assert.Equal(new[] { inj2 }, byItem);
            Assert.Single(registry.Active);
            Assert.Equal("b3", registry.Active[0].BridgeId);

            Assert.Empty(registry.Drain(999));
            Assert.Equal(new[] { inj3 }, registry.DrainAll());
            Assert.Empty(registry.Active);
        }

        [Fact]
        public void GameSnapshotBuilder_CollectOwnerAndWriteItemAndActiveTransactionGuard()
        {
            new RegisterIoCDependencySnapshotCodecs().Execute();
            var codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs");
            SetupServerScope(out var runtime, out _);
            var thread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            runtime.EnsureThreadTracked(thread);
            var holder = Ioc.Resolve<ScopeParentHolder>("Server.Scope.Holder");
            ((IDictionary<string, Func<object[], object>>)holder.Current)["Game.Rules.Legacy"] =
                _ => new DelegatingCommand(() => { });

            var game = CreateGameOnThread(thread, "g-build");
            game.Players.Add("p1");
            game.Repository.Set(1, new Dictionary<string, object>());
            game.Repository.Set(2, new Dictionary<string, object> { ["OwnerId"] = 42 });
            game.Repository.Set(3, new Dictionary<string, object> { ["OwnerId"] = "" });
            game.Repository.Set(4, new Dictionary<string, object> { ["OwnerId"] = "p1" });
            game.Repository.Set(5, new Dictionary<string, object>
            {
                ["OwnerId"] = "p2",
                ["Unsupported"] = new object(),
            });

            var snap = GameSnapshotBuilder.Build(game, codecs);
            Assert.Equal(new[] { "p1", "p2" }, snap.Players);
            Assert.True(snap.Items[5].ContainsKey("OwnerId"));
            Assert.False(snap.Items[5].ContainsKey("Unsupported"));

            game.Transactions.Begin();
            Assert.Throws<InvalidOperationException>(() => GameSnapshotBuilder.Build(game, codecs));
            game.Transactions.Rollback();
        }

        [Fact]
        public void GameSnapshotSerializer_ValidatesValidAndInvalidSnapshots()
        {
            var valid = CreateValidGameSnapshot();
            var json = GameSnapshotSerializer.Serialize(valid);
            var restored = GameSnapshotSerializer.Deserialize(json);
            Assert.Equal("g1", restored.GameId);

            Assert.Throws<InvalidOperationException>(() => GameSnapshotSerializer.Deserialize("{"));
            Assert.Throws<InvalidOperationException>(() => GameSnapshotSerializer.Deserialize("null"));
            Assert.Throws<InvalidOperationException>(() => GameSnapshotSerializer.Deserialize(
                GameSnapshotSerializer.Serialize(new GameSnapshot
                {
                    SchemaVersion = 2,
                    GameId = "g1",
                    RulesVersion = "1.0.0",
                    Rules = "",
                    RulesConfig = "",
                    CurrentStep = 0,
                    NextEntityId = 1,
                    CommandLimit = 4,
                })));
            Assert.Throws<InvalidOperationException>(() => GameSnapshotSerializer.Deserialize(
                GameSnapshotSerializer.Serialize(new GameSnapshot
                {
                    SchemaVersion = 2,
                    GameId = "g1",
                    RulesVersion = "1.0.0",
                    Rules = "Standard",
                    RulesConfig = "",
                    CurrentStep = 0,
                    NextEntityId = 1,
                    CommandLimit = 4,
                    Players = new List<string> { " " },
                })));
            Assert.Throws<InvalidOperationException>(() => GameSnapshotSerializer.Deserialize(
                GameSnapshotSerializer.Serialize(new GameSnapshot
                {
                    SchemaVersion = 2,
                    GameId = "g1",
                    RulesVersion = "1.0.0",
                    Rules = "Standard",
                    RulesConfig = "",
                    CurrentStep = 0,
                    NextEntityId = 1,
                    CommandLimit = 4,
                    Items = new Dictionary<int, Dictionary<string, Dictionary<string, JsonElement>>> { [1] = null! },
                })));
            Assert.Throws<InvalidOperationException>(() => GameSnapshotSerializer.Deserialize(
                GameSnapshotSerializer.Serialize(new GameSnapshot
                {
                    SchemaVersion = 2,
                    GameId = "g1",
                    RulesVersion = "1.0.0",
                    Rules = "Standard",
                    RulesConfig = "",
                    CurrentStep = 0,
                    NextEntityId = 1,
                    CommandLimit = 4,
                    ActiveActions = new List<ActiveActionDescriptor> { null! },
                })));
            Assert.Throws<InvalidOperationException>(() => GameSnapshotSerializer.Deserialize(
                GameSnapshotSerializer.Serialize(new GameSnapshot
                {
                    SchemaVersion = 2,
                    GameId = "g1",
                    RulesVersion = "1.0.0",
                    Rules = "Standard",
                    RulesConfig = "",
                    CurrentStep = 0,
                    NextEntityId = 1,
                    CommandLimit = 4,
                    Commands = new List<CommandDescription> { null! },
                })));
        }

        [Fact]
        public void ServerSnapshotSerializer_ValidatesValidAndMalformedSnapshots()
        {
            var valid = new ServerSnapshot
            {
                SchemaVersion = 1,
                RulesVersion = "1.0.0",
                ThreadCount = 1,
                GameToThreadMap = new Dictionary<string, int> { ["g1"] = 0 },
                Games = new List<ServerGameSnapshotEntry>
                {
                    new ServerGameSnapshotEntry
                    {
                        ThreadIndex = 0,
                        Snapshot = CreateValidGameSnapshot("g1"),
                    },
                },
            };

            var roundtrip = ServerSnapshotSerializer.Deserialize(ServerSnapshotSerializer.Serialize(valid));
            Assert.Single(roundtrip.Games);
            Assert.Throws<InvalidOperationException>(() => ServerSnapshotSerializer.Deserialize("{"));
            Assert.Throws<InvalidOperationException>(() => ServerSnapshotSerializer.Deserialize("null"));
            Assert.Throws<InvalidOperationException>(() => ServerSnapshotSerializer.Deserialize(
                "{\"schema_version\":1,\"rules_version\":\"1.0\",\"thread_count\":1,\"game_to_thread_map\":{\"g1\":0},\"games\":[null]}"));
            Assert.Throws<InvalidOperationException>(() => ServerSnapshotSerializer.Deserialize(
                "{\"schema_version\":1,\"rules_version\":\"1.0\",\"thread_count\":1,\"game_to_thread_map\":{\"g1\":0},\"games\":[{\"thread_index\":2,\"snapshot\":{\"schema_version\":2,\"game_id\":\"g1\",\"rules_version\":\"1.0\",\"rules\":\"S\",\"rules_config\":\"\",\"current_step\":0,\"next_entity_id\":1,\"command_limit\":1}}]}"));
            Assert.Throws<InvalidOperationException>(() => ServerSnapshotSerializer.Deserialize(
                "{\"schema_version\":1,\"rules_version\":\"1.0\",\"thread_count\":2,\"game_to_thread_map\":{\"other\":0},\"games\":[{\"thread_index\":0,\"snapshot\":{\"schema_version\":2,\"game_id\":\"g1\",\"rules_version\":\"1.0\",\"rules\":\"S\",\"rules_config\":\"\",\"current_step\":0,\"next_entity_id\":1,\"command_limit\":1}}]}"));
            Assert.Throws<InvalidOperationException>(() => ServerSnapshotSerializer.Deserialize(
                "{\"schema_version\":1,\"rules_version\":\"1.0\",\"thread_count\":2,\"game_to_thread_map\":{\"g1\":1},\"games\":[{\"thread_index\":0,\"snapshot\":{\"schema_version\":2,\"game_id\":\"g1\",\"rules_version\":\"1.0\",\"rules\":\"S\",\"rules_config\":\"\",\"current_step\":0,\"next_entity_id\":1,\"command_limit\":1}}]}"));
        }

        [Fact]
        public void TransferHttpRequestBuilder_HandlesStartImportAndForwardOutcomes()
        {
            var serverScope = SetupServerScope(out var runtime, out var router);
            var holder = Ioc.Resolve<ScopeParentHolder>("Server.Scope.Holder");
            ((IDictionary<string, Func<object[], object>>)holder.Current)["Game.Rules.Legacy"] =
                _ => new DelegatingCommand(() => { });

            var thread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            runtime.EnsureThreadTracked(thread);

            var badJson = TransferHttpRequestBuilder.ExecuteMigrateStart("{", (_, _) => { });
            Assert.Equal(400, badJson.StatusCode);

            Assert.Equal(400, TransferHttpRequestBuilder.ExecuteMigrateStart("null", (_, _) => { }).StatusCode);
            Assert.Equal(400, TransferHttpRequestBuilder.ExecuteMigrateStart(
                "{\"game_id\":\" \",\"target_url\":\"http://127.0.0.1:1\"}",
                (_, _) => { }).StatusCode);
            Assert.Equal(400, TransferHttpRequestBuilder.ExecuteMigrateStart(
                "{\"game_id\":\"g1\",\"target_url\":\"ftp://127.0.0.1:1\"}",
                (_, _) => { }).StatusCode);

            Assert.Equal(200, TransferHttpRequestBuilder.ExecuteMigrateStart(
                "{\"game_id\":\"g1\",\"target_url\":\"http://127.0.0.1:9000\"}",
                (_, _) => { }).StatusCode);
            Assert.Equal(404, TransferHttpRequestBuilder.ExecuteMigrateStart(
                "{\"game_id\":\"g1\",\"target_url\":\"https://127.0.0.1:9000\"}",
                (_, _) => throw new KeyNotFoundException()).StatusCode);
            Assert.Equal(409, TransferHttpRequestBuilder.ExecuteMigrateStart(
                "{\"game_id\":\"g1\",\"target_url\":\"http://127.0.0.1:9000\"}",
                (_, _) => throw new RemoteMigrationFailedException(409, "conflict")).StatusCode);
            Assert.Equal(502, TransferHttpRequestBuilder.ExecuteMigrateStart(
                "{\"game_id\":\"g1\",\"target_url\":\"http://127.0.0.1:9000\"}",
                (_, _) => throw new RemoteMigrationFailedException(500, "err")).StatusCode);

            Assert.Equal(400, TransferHttpRequestBuilder.ExecuteMigrateImport("{", serverScope).StatusCode);
            Assert.Equal(400, TransferHttpRequestBuilder.ExecuteMigrateImport("null", serverScope).StatusCode);
            Assert.Equal(400, TransferHttpRequestBuilder.ExecuteMigrateImport(
                "{\"game_id\":\"g1\",\"snapshot_json\":\" \"}",
                serverScope).StatusCode);

            var mismatched = JsonSerializer.Serialize(new MigrateImportRequest
            {
                GameId = "other",
                SnapshotJson = GameSnapshotSerializer.Serialize(CreateValidGameSnapshot("g1")),
            }, SnapshotSerializerOptionsBuilder.Default);
            Assert.Equal(400, TransferHttpRequestBuilder.ExecuteMigrateImport(mismatched, serverScope).StatusCode);

            var rulesJson = """{"version":"1.0.0","entities":[],"actions":{}}""";
            var importWithRules = JsonSerializer.Serialize(new MigrateImportRequest
            {
                GameId = "g-rules",
                SnapshotJson = GameSnapshotSerializer.Serialize(CreateValidGameSnapshot("g-rules", "", rulesJson)),
            }, SnapshotSerializerOptionsBuilder.Default);
            Assert.Equal(200, TransferHttpRequestBuilder.ExecuteMigrateImport(importWithRules, serverScope).StatusCode);

            var duplicateImport = JsonSerializer.Serialize(new MigrateImportRequest
            {
                GameId = "g-rules",
                SnapshotJson = GameSnapshotSerializer.Serialize(CreateValidGameSnapshot("g-rules", "", rulesJson)),
            }, SnapshotSerializerOptionsBuilder.Default);
            Assert.Equal(409, TransferHttpRequestBuilder.ExecuteMigrateImport(duplicateImport, serverScope).StatusCode);

            runtime.SupportedRulesVersions.Add("2.0.0");
            var unsupportedImport = JsonSerializer.Serialize(new MigrateImportRequest
            {
                GameId = "g-unsup",
                SnapshotJson = GameSnapshotSerializer.Serialize(CreateValidGameSnapshot("g-unsup", "Legacy", "")),
            }, SnapshotSerializerOptionsBuilder.Default);
            Assert.Equal(409, TransferHttpRequestBuilder.ExecuteMigrateImport(unsupportedImport, serverScope).StatusCode);
            runtime.SupportedRulesVersions.Clear();
            runtime.SupportedRulesVersions.Add("1.0.0");

            var importWithoutRules = JsonSerializer.Serialize(new MigrateImportRequest
            {
                GameId = "g-legacy",
                SnapshotJson = GameSnapshotSerializer.Serialize(CreateValidGameSnapshot("g-legacy", "Legacy", "")),
            }, SnapshotSerializerOptionsBuilder.Default);
            Assert.Equal(200, TransferHttpRequestBuilder.ExecuteMigrateImport(importWithoutRules, serverScope).StatusCode);

            ((IDictionary<string, Func<object[], object>>)serverScope)["Game.Restore"] =
                _ => throw new InvalidOperationException("full");
            var queueFullImport = JsonSerializer.Serialize(new MigrateImportRequest
            {
                GameId = "g-full",
                SnapshotJson = GameSnapshotSerializer.Serialize(CreateValidGameSnapshot("g-full", "Legacy", "")),
            }, SnapshotSerializerOptionsBuilder.Default);
            Assert.Equal(503, TransferHttpRequestBuilder.ExecuteMigrateImport(queueFullImport, serverScope).StatusCode);

            Assert.Equal(400, TransferHttpRequestBuilder.ExecuteMigrateForward("{", router).StatusCode);
            Assert.Equal(400, TransferHttpRequestBuilder.ExecuteMigrateForward("null", router).StatusCode);
            Assert.Equal(400, TransferHttpRequestBuilder.ExecuteMigrateForward("{\"game_id\":\"g1\",\"type\":\"\"}", router).StatusCode);
            Assert.Equal(404, TransferHttpRequestBuilder.ExecuteMigrateForward("{\"game_id\":\"missing\",\"type\":\"Move\"}", router).StatusCode);

            using var okResponse = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("ok", Encoding.UTF8, "text/plain"),
            };
            using var errResponse = new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = new StringContent("conflict", Encoding.UTF8, "text/plain"),
            };
            Assert.Equal("", TransferHttpRequestBuilder.BuildResponse(okResponse).Error);
            Assert.Equal("conflict", TransferHttpRequestBuilder.BuildResponse(errResponse).Error);
        }

        [Fact]
        public async Task ServerRuntimeAndSnapshotBuilder_CoverThreadTrackingRoutingDrainingAndRestore()
        {
            SetupServerScope(out var runtime, out var router);
            var holder = Ioc.Resolve<ScopeParentHolder>("Server.Scope.Holder");
            ((IDictionary<string, Func<object[], object>>)holder.Current)["Game.Rules.Legacy"] =
                _ => new DelegatingCommand(() => { });

            var t1 = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            var idx1 = runtime.EnsureThreadTracked(t1);
            var idx1Again = runtime.EnsureThreadTracked(t1);
            Assert.Equal(idx1, idx1Again);

            var game = CreateGameOnThread(t1, "g-route");
            runtime.PublishRoute(game, idx1, null);
            runtime.PublishRoute(game, idx1, router);

            t1.Start();
            t1.State.RegisterActiveProxy();
            runtime.ProxyDrainTimeout = TimeSpan.FromSeconds(2);
            runtime.ThreadJoinTimeout = TimeSpan.FromSeconds(5);

            var releaseTask = Task.Run(async () =>
            {
                await Task.Delay(25);
                t1.State.UnregisterActiveProxy();
            });

            var snapPath = Path.Combine(CreateTempDir(), "drained.json");
            ServerSnapshotBuilder.CaptureAndWrite(snapPath, runtime);
            await releaseTask;

            var loaded = ServerSnapshotSerializer.Deserialize(File.ReadAllText(snapPath));
            Assert.Single(loaded.Games);

            var rulesJson = """{"version":"1.0.0","entities":[],"actions":{}}""";
            var restoreWithRules = new ServerSnapshot
            {
                SchemaVersion = 1,
                RulesVersion = "1.0.0",
                ThreadCount = 1,
                GameToThreadMap = new Dictionary<string, int> { ["g-r1"] = 0 },
                Games = new List<ServerGameSnapshotEntry>
                {
                    new ServerGameSnapshotEntry
                    {
                        ThreadIndex = 0,
                        Snapshot = CreateValidGameSnapshot("g-r1", "", rulesJson),
                    },
                },
            };
            var restoreWithRulesPath = Path.Combine(CreateTempDir(), "restore-rules.json");
            File.WriteAllText(restoreWithRulesPath, ServerSnapshotSerializer.Serialize(restoreWithRules));

            runtime.SupportedRulesVersions.Add("1.0.0");
            ServerSnapshotBuilder.RestoreFromFile(restoreWithRulesPath, runtime, router);
            Assert.Single(runtime.Games);

            var restoreWithoutRules = new ServerSnapshot
            {
                SchemaVersion = 1,
                RulesVersion = "1.0.0",
                ThreadCount = 1,
                GameToThreadMap = new Dictionary<string, int> { ["g-r2"] = 0 },
                Games = new List<ServerGameSnapshotEntry>
                {
                    new ServerGameSnapshotEntry
                    {
                        ThreadIndex = 0,
                        Snapshot = CreateValidGameSnapshot("g-r2", "Legacy", ""),
                    },
                },
            };
            var restoreWithoutRulesPath = Path.Combine(CreateTempDir(), "restore-legacy.json");
            File.WriteAllText(restoreWithoutRulesPath, ServerSnapshotSerializer.Serialize(restoreWithoutRules));

            ServerSnapshotBuilder.RestoreFromFile(restoreWithoutRulesPath, runtime, router);
            Assert.Single(runtime.Games);

            runtime.StopAllThreads(hard: false);

            var stuckThread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            runtime.ResetForRestore();
            runtime.EnsureThreadTracked(stuckThread);
            stuckThread.State.RegisterActiveProxy();
            runtime.ProxyDrainTimeout = TimeSpan.FromMilliseconds(20);
            Assert.Throws<TimeoutException>(() => ServerSnapshotBuilder.CaptureAndWrite(snapPath, runtime));
            stuckThread.State.UnregisterActiveProxy();

            runtime.SupportedRulesVersions.Clear();
            runtime.SupportedRulesVersions.Add("9.9.9");
            Assert.Throws<InvalidOperationException>(() => ServerSnapshotBuilder.RestoreFromFile(restoreWithoutRulesPath, runtime, router));
        }
    }
}
