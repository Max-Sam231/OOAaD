using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using App;
using App.Scopes;
using NSubstitute;
using SpaceBattle.Lib;
using SpaceBattle.Server;
using Xunit;
using SpaceBattle.Server.Api;
using SpaceBattle.Server.Transfer;

namespace SpaceBattle.Test
{
    [Collection("Benchmarks")]
    public class HttpTransferAndTwoProcessTests : IDisposable
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

        public HttpTransferAndTwoProcessTests()
        {
            EnsureInitialized();
        }

        public void Dispose()
        {
            EnsureInitialized();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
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

        [Fact]
        public void HttpGameTransferTransport_HandlesAllStatusCodesAndNetworkExceptions()
        {
            Assert.Throws<ArgumentNullException>(() => new HttpGameTransferTransport(null!));
            Assert.Throws<ArgumentNullException>(() => TransferTransportFactory.Create(null!, TimeSpan.FromSeconds(1)));
            Assert.Throws<ArgumentOutOfRangeException>(() => TransferTransportFactory.Create(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)), TimeSpan.Zero));

            var defaultTransport = TransferTransportFactory.CreateDefault(TimeSpan.FromSeconds(2));
            Assert.NotNull(defaultTransport);

            var statusCodes = new[]
            {
                HttpStatusCode.OK,
                HttpStatusCode.BadRequest,
                HttpStatusCode.NotFound,
                HttpStatusCode.Conflict,
                HttpStatusCode.InternalServerError,
                HttpStatusCode.ServiceUnavailable,
            };

            foreach (var code in statusCodes)
            {
                var handler = new FakeHttpMessageHandler(req =>
                    new HttpResponseMessage(code)
                    {
                        Content = new StringContent(req.RequestUri!.AbsolutePath + ":" + (int)code),
                    });
                var transport = TransferTransportFactory.Create(handler, TimeSpan.FromSeconds(5));

                var importRes = transport.ImportGame("http://127.0.0.1:9999/", "g-1", "{}");
                Assert.Equal(code == HttpStatusCode.OK, importRes.IsSuccess);
                Assert.Equal((int)code, importRes.StatusCode);

                var forwardRes = transport.ForwardMessage(
                    "http://127.0.0.1:9999",
                    new CommandDescription { Id = "c1", GameId = "g-1", Type = "Commands.Move", GameItemId = 1 });
                Assert.Equal(code == HttpStatusCode.OK, forwardRes.IsSuccess);
                Assert.Equal((int)code, forwardRes.StatusCode);
            }

            var networkFailTransport = TransferTransportFactory.Create(
                new FakeHttpMessageHandler(_ => throw new HttpRequestException("conn-refused")),
                TimeSpan.FromSeconds(5));
            var netRes = networkFailTransport.ImportGame("http://127.0.0.1:9999", "g-1", "{}");
            Assert.False(netRes.IsSuccess);
            Assert.Equal(503, netRes.StatusCode);
            Assert.Contains("conn-refused", netRes.Error);

            var timeoutTransport = TransferTransportFactory.Create(
                new FakeHttpMessageHandler(_ => throw new TaskCanceledException("timed-out")),
                TimeSpan.FromSeconds(5));
            var timeoutRes = timeoutTransport.ForwardMessage(
                "http://127.0.0.1:9999",
                new CommandDescription { Id = "c2", GameId = "g-1", Type = "Commands.Move", GameItemId = 1 });
            Assert.False(timeoutRes.IsSuccess);
            Assert.Equal(504, timeoutRes.StatusCode);
            Assert.Contains("timed-out", timeoutRes.Error);

            var badUriRes = timeoutTransport.ImportGame("not-a-uri", "g-1", "{}");
            Assert.False(badUriRes.IsSuccess);
            Assert.Equal(503, badUriRes.StatusCode);
        }

        [Fact]
        public async Task ForwardRemoteMessageCommand_AndAsyncChannelCommandReceiver_HandleFifoBackpressureAndExceptions()
        {
            EnsureInitialized();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
            var root = Ioc.Resolve<object>("IoC.Scope.Current");
            var scope = Ioc.Resolve<object>("IoC.Scope.Create", root);

            var handled = new List<Exception>();
            using var handledSignal = new SemaphoreSlim(0);
            new InSeparateScopeCommand(
                scope,
                new DelegatingCommand(() =>
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Exception.Handle",
                        (Func<object[], object>)(args => new DelegatingCommand(() =>
                        {
                            lock (handled)
                            {
                                handled.Add((Exception)args[1]);
                            }

                            handledSignal.Release();
                        }))).Execute())).Execute();

            var mockTransport = Substitute.For<IGameTransferTransport>();
            var desc = new CommandDescription { Id = "c1", GameId = "g1", Type = "Commands.Move", GameItemId = 1 };

            Assert.Throws<ArgumentNullException>(() => new ForwardRemoteMessageCommand(null!, "http://localhost", desc));
            Assert.Throws<ArgumentException>(() => new ForwardRemoteMessageCommand(mockTransport, " ", desc));
            Assert.Throws<ArgumentNullException>(() => new ForwardRemoteMessageCommand(mockTransport, "http://localhost", null!));

            mockTransport.ForwardMessage("http://localhost", desc)
                .Returns(new TransferResponse { IsSuccess = true, StatusCode = 200 });
            new InSeparateScopeCommand(scope, new ForwardRemoteMessageCommand(mockTransport, "http://localhost", desc)).Execute();
            Assert.Empty(handled);

            mockTransport.ForwardMessage("http://localhost", desc)
                .Returns(new TransferResponse { IsSuccess = false, StatusCode = 503, Error = "busy" });
            new InSeparateScopeCommand(scope, new ForwardRemoteMessageCommand(mockTransport, "http://localhost", desc)).Execute();
            Assert.True(await handledSignal.WaitAsync(Timeout));
            Assert.Single(handled);

            Assert.Throws<ArgumentOutOfRangeException>(() => AsyncChannelCommandReceiverFactory.Create(0, scope));
            Assert.Throws<ArgumentNullException>(() => AsyncChannelCommandReceiverFactory.Create(1, null!));

            var receiver = AsyncChannelCommandReceiverFactory.Create(1, scope);
            Assert.Throws<ArgumentNullException>(() => receiver.TryReceive(null!));

            using var firstEntered = new SemaphoreSlim(0);
            using var releaseFirst = new ManualResetEventSlim();
            var executedOrder = new List<int>();

            receiver.Receive(new TestActionCommand(() =>
            {
                firstEntered.Release();
                releaseFirst.Wait(Timeout);
                executedOrder.Add(1);
            }));
            Assert.True(await firstEntered.WaitAsync(Timeout));

            Assert.True(receiver.TryReceive(new TestActionCommand(() => executedOrder.Add(2))));
            Assert.False(receiver.TryReceive(new TestActionCommand(() => executedOrder.Add(999))));
            Assert.Throws<InvalidOperationException>(() => receiver.Receive(new TestActionCommand(() => { })));

            releaseFirst.Set();

            var spin = DateTime.UtcNow.Add(Timeout);
            while (!receiver.TryReceive(new TestActionCommand(() => throw new InvalidOperationException("worker-boom")))
                   && DateTime.UtcNow < spin)
            {
                await Task.Delay(5);
            }

            Assert.True(await handledSignal.WaitAsync(Timeout));
            await receiver.DisposeAsync();

            Assert.Equal(new[] { 1, 2 }, executedOrder);
            lock (handled)
            {
                Assert.Contains(handled, ex => ex.Message == "worker-boom");
            }
        }

        [Fact]
        public async Task LiveTwoServerHttpMigration_MovesGameWithActiveActionAndInFlightCommand_Preserves2Pc_AndReattachesOn409OrFailure()
        {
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
                        "AngularVelocity": { "type": "SpaceBattle.Lib.Angle", "value": [2, 8] },
                        "Speed": { "type": "System.Int32", "value": 1 },
                        "Fuel": { "type": "System.Int32", "value": 20 }
                      }
                    }
                  ],
                  "actions": {
                    "Move": { "steps": ["Commands.Move"], "order": [] },
                    "Rotate": { "steps": ["Commands.Rotate"], "order": [] },
                    "MutateAndFail": {
                      "steps": ["Commands.DrainFuel", "Commands.FailStep"],
                      "order": ["Commands.DrainFuel before Commands.FailStep"]
                    }
                  }
                }
                """;

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var startedA = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            var startedB = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);

            ServerRuntimeState? runtimeA = null;
            ServerRuntimeState? runtimeB = null;
            IServerExceptionRecording? exceptionsB = null;
            IGameConnectionRegistry? connectionsB = null;
            TransferableGame? gameOnA = null;
            TransferableGame? conflictGameOnA = null;

            var serverA = ServerBootstrap.RunAsync(
                ["--urls", "http://127.0.0.1:0"],
                cts.Token,
                _ =>
                {
                    runtimeA = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                    var holderA = Ioc.Resolve<ScopeParentHolder>("Server.Scope.Holder");
                    var baseA = (IDictionary<string, Func<object[], object>>)holderA.Current;
                    baseA["Game.Transfer.Quarantine.Duration"] = _ => TimeSpan.FromMilliseconds(150);
                    baseA["Commands.DrainFuel"] = args => new DelegatingCommand(() => ((IDictionary<string, object>)args[0])["Fuel"] = 0);
                    baseA["Commands.FailStep"] = _ => new DelegatingCommand(() => throw new InvalidOperationException("tx-abort"));
                    baseA["Game.Rules.NamedSimple"] = _ => new DelegatingCommand(() => { });

                    var threadA = runtimeA.Threads[0];
                    gameOnA = Ioc.Resolve<TransferableGame>("Game.Create.Transferable", threadA, 8, "", "game-live", rulesJson);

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
                    gameOnA.ActiveActions.Register(
                        new ActiveActionDescriptor
                        {
                            BridgeId = "b-ship-move",
                            GameItemId = 1,
                            ActionType = "Macro.Move",
                            PropertyKey = "MoveCommand",
                        },
                        bridge);
                    gameOnA.NextEntityId = 77;
                    new InSeparateScopeCommand(
                        gameOnA.Scope,
                        new DelegatingCommand(() => Ioc.Resolve<ICommandReceiver>("Game.Command.Receiver").Receive(bridge))).Execute();

                    var v2Rules = rulesJson.Replace("\"1.0.0\"", "\"9.9.9\"");
                    conflictGameOnA = Ioc.Resolve<TransferableGame>("Game.Create.Transferable", threadA, 8, "", "game-conflict", v2Rules);
                },
                uri => startedA.TrySetResult(uri));

            var serverB = ServerBootstrap.RunAsync(
                ["--urls", "http://127.0.0.1:0"],
                cts.Token,
                _ =>
                {
                    runtimeB = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                    exceptionsB = Ioc.Resolve<IServerExceptionRecording>("Server.Exceptions");
                    runtimeB.SupportedRulesVersions.Add("1.0.0");
                    var holderB = Ioc.Resolve<ScopeParentHolder>("Server.Scope.Holder");
                    new InSeparateScopeCommand(
                        holderB.Current,
                        new DelegatingCommand(() => connectionsB = Ioc.Resolve<IGameConnectionRegistry>("Server.Connections"))).Execute();
                    var baseB = (IDictionary<string, Func<object[], object>>)holderB.Current;
                    baseB["Commands.DrainFuel"] = args => new DelegatingCommand(() => ((IDictionary<string, object>)args[0])["Fuel"] = 0);
                    baseB["Commands.FailStep"] = _ => new DelegatingCommand(() => throw new InvalidOperationException("tx-abort"));

                    var fullRoute = new ThreadGameEndpointRoute(_ => false, _ => new DelegatingCommand(() => { }));
                    Ioc.Resolve<IGameRouter>("Server.Router").Register("game-full", fullRoute);
                },
                uri => startedB.TrySetResult(uri));

            var uriA = await startedA.Task.WaitAsync(cts.Token);
            var uriB = await startedB.Task.WaitAsync(cts.Token);

            using var http = new HttpClient();

            foreach (var invalidStartBody in new[]
                     {
                         "{",
                         "null",
                         "{\"game_id\":\"\",\"target_url\":\"http://127.0.0.1:1\"}",
                         "{\"game_id\":\"g\",\"target_url\":\"\"}",
                         "{\"game_id\":\"g\",\"target_url\":\"not-a-uri\"}",
                         "{\"game_id\":\"g\",\"target_url\":\"ftp://127.0.0.1:1\"}",
                     })
            {
                using var badStart = await http.PostAsync(
                    new Uri(uriA, "/migrate/start"),
                    new StringContent(invalidStartBody, Encoding.UTF8, "application/json"),
                    cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, badStart.StatusCode);
            }

            using (var missingStart = await http.PostAsync(
                new Uri(uriA, "/migrate/start"),
                new StringContent(
                    JsonSerializer.Serialize(new MigrateStartRequest { GameId = "no-such-game", TargetUrl = uriB.ToString() }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token))
            {
                Assert.Equal(HttpStatusCode.NotFound, missingStart.StatusCode);
            }

            foreach (var invalidImportBody in new[]
                     {
                         "{",
                         "null",
                         "{\"game_id\":\"\",\"snapshot_json\":\"{}\"}",
                         "{\"game_id\":\"x\",\"snapshot_json\":\"\"}",
                         "{\"game_id\":\"x\",\"snapshot_json\":\"{\"}",
                     })
            {
                using var badImport = await http.PostAsync(
                    new Uri(uriB, "/migrate/import"),
                    new StringContent(invalidImportBody, Encoding.UTF8, "application/json"),
                    cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, badImport.StatusCode);
            }

            var namedSnapshotJson = GameSnapshotSerializer.Serialize(new GameSnapshot
            {
                GameId = "game-named-import",
                Rules = "NamedSimple",
                CommandLimit = 4,
            });
            using (var mismatchImport = await http.PostAsync(
                new Uri(uriA, "/migrate/import"),
                new StringContent(
                    JsonSerializer.Serialize(new MigrateImportRequest { GameId = "alias-id", SnapshotJson = namedSnapshotJson }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token))
            {
                Assert.Equal(HttpStatusCode.BadRequest, mismatchImport.StatusCode);
            }

            using (var namedImportOk = await http.PostAsync(
                new Uri(uriA, "/migrate/import"),
                new StringContent(
                    JsonSerializer.Serialize(new MigrateImportRequest { GameId = "game-named-import", SnapshotJson = namedSnapshotJson }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token))
            {
                Assert.Equal(HttpStatusCode.OK, namedImportOk.StatusCode);
            }

            foreach (var invalidForwardBody in new[]
                     {
                         "{",
                         "null",
                         "{\"game_id\":\"\",\"type\":\"Macro.Move\",\"game_item_id\":1}",
                         "{\"game_id\":\"g\",\"type\":\"\",\"game_item_id\":1}",
                     })
            {
                using var badForward = await http.PostAsync(
                    new Uri(uriB, "/migrate/forward"),
                    new StringContent(invalidForwardBody, Encoding.UTF8, "application/json"),
                    cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, badForward.StatusCode);
            }

            using (var missingForward = await http.PostAsync(
                new Uri(uriB, "/migrate/forward"),
                new StringContent("{\"game_id\":\"missing\",\"type\":\"Macro.Move\",\"game_item_id\":1}", Encoding.UTF8, "application/json"),
                cts.Token))
            {
                Assert.Equal(HttpStatusCode.NotFound, missingForward.StatusCode);
            }

            using (var fullForward = await http.PostAsync(
                new Uri(uriB, "/migrate/forward"),
                new StringContent("{\"game_id\":\"game-full\",\"type\":\"Macro.Move\",\"game_item_id\":1}", Encoding.UTF8, "application/json"),
                cts.Token))
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable, fullForward.StatusCode);
            }

            using (var conflictResp = await http.PostAsync(
                new Uri(uriA, "/migrate/start"),
                new StringContent(
                    JsonSerializer.Serialize(new MigrateStartRequest { GameId = "game-conflict", TargetUrl = uriB.ToString() }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token))
            {
                Assert.Equal(HttpStatusCode.Conflict, conflictResp.StatusCode);
            }

            Assert.False(conflictGameOnA!.QuantumState.IsDetached);
            Assert.True(runtimeA!.Games.ContainsKey("game-conflict"));

            using (var unreachableResp = await http.PostAsync(
                new Uri(uriA, "/migrate/start"),
                new StringContent(
                    JsonSerializer.Serialize(new MigrateStartRequest { GameId = "game-conflict", TargetUrl = "https://127.0.0.1:1" }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token))
            {
                Assert.Equal(HttpStatusCode.BadGateway, unreachableResp.StatusCode);
            }

            Assert.False(conflictGameOnA.QuantumState.IsDetached);

            var waitMove = DateTime.UtcNow.AddSeconds(5);
            while ((await ReadOnThreadAsync(gameOnA!, g => ((Vector)g.Repository.Get(1)["Position"])[0], cts.Token)) < 2 && DateTime.UtcNow < waitMove)
            {
                await Task.Delay(10, cts.Token);
            }

            using (var migrateOk = await http.PostAsync(
                new Uri(uriA, "/migrate/start"),
                new StringContent(
                    JsonSerializer.Serialize(new MigrateStartRequest { GameId = "game-live", TargetUrl = uriB.ToString() }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token))
            {
                Assert.Equal(HttpStatusCode.OK, migrateOk.StatusCode);
            }

            Assert.True(runtimeB!.Games.TryGetValue("game-live", out var restoredEntry));
            var restoredOnB = restoredEntry.Game;
            var (nextEntityIdOnB, shipOnB) = await ReadOnThreadAsync(restoredOnB, g => (g.NextEntityId, g.Repository.Get(1)), cts.Token);
            Assert.Equal(77, nextEntityIdOnB);
            Assert.IsType<TransactionalGameItem>(shipOnB);

            var duplicateSnap = GameSnapshotSerializer.Serialize(new GameSnapshot
            {
                GameId = "game-live",
                RulesVersion = "1.0.0",
                RulesConfig = rulesJson,
                CommandLimit = 4,
            });
            using (var duplicateImport = await http.PostAsync(
                new Uri(uriB, "/migrate/import"),
                new StringContent(
                    JsonSerializer.Serialize(new MigrateImportRequest { GameId = "game-live", SnapshotJson = duplicateSnap }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token))
            {
                Assert.Equal(HttpStatusCode.Conflict, duplicateImport.StatusCode);
            }

            using var wsB = new ClientWebSocket();
            await wsB.ConnectAsync(new Uri($"ws://127.0.0.1:{uriB.Port}/ws?gameId=game-live"), cts.Token);
            var waitWsSubscribed = DateTime.UtcNow.AddSeconds(5);
            while (connectionsB!.GetConnectionCount("game-live") == 0 && DateTime.UtcNow < waitWsSubscribed)
            {
                await Task.Delay(5, cts.Token);
            }

            Assert.Equal(1, connectionsB.GetConnectionCount("game-live"));

            var stepBeforeRotate = await ReadOnThreadAsync(restoredOnB, g => g.CurrentStep, cts.Token);
            using (var inFlightForward = await http.PostAsync(
                new Uri(uriA, "/migrate/forward"),
                new StringContent(
                    JsonSerializer.Serialize(new CommandDescription
                    {
                        Id = "inflight-rotate",
                        GameId = "game-live",
                        PlayerId = "player-1",
                        Type = "Macro.Rotate",
                        GameItemId = 1,
                        Step = stepBeforeRotate,
                    }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token))
            {
                Assert.Equal(HttpStatusCode.OK, inFlightForward.StatusCode);
            }

            var wsBuffer = new byte[8192];
            var wsFrame = await wsB.ReceiveAsync(wsBuffer.AsMemory(), cts.Token);
            using (var wsDoc = JsonDocument.Parse(Encoding.UTF8.GetString(wsBuffer, 0, wsFrame.Count)))
            {
                Assert.Equal("state", wsDoc.RootElement.GetProperty("kind").GetString());
                Assert.Equal("game-live", wsDoc.RootElement.GetProperty("game_id").GetString());
            }

            await wsB.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);

            var waitOnB = DateTime.UtcNow.AddSeconds(5);
            while ((await ReadOnThreadAsync(restoredOnB, g => ((Angle)g.Repository.Get(1)["Angle"]).Numerator, cts.Token)) != 2 && DateTime.UtcNow < waitOnB)
            {
                await Task.Delay(10, cts.Token);
            }

            Assert.Equal(new Angle(2, 8), await ReadOnThreadAsync(restoredOnB, g => (Angle)g.Repository.Get(1)["Angle"], cts.Token));

            var stepBeforeRollback = await ReadOnThreadAsync(restoredOnB, g => g.CurrentStep, cts.Token);
            using (var txRollbackForward = await http.PostAsync(
                new Uri(uriB, "/migrate/forward"),
                new StringContent(
                    JsonSerializer.Serialize(new CommandDescription
                    {
                        Id = "tx-fail-check",
                        GameId = "game-live",
                        PlayerId = "player-1",
                        Type = "Macro.MutateAndFail",
                        GameItemId = 1,
                        Step = stepBeforeRollback,
                    }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token))
            {
                Assert.Equal(HttpStatusCode.OK, txRollbackForward.StatusCode);
            }

            var waitTxAbort = DateTime.UtcNow.AddSeconds(5);
            while (!exceptionsB!.Snapshot().Any(ex => ex.Message == "tx-abort") && DateTime.UtcNow < waitTxAbort)
            {
                await Task.Delay(10, cts.Token);
            }

            Assert.Contains(exceptionsB.Snapshot(), ex => ex.Message == "tx-abort");
            Assert.Equal(20, await ReadOnThreadAsync(restoredOnB, g => (int)g.Repository.Get(1)["Fuel"], cts.Token));

            var waitContinuousMove = DateTime.UtcNow.AddSeconds(5);
            while ((await ReadOnThreadAsync(restoredOnB, g => ((Vector)g.Repository.Get(1)["Position"])[1], cts.Token)) < 2 && DateTime.UtcNow < waitContinuousMove)
            {
                await Task.Delay(10, cts.Token);
            }

            Assert.True((await ReadOnThreadAsync(restoredOnB, g => ((Vector)g.Repository.Get(1)["Position"])[1], cts.Token)) >= 2);

            await http.PostAsync(new Uri(uriA, "/admin/shutdown"), null, cts.Token);
            await http.PostAsync(new Uri(uriB, "/admin/shutdown"), null, cts.Token);
            await Task.WhenAll(serverA, serverB).WaitAsync(cts.Token);
        }

        [Fact]
        public async Task MigrateGameToRemoteCommand_RollsBackBufferedCommandsWhenImportFails()
        {
            EnsureInitialized();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
            var rootScope = Ioc.Resolve<object>("IoC.Scope.Current");
            var serverScope = Ioc.Resolve<object>("IoC.Scope.Create", rootScope);

            var connections = new GameConnectionRegistry();
            var baseInitializer = new DelegatingCommand(() =>
            {
                new RegisterIoCDependencySnapshotCodecs().Execute();
                new RegisterIoCDependencyAdapter(typeof(IRotatingObject)).Execute();
                new RegisterIoCDependencyRotateCommand().Execute();
                new RegisterIoCDependencyCommandInjectable().Execute();
                new RegisterIoCDependencyMacroCommand().Execute();
                new RegisterIoCDependencyAuthorizeCommand().Execute();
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
            var thread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            var rulesJson = """
                {
                  "version": "1.0.0",
                  "entities": [
                    {
                      "id": 1,
                      "properties": {
                        "Angle": { "type": "SpaceBattle.Lib.Angle", "value": [0, 8] },
                        "AngularVelocity": { "type": "SpaceBattle.Lib.Angle", "value": [1, 8] }
                      }
                    }
                  ],
                  "actions": {
                    "Rotate": { "steps": ["Commands.Rotate"], "order": [] }
                  }
                }
                """;

            var game = Ioc.Resolve<TransferableGame>("Game.Create.Transferable", thread, 4, "", "g-rb", rulesJson);
            thread.Start();

            var failingTransport = Substitute.For<IGameTransferTransport>();
            failingTransport.ImportGame(Arg.Any<string>(), "g-rb", Arg.Any<string>())
                .Returns(_ =>
                {
                    router.Route(new CommandDescription
                    {
                        GameId = "g-rb",
                        Type = "Macro.Rotate",
                        GameItemId = 1,
                        Step = 0,
                    });
                    Thread.Sleep(25);
                    return new TransferResponse { IsSuccess = false, StatusCode = 409, Error = "version_mismatch" };
                });

            Assert.Throws<ArgumentNullException>(() => new MigrateGameToRemoteCommand(null!, "http://b", runtime, router, failingTransport, serverScope));
            Assert.Throws<ArgumentNullException>(() => new MigrateGameToRemoteCommand("g-rb", null!, runtime, router, failingTransport, serverScope));
            Assert.Throws<ArgumentNullException>(() => new MigrateGameToRemoteCommand("g-rb", "http://b", null!, router, failingTransport, serverScope));
            Assert.Throws<ArgumentNullException>(() => new MigrateGameToRemoteCommand("g-rb", "http://b", runtime, null!, failingTransport, serverScope));
            Assert.Throws<ArgumentNullException>(() => new MigrateGameToRemoteCommand("g-rb", "http://b", runtime, router, null!, serverScope));
            Assert.Throws<ArgumentNullException>(() => new MigrateGameToRemoteCommand("g-rb", "http://b", runtime, router, failingTransport, null!));

            var migrateCmd = new MigrateGameToRemoteCommand("g-rb", "http://127.0.0.1:9999", runtime, router, failingTransport, serverScope);
            var ex = Assert.Throws<RemoteMigrationFailedException>(migrateCmd.Execute);
            Assert.Equal(409, ex.StatusCode);

            var spin = DateTime.UtcNow.Add(Timeout);
            while (ReadOnThread(game, g => ((Angle)g.Repository.Get(1)["Angle"]).Numerator) != 1 && DateTime.UtcNow < spin)
            {
                Thread.Sleep(5);
            }

            Assert.Equal(new Angle(1, 8), ReadOnThread(game, g => (Angle)g.Repository.Get(1)["Angle"]));
            Assert.Equal(0, thread.State.ActiveProxies);
            var stepAfterRollback = ReadOnThread(game, g => g.CurrentStep);
            Assert.Equal(
                MessageRoutingStatus.Accepted,
                router.Route(new CommandDescription
                {
                    Id = "post-rollback-msg",
                    GameId = "g-rb",
                    PlayerId = "",
                    Type = "Macro.Rotate",
                    GameItemId = 1,
                    Step = stepAfterRollback,
                }));

            var throwingTransport = Substitute.For<IGameTransferTransport>();
            throwingTransport.ImportGame(Arg.Any<string>(), "g-rb", Arg.Any<string>())
                .Returns<TransferResponse>(_ => throw new InvalidOperationException("transport-exploded"));
            var throwingMigrateCmd = new MigrateGameToRemoteCommand("g-rb", "http://127.0.0.1:9999", runtime, router, throwingTransport, serverScope);
            var throwEx = Assert.Throws<RemoteMigrationFailedException>(throwingMigrateCmd.Execute);
            Assert.Equal(502, throwEx.StatusCode);
            Assert.False(game.QuantumState.IsDetached);
            Assert.Equal(0, thread.State.ActiveProxies);

            using var importEntered = new ManualResetEventSlim();
            using var releaseImport = new ManualResetEventSlim();
            var blockingTransport = Substitute.For<IGameTransferTransport>();
            blockingTransport.ImportGame(Arg.Any<string>(), "g-rb", Arg.Any<string>())
                .Returns(_ =>
                {
                    importEntered.Set();
                    releaseImport.Wait(Timeout);
                    return new TransferResponse { IsSuccess = false, StatusCode = 503, Error = "busy" };
                });
            var blockingMigrateCmd = new MigrateGameToRemoteCommand("g-rb", "http://127.0.0.1:9999", runtime, router, blockingTransport, serverScope);
            var firstAttempt = Task.Run(() => Assert.Throws<RemoteMigrationFailedException>(blockingMigrateCmd.Execute));
            Assert.True(importEntered.Wait(Timeout));

            var reentrantEx = Assert.Throws<RemoteMigrationFailedException>(blockingMigrateCmd.Execute);
            Assert.Equal(409, reentrantEx.StatusCode);

            releaseImport.Set();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
            Assert.Equal(503, (await firstAttempt.WaitAsync(Timeout)).StatusCode);
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", serverScope).Execute();
            Assert.False(game.QuantumState.IsDetached);
            Assert.Equal(0, thread.State.ActiveProxies);

            var boundedServerScope = Ioc.Resolve<object>("IoC.Scope.Create", rootScope);
            new InSeparateScopeCommand(
                boundedServerScope,
                new DelegatingCommand(() =>
                {
                    new RegisterIoCDependencyEndpoint().Execute();
                    new RegisterIoCDependencyServerThread().Execute();
                    Ioc.Resolve<ICommand>("IoC.Register", "Exception.Handle", (Func<object[], object>)(_ => new DelegatingCommand(() => { }))).Execute();
                    new RegisterIoCDependencyScopeHierarchy(rootScope, baseInitializer).Execute();
                    new RegisterIoCDependencyTransferableGame().Execute();

                    var boundedRuntime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                    var boundedWorker = Ioc.Resolve<ServerThread>("Server.Thread.Create", 1);
                    boundedRuntime.EnsureThreadTracked(boundedWorker);
                    Assert.True(boundedWorker.TryReceive(new DelegatingCommand(() => { })));
                })).Execute();

            var validImportPayload = JsonSerializer.Serialize(new MigrateImportRequest
            {
                GameId = "g-full-503",
                SnapshotJson = GameSnapshotSerializer.Serialize(new GameSnapshot
                {
                    GameId = "g-full-503",
                    RulesVersion = "1.0.0",
                    RulesConfig = rulesJson,
                    CommandLimit = 4,
                }),
            });
            var importFullResult = TransferHttpRequestBuilder.ExecuteMigrateImport(validImportPayload, boundedServerScope);
            Assert.Equal(503, importFullResult.StatusCode);

            using var txReady = new ManualResetEventSlim();
            thread.Receive(new DelegatingCommand(() =>
            {
                game.Transactions.Begin();
                txReady.Set();
            }));
            Assert.True(txReady.Wait(Timeout));

            Assert.Throws<InvalidOperationException>(migrateCmd.Execute);
            Assert.False(game.QuantumState.IsDetached);

            using var txCleaned = new ManualResetEventSlim();
            thread.Receive(new DelegatingCommand(() =>
            {
                game.Transactions.Rollback();
                txCleaned.Set();
            }));
            Assert.True(txCleaned.Wait(Timeout));

            using var okImportEntered = new ManualResetEventSlim();
            using var releaseOkImport = new ManualResetEventSlim();
            using var allThreeForwarded = new CountdownEvent(3);
            var forwardedIds = new ConcurrentQueue<string>();
            var okTransport = Substitute.For<IGameTransferTransport>();
            okTransport.ImportGame(Arg.Any<string>(), "g-rb", Arg.Any<string>())
                .Returns(_ =>
                {
                    okImportEntered.Set();
                    releaseOkImport.Wait(Timeout);
                    return new TransferResponse { IsSuccess = true, StatusCode = 200, Error = "" };
                });
            okTransport.ForwardMessage(Arg.Any<string>(), Arg.Any<CommandDescription>())
                .Returns(call =>
                {
                    forwardedIds.Enqueue(call.ArgAt<CommandDescription>(1).Id);
                    allThreeForwarded.Signal();
                    return new TransferResponse { IsSuccess = true, StatusCode = 200, Error = "" };
                });

            var okMigrateCmd = new MigrateGameToRemoteCommand("g-rb", "http://127.0.0.1:9999", runtime, router, okTransport, serverScope);
            var okMigrateTask = Task.Run(okMigrateCmd.Execute);
            Assert.True(okImportEntered.Wait(Timeout));

            Assert.Equal(
                MessageRoutingStatus.Accepted,
                router.Route(new CommandDescription
                {
                    Id = "buffered-during-ok",
                    GameId = "g-rb",
                    PlayerId = "",
                    Type = "Macro.Rotate",
                    GameItemId = 1,
                    Step = 0,
                }));

            var waitBuffered = DateTime.UtcNow.Add(Timeout);
            while (thread.Scheduler.HasReady && DateTime.UtcNow < waitBuffered)
            {
                Thread.Sleep(5);
            }

            releaseOkImport.Set();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
            await okMigrateTask.WaitAsync(Timeout);
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", serverScope).Execute();

            game.Sending.Send(new CommandDescription
            {
                Id = "during-quarantine",
                GameId = "g-rb",
                PlayerId = "",
                Type = "Macro.Rotate",
                GameItemId = 1,
                Step = 1,
            });

            var waitQuarantineRetire = DateTime.UtcNow.Add(Timeout);
            while (thread.State.ActiveProxies > 0 && DateTime.UtcNow < waitQuarantineRetire)
            {
                Thread.Sleep(5);
            }

            Assert.Equal(0, thread.State.ActiveProxies);
            Assert.Equal(
                MessageRoutingStatus.Accepted,
                router.Route(new CommandDescription
                {
                    Id = "after-quarantine-retired",
                    GameId = "g-rb",
                    PlayerId = "",
                    Type = "Macro.Rotate",
                    GameItemId = 1,
                    Step = 2,
                }));

            Assert.True(allThreeForwarded.Wait(Timeout));
            Assert.Contains("buffered-during-ok", forwardedIds);
            Assert.Contains("during-quarantine", forwardedIds);
            Assert.Contains("after-quarantine-retired", forwardedIds);

            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
            await runtime.DisposeRemoteChannelsAsync();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", serverScope).Execute();

            Ioc.Resolve<ICommand>("Server.Thread.Stop.Soft", thread).Execute();
            Assert.True(thread.Join(Timeout));
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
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

        private sealed class FakeHttpMessageHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

            public FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
            {
                _handler = handler;
            }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                return Task.FromResult(_handler(request));
            }
        }
    }
}
