using System.Net;
using System.Net.Sockets;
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
    public class MatchReplayTests : IDisposable
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

        public MatchReplayTests()
        {
            EnsureInitialized();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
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

        private static int GetFreeTcpPort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        private static GameSnapshot CreateMinimalSnapshot(string gameId = "g-1", long currentStep = 0)
        {
            return new GameSnapshot
            {
                SchemaVersion = 2,
                GameId = gameId,
                RulesVersion = "1.0.0",
                Rules = "Standard",
                RulesConfig = "",
                CurrentStep = currentStep,
                NextEntityId = 2,
                CommandLimit = 4,
            };
        }

        [Fact]
        public void Registry_Recorder_AndRecordCommand_Handle2PcNestingRollbackAndValidation()
        {
            var registry = new MatchReplayRegistry();
            var initial = CreateMinimalSnapshot();
            var recorder = new TransactionalReplayRecorder(initial);

            Assert.Throws<ArgumentNullException>(() => new TransactionalReplayRecorder(null!));
            Assert.Throws<ArgumentException>(() => registry.Register("", recorder));
            Assert.Throws<ArgumentNullException>(() => registry.Register("g-1", null!));
            Assert.Throws<ArgumentException>(() => registry.TryGet(" ", out _));
            Assert.Throws<ArgumentException>(() => registry.Unregister(""));

            Assert.False(registry.TryGet("g-1", out _));
            registry.Register("g-1", recorder);
            Assert.True(registry.TryGet("g-1", out var found));
            Assert.Same(recorder, found);
            Assert.True(registry.Unregister("g-1"));
            Assert.False(registry.Unregister("g-1"));

            var cmd0 = new CommandDescription { Id = "c0", GameId = "g-1", Type = "Commands.Move", GameItemId = 1, Step = 0 };
            var cmd1 = new CommandDescription { Id = "c1", GameId = "g-1", Type = "Commands.Rotate", GameItemId = 1, Step = 1 };
            var cmd2 = new CommandDescription { Id = "c2", GameId = "g-1", Type = "Commands.Move", GameItemId = 1, Step = 2 };
            var cmd3 = new CommandDescription { Id = "c3", GameId = "g-1", Type = "Commands.Move", GameItemId = 1, Step = 3 };

            Assert.Throws<ArgumentNullException>(() => recorder.Record(null!));
            recorder.Record(cmd0);
            Assert.Single(recorder.RecordedCommands);

            recorder.Begin();
            recorder.Record(cmd1);
            Assert.Single(recorder.RecordedCommands);
            recorder.Rollback();
            Assert.Single(recorder.RecordedCommands);

            recorder.Begin();
            recorder.Begin();
            recorder.Record(cmd1);
            recorder.Commit();
            Assert.Single(recorder.RecordedCommands);
            recorder.Rollback();
            Assert.Single(recorder.RecordedCommands);

            recorder.Begin();
            recorder.Begin();
            recorder.Record(cmd2);
            recorder.Commit();
            recorder.Record(cmd3);
            recorder.Commit();

            Assert.Equal(new[] { "c0", "c2", "c3" }, recorder.RecordedCommands.Select(c => c.Id));

            var built = recorder.BuildReplay();
            Assert.Equal(1, built.SchemaVersion);
            Assert.Same(initial, built.InitialSnapshot);
            Assert.Equal(3, built.Commands.Count);

            var inner = Substitute.For<ICommand>();
            Assert.Throws<ArgumentNullException>(() => new RecordMessageCommand(null!, cmd0, recorder));
            Assert.Throws<ArgumentNullException>(() => new RecordMessageCommand(inner, null!, recorder));
            Assert.Throws<ArgumentNullException>(() => new RecordMessageCommand(inner, cmd0, null!));

            var recordCmd = new RecordMessageCommand(inner, cmd1, recorder);
            recordCmd.Execute();
            inner.Received(1).Execute();
            Assert.Equal(4, recorder.RecordedCommands.Count);

            var failingInner = Substitute.For<ICommand>();
            failingInner.When(c => c.Execute()).Do(_ => throw new InvalidOperationException("boom"));
            var failingRecordCmd = new RecordMessageCommand(failingInner, cmd1, recorder);
            Assert.Throws<InvalidOperationException>(failingRecordCmd.Execute);
            Assert.Equal(4, recorder.RecordedCommands.Count);
        }

        [Fact]
        public void MatchReplaySerializer_RoundTripsAndRejectsMalformedPayloads()
        {
            Assert.Throws<ArgumentNullException>(() => MatchReplaySerializer.Serialize(null!));
            Assert.Throws<ArgumentNullException>(() => MatchReplaySerializer.SerializeFrames(null!));
            Assert.Throws<ArgumentNullException>(() => MatchReplayBuilder.Build(null!, Array.Empty<CommandDescription>()));
            Assert.Throws<ArgumentNullException>(() => MatchReplayBuilder.Build(CreateMinimalSnapshot(), null!));
            Assert.Throws<ArgumentNullException>(() => MatchReplayBuilder.CreateDemoReplay(null!, new MatchReplayRegistry()));
            Assert.Throws<ArgumentNullException>(() => MatchReplayBuilder.CreateDemoReplay(new object(), null!));

            var replay = MatchReplayBuilder.Build(
                CreateMinimalSnapshot("g-ser", 1),
                new[]
                {
                    new CommandDescription
                    {
                        Id = "m1",
                        GameId = "g-ser",
                        PlayerId = "p1",
                        Type = "Macro.Move",
                        GameItemId = 1,
                        Step = 1,
                    },
                });

            var json = MatchReplaySerializer.Serialize(replay);
            var restored = MatchReplaySerializer.Deserialize(json);
            Assert.Equal(1, restored.SchemaVersion);
            Assert.Equal("g-ser", restored.InitialSnapshot.GameId);
            Assert.Equal("m1", Assert.Single(restored.Commands).Id);

            Assert.Throws<InvalidOperationException>(() => MatchReplaySerializer.Deserialize("{"));
            Assert.Throws<InvalidOperationException>(() => MatchReplaySerializer.Deserialize("null"));
            Assert.Throws<InvalidOperationException>(() => MatchReplaySerializer.Deserialize("{\"schema_version\":2,\"initial_snapshot\":null,\"commands\":[]}"));
            Assert.Throws<InvalidOperationException>(() => MatchReplaySerializer.Deserialize("{\"schema_version\":1,\"initial_snapshot\":null,\"commands\":null}"));
            Assert.Throws<InvalidOperationException>(() => MatchReplaySerializer.Deserialize("{\"schema_version\":1,\"initial_snapshot\":null,\"commands\":[null]}"));
            Assert.Throws<InvalidOperationException>(() => MatchReplaySerializer.Deserialize("{\"schema_version\":1,\"initial_snapshot\":null,\"commands\":[{\"type\":\"\"}]}"));
            Assert.Throws<InvalidOperationException>(() => MatchReplaySerializer.Deserialize("{\"schema_version\":1,\"initial_snapshot\":{\"schema_version\":1},\"commands\":[]}"));
        }

        [Fact]
        public void Replay_SeekAndBranch_WorkWithNamedRulesNonSerializablePropertiesAndWhatIfOverride()
        {
            var rootScope = Ioc.Resolve<object>("IoC.Scope.Current");
            var flatScope = Ioc.Resolve<object>("IoC.Scope.Create", rootScope);

            new InSeparateScopeCommand(
                flatScope,
                new DelegatingCommand(() =>
                {
                    var connections = new GameConnectionRegistry();
                    var exceptions = new ServerExceptionRecording();

                    new RegisterIoCDependencyEndpoint().Execute();
                    new RegisterIoCDependencyServerThread().Execute();
                    new RegisterIoCDependencySnapshotCodecs().Execute();
                    new RegisterIoCDependencyAdapterFactory().Execute();
                    new RegisterIoCDependencyAdapter(typeof(IMovingObject)).Execute();
                    new RegisterIoCDependencyAdapter(typeof(IRotatingObject)).Execute();
                    new RegisterIoCDependencyMoveCommand().Execute();
                    new RegisterIoCDependencyRotateCommand().Execute();
                    new RegisterIoCDependencyMacroCommand().Execute();
                    new RegisterIoCDependencyAuthorizeCommand().Execute();
                    new RegisterIoCDependencyGameRules().Execute();
                    new RegisterIoCDependencyEndpointGameBase(connections, exceptions.Record).Execute();
                    new RegisterIoCDependencyTransferableGame().Execute();
                    new RegisterIoCDependencyReplay().Execute();

                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Commands.Empty",
                        (Func<object[], object>)(_ => new DelegatingCommand(() => { }))).Execute();

                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Game.Rules.NamedDemo",
                        (Func<object[], object>)(_ => new DelegatingCommand(() =>
                        {
                            var repo = Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable");
                            repo.Set(1, Ioc.Resolve<IDictionary<string, object>>(
                                "Game.Item.Create",
                                new Dictionary<string, object>
                                {
                                    ["OwnerId"] = "p1",
                                    ["Position"] = new Vector(0, 0),
                                    ["Angle"] = new Angle(0, 8),
                                    ["Speed"] = 2,
                                    ["AngularVelocity"] = new Angle(1, 8),
                                    ["Engine"] = new DelegatingCommand(() => { }),
                                }));
                            repo.Set(2, Ioc.Resolve<IDictionary<string, object>>(
                                "Game.Item.Create",
                                new Dictionary<string, object>
                                {
                                    ["OwnerId"] = "p2",
                                    ["Position"] = new Vector(10, 10),
                                }));
                        }))).Execute();

                    var thread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
                    var game = Ioc.Resolve<TransferableGame>("Game.Create.Transferable", thread, 4, "NamedDemo");
                    var registry = Ioc.Resolve<IMatchReplayRegistry>("Server.Replays");

                    Assert.Throws<ArgumentNullException>(() => MatchReplayBuilder.AttachToGame(null!, registry));
                    Assert.Throws<ArgumentNullException>(() => MatchReplayBuilder.AttachToGame(game, null!));
                    Assert.Throws<ArgumentNullException>(() => MatchReplayBuilder.ReplayToSnapshot(null!, null, null, flatScope));
                    Assert.Throws<ArgumentNullException>(() => MatchReplayBuilder.ReplayToSnapshot(new MatchReplay { InitialSnapshot = CreateMinimalSnapshot() }, null, null, null!));
                    Assert.Throws<ArgumentNullException>(() => MatchReplayBuilder.BranchToLiveGame(null!, null, "b1", null, flatScope));
                    Assert.Throws<ArgumentException>(() => MatchReplayBuilder.BranchToLiveGame(new MatchReplay { InitialSnapshot = CreateMinimalSnapshot() }, null, "", null, flatScope));
                    Assert.Throws<ArgumentNullException>(() => MatchReplayBuilder.BranchToLiveGame(new MatchReplay { InitialSnapshot = CreateMinimalSnapshot() }, null, "b1", null, null!));

                    new InSeparateScopeCommand(
                        game.Scope,
                        new DelegatingCommand(() =>
                        {
                            var writable = Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable");
                            writable.Remove(2);
                            writable.Set(3, Ioc.Resolve<IDictionary<string, object>>(
                                "Game.Item.Create",
                                new Dictionary<string, object>
                                {
                                    ["OwnerId"] = "p3",
                                    ["Position"] = new Vector(5, 5),
                                }));
                        })).Execute();

                    Ioc.Resolve<ICommand>("Replay.Start", game).Execute();

                    new InSeparateScopeCommand(
                        game.Scope,
                        new DelegatingCommand(() =>
                        {
                            var move0 = new CommandDescription
                            {
                                Id = "m0",
                                GameId = game.GameId,
                                PlayerId = "p1",
                                Type = "Commands.Move",
                                GameItemId = 1,
                                Step = 0,
                            };
                            Ioc.Resolve<ICommand>("Commands.InterpretMessage", move0).Execute();

                            var unauth = new CommandDescription
                            {
                                Id = "bad-auth",
                                GameId = game.GameId,
                                PlayerId = "intruder",
                                Type = "Commands.Move",
                                GameItemId = 1,
                                Step = 1,
                            };
                            Assert.Throws<InvalidOperationException>(
                                () => Ioc.Resolve<ICommand>("Commands.InterpretMessage", unauth).Execute());

                            var move1 = new CommandDescription
                            {
                                Id = "m1",
                                GameId = game.GameId,
                                PlayerId = "",
                                Type = "Commands.Move",
                                GameItemId = 1,
                                Step = 1,
                            };
                            Ioc.Resolve<ICommand>("Commands.InterpretMessage", move1).Execute();
                        })).Execute();

                    Assert.True(registry.TryGet(game.GameId, out var recorder));
                    var replay = recorder.BuildReplay();
                    Assert.Equal(new[] { "m0", "m1" }, replay.Commands.Select(c => c.Id));

                    var fullReplay = Ioc.Resolve<GameSnapshot>("Replay.Seek", replay);
                    var codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs");
                    var shipAfterFull = GameSnapshotBuilder.ReadItem(fullReplay.Items[1], codecs);
                    Assert.Equal(2, fullReplay.CurrentStep);
                    Assert.Equal(new Vector(4, 0), shipAfterFull["Position"]);
                    Assert.False(fullReplay.Items.ContainsKey(2));
                    Assert.True(fullReplay.Items.ContainsKey(3));

                    var step1Replay = Ioc.Resolve<GameSnapshot>("Replay.Seek", replay, (long?)1L);
                    var shipAfterStep1 = GameSnapshotBuilder.ReadItem(step1Replay.Items[1], codecs);
                    Assert.Equal(1, step1Replay.CurrentStep);
                    Assert.Equal(new Vector(2, 0), shipAfterStep1["Position"]);

                    Assert.Throws<ArgumentOutOfRangeException>(
                        () => MatchReplayBuilder.ReplayToSnapshot(replay, -1, null, flatScope));

                    var whatIfRules = """
                        {
                          "version": "2.0.0",
                          "entities": [],
                          "actions": {
                            "DoubleMove": {
                              "steps": ["Commands.Move", "Commands.Rotate"],
                              "order": ["Commands.Move before Commands.Rotate"]
                            }
                          }
                        }
                        """;
                    var whatIfReplay = Ioc.Resolve<GameSnapshot>("Replay.Seek", replay, (long?)1L, whatIfRules);
                    Assert.Equal("2.0.0", whatIfReplay.RulesVersion);
                    Assert.Equal(whatIfRules, whatIfReplay.RulesConfig);
                    Assert.Equal(1, whatIfReplay.CurrentStep);

                    var framesAll = Ioc.Resolve<ReplayFramesResponse>("Replay.Frames", replay);
                    Assert.Equal(3, framesAll.Frames.Count);
                    Assert.Null(framesAll.Frames[0].Command);
                    Assert.Equal("m0", framesAll.Frames[1].Command!.Id);
                    Assert.Equal("m1", framesAll.Frames[2].Command!.Id);

                    var framesStep1 = Ioc.Resolve<ReplayFramesResponse>("Replay.Frames", replay, (long?)1L);
                    Assert.Equal(2, framesStep1.Frames.Count);

                    var framesWhatIf = Ioc.Resolve<ReplayFramesResponse>("Replay.Frames", replay, (long?)1L, whatIfRules);
                    Assert.Equal("2.0.0", framesWhatIf.Frames[^1].Snapshot.RulesVersion);

                    var demoReplay = Ioc.Resolve<MatchReplay>("Replay.Demo");
                    Assert.Equal("demo-match", demoReplay.InitialSnapshot.GameId);
                    Assert.Equal(16, demoReplay.Commands.Count);
                    var demoFrames = Ioc.Resolve<ReplayFramesResponse>("Replay.Frames", demoReplay);
                    Assert.Equal(17, demoFrames.Frames.Count);
                })).Execute();
        }

        [Fact]
        public async Task ReplayHttpEndpoints_RecordLiveMatch_SeekDeterministically_BranchWhatIf_AndHandleErrors()
        {
            var rulesV1 = """
                {
                  "version": "1.0.0",
                  "entities": [
                    {
                      "id": 1,
                      "properties": {
                        "OwnerId": { "type": "System.String", "value": "player-1" },
                        "Position": { "type": "SpaceBattle.Lib.Vector", "value": [0, 0] },
                        "Angle": { "type": "SpaceBattle.Lib.Angle", "value": [0, 8] },
                        "Speed": { "type": "System.Int32", "value": 3 },
                        "AngularVelocity": { "type": "SpaceBattle.Lib.Angle", "value": [2, 8] }
                      }
                    }
                  ],
                  "actions": {
                    "Move": {
                      "steps": ["Commands.Move"],
                      "order": []
                    },
                    "Rotate": {
                      "steps": ["Commands.Rotate"],
                      "order": []
                    },
                    "FailMove": {
                      "steps": ["Commands.Move", "Commands.FailStep"],
                      "order": ["Commands.Move before Commands.FailStep"]
                    }
                  }
                }
                """;

            var rulesWhatIf = """
                {
                  "version": "2.0.0",
                  "entities": [],
                  "actions": {
                    "Move": {
                      "steps": ["Commands.Move", "Commands.Rotate"],
                      "order": ["Commands.Move before Commands.Rotate"]
                    },
                    "Rotate": {
                      "steps": ["Commands.Rotate"],
                      "order": []
                    }
                  }
                }
                """;

            var port = GetFreeTcpPort();
            Uri? baseUri = null;
            using var started = new ManualResetEventSlim();
            object? serverScopeRef = null;
            TransferableGame? liveGame = null;
            IGameRouter? routerRef = null;

            using var cts = new CancellationTokenSource(Timeout);
            var serverTask = ServerBootstrap.RunAsync(
                new[] { "--urls", $"http://127.0.0.1:{port}" },
                cts.Token,
                serverScope =>
                {
                    serverScopeRef = serverScope;
                    var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                    var worker = runtime.GetThreadsSnapshot()[0];
                    var holder = Ioc.Resolve<ScopeParentHolder>("Server.Scope.Holder");
                    var baseDict = (IDictionary<string, Func<object[], object>>)holder.Current;
                    baseDict["Commands.FailStep"] = _ => new DelegatingCommand(() => throw new InvalidOperationException("fail-tx"));

                    liveGame = Ioc.Resolve<TransferableGame>(
                        "Game.Create.Transferable",
                        worker,
                        4,
                        "json",
                        "replay-live",
                        rulesV1);
                    Ioc.Resolve<ICommand>("Replay.Start", liveGame).Execute();
                    routerRef = Ioc.Resolve<IGameRouter>("Server.Router");
                },
                uri =>
                {
                    baseUri = uri;
                    started.Set();
                });

            Assert.True(started.Wait(Timeout));

            try
            {
                using var http = new HttpClient { BaseAddress = baseUri, Timeout = Timeout };

                Assert.Equal(MessageRoutingStatus.Accepted, routerRef!.Route(new CommandDescription
                {
                    Id = "live-0",
                    GameId = "replay-live",
                    PlayerId = "player-1",
                    Type = "Macro.Move",
                    GameItemId = 1,
                    Step = 0,
                }));
                Assert.Equal(MessageRoutingStatus.Accepted, routerRef.Route(new CommandDescription
                {
                    Id = "live-fail-tx",
                    GameId = "replay-live",
                    PlayerId = "player-1",
                    Type = "Macro.FailMove",
                    GameItemId = 1,
                    Step = 1,
                }));
                Assert.Equal(MessageRoutingStatus.Accepted, routerRef.Route(new CommandDescription
                {
                    Id = "live-1",
                    GameId = "replay-live",
                    PlayerId = "player-1",
                    Type = "Macro.Move",
                    GameItemId = 1,
                    Step = 1,
                }));
                Assert.Equal(MessageRoutingStatus.Accepted, routerRef.Route(new CommandDescription
                {
                    Id = "live-2",
                    GameId = "replay-live",
                    PlayerId = "player-1",
                    Type = "Macro.Rotate",
                    GameItemId = 1,
                    Step = 2,
                }));

                var deadline = DateTime.UtcNow.Add(Timeout);
                while (ReadStepOnThread(liveGame!) < 3 && DateTime.UtcNow < deadline)
                {
                    Thread.Sleep(5);
                }

                Assert.Equal(3, ReadStepOnThread(liveGame!));

                var notFoundResp = await http.GetAsync("/replay/missing-game", cts.Token);
                Assert.Equal(HttpStatusCode.NotFound, notFoundResp.StatusCode);

                var blankGet = ReplayEndpointBuilder.ExecuteGetReplay(" ", serverScopeRef!);
                Assert.Equal(400, blankGet.StatusCode);

                var replayResp = await http.GetAsync("/replay/replay-live", cts.Token);
                Assert.Equal(HttpStatusCode.OK, replayResp.StatusCode);
                var replayJson = await replayResp.Content.ReadAsStringAsync(cts.Token);
                var parsedReplay = MatchReplaySerializer.Deserialize(replayJson);

                Assert.Equal(new[] { "live-0", "live-1", "live-2" }, parsedReplay.Commands.Select(c => c.Id));

                var seekFullBody = JsonSerializer.Serialize(new ReplaySeekRequest { ReplayJson = replayJson });
                var seekFullResp = await http.PostAsync(
                    "/replay/seek",
                    new StringContent(seekFullBody, Encoding.UTF8, "application/json"),
                    cts.Token);
                Assert.Equal(HttpStatusCode.OK, seekFullResp.StatusCode);
                var seekFullSnapshot = GameSnapshotSerializer.Deserialize(await seekFullResp.Content.ReadAsStringAsync(cts.Token));
                Assert.Equal(3, seekFullSnapshot.CurrentStep);
                Assert.Equal("[6,0]", seekFullSnapshot.Items[1]["Position"]["value"].GetRawText());
                Assert.Equal("[2,8]", seekFullSnapshot.Items[1]["Angle"]["value"].GetRawText());

                var seekStep1Body = JsonSerializer.Serialize(new ReplaySeekRequest { ReplayJson = replayJson, ToStep = 1 });
                var seekStep1Resp = await http.PostAsync(
                    "/replay/seek",
                    new StringContent(seekStep1Body, Encoding.UTF8, "application/json"),
                    cts.Token);
                Assert.Equal(HttpStatusCode.OK, seekStep1Resp.StatusCode);
                var seekStep1Snapshot = GameSnapshotSerializer.Deserialize(await seekStep1Resp.Content.ReadAsStringAsync(cts.Token));
                Assert.Equal(1, seekStep1Snapshot.CurrentStep);
                Assert.Equal("[3,0]", seekStep1Snapshot.Items[1]["Position"]["value"].GetRawText());
                Assert.Equal("[0,8]", seekStep1Snapshot.Items[1]["Angle"]["value"].GetRawText());

                var seekWhatIfBody = JsonSerializer.Serialize(new ReplaySeekRequest
                {
                    ReplayJson = replayJson,
                    ToStep = 2,
                    RulesConfigOverride = rulesWhatIf,
                });
                var seekWhatIfResp = await http.PostAsync(
                    "/replay/seek",
                    new StringContent(seekWhatIfBody, Encoding.UTF8, "application/json"),
                    cts.Token);
                Assert.Equal(HttpStatusCode.OK, seekWhatIfResp.StatusCode);
                var seekWhatIfSnapshot = GameSnapshotSerializer.Deserialize(await seekWhatIfResp.Content.ReadAsStringAsync(cts.Token));
                Assert.Equal("2.0.0", seekWhatIfSnapshot.RulesVersion);
                Assert.Equal(2, seekWhatIfSnapshot.CurrentStep);
                Assert.Equal("[3,3]", seekWhatIfSnapshot.Items[1]["Position"]["value"].GetRawText());
                Assert.Equal("[4,8]", seekWhatIfSnapshot.Items[1]["Angle"]["value"].GetRawText());

                var seekBadJson = await http.PostAsync("/replay/seek", new StringContent("{", Encoding.UTF8, "application/json"), cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, seekBadJson.StatusCode);

                var seekNull = await http.PostAsync("/replay/seek", new StringContent("null", Encoding.UTF8, "application/json"), cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, seekNull.StatusCode);

                var seekEmpty = await http.PostAsync("/replay/seek", new StringContent("{\"replay_json\":\"\"}", Encoding.UTF8, "application/json"), cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, seekEmpty.StatusCode);

                var seekInvalidReplay = await http.PostAsync(
                    "/replay/seek",
                    new StringContent(JsonSerializer.Serialize(new ReplaySeekRequest { ReplayJson = "{" }), Encoding.UTF8, "application/json"),
                    cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, seekInvalidReplay.StatusCode);

                var branchBody = JsonSerializer.Serialize(new ReplayBranchRequest
                {
                    ReplayJson = replayJson,
                    ToStep = 1,
                    NewGameId = "branched-whatif",
                    RulesConfigOverride = rulesWhatIf,
                });
                var branchResp = await http.PostAsync(
                    "/replay/branch",
                    new StringContent(branchBody, Encoding.UTF8, "application/json"),
                    cts.Token);
                Assert.Equal(HttpStatusCode.OK, branchResp.StatusCode);

                Assert.Equal(MessageRoutingStatus.Accepted, routerRef.Route(new CommandDescription
                {
                    Id = "branch-move",
                    GameId = "branched-whatif",
                    PlayerId = "player-1",
                    Type = "Macro.Move",
                    GameItemId = 1,
                    Step = 1,
                }));

                TransferableGame? branchedGame = null;
                new InSeparateScopeCommand(
                    serverScopeRef!,
                    new DelegatingCommand(() =>
                    {
                        var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                        branchedGame = runtime.Games["branched-whatif"].Game;
                    })).Execute();

                var branchDeadline = DateTime.UtcNow.Add(Timeout);
                while (ReadStepOnThread(branchedGame!) < 2 && DateTime.UtcNow < branchDeadline)
                {
                    Thread.Sleep(5);
                }

                Assert.Equal(2, ReadStepOnThread(branchedGame!));
                var branchedReplayResp = await http.GetAsync("/replay/branched-whatif", cts.Token);
                Assert.Equal(HttpStatusCode.OK, branchedReplayResp.StatusCode);
                var branchedReplay = MatchReplaySerializer.Deserialize(await branchedReplayResp.Content.ReadAsStringAsync(cts.Token));
                Assert.Equal("branch-move", Assert.Single(branchedReplay.Commands).Id);

                var branchConflictResp = await http.PostAsync(
                    "/replay/branch",
                    new StringContent(branchBody, Encoding.UTF8, "application/json"),
                    cts.Token);
                Assert.Equal(HttpStatusCode.Conflict, branchConflictResp.StatusCode);

                var branchBadJson = await http.PostAsync("/replay/branch", new StringContent("{", Encoding.UTF8, "application/json"), cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, branchBadJson.StatusCode);

                var branchNull = await http.PostAsync("/replay/branch", new StringContent("null", Encoding.UTF8, "application/json"), cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, branchNull.StatusCode);

                var branchEmptyReplay = await http.PostAsync(
                    "/replay/branch",
                    new StringContent("{\"replay_json\":\"\",\"new_game_id\":\"g-x\"}", Encoding.UTF8, "application/json"),
                    cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, branchEmptyReplay.StatusCode);

                var branchEmptyId = await http.PostAsync(
                    "/replay/branch",
                    new StringContent(JsonSerializer.Serialize(new ReplayBranchRequest { ReplayJson = replayJson, NewGameId = "" }), Encoding.UTF8, "application/json"),
                    cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, branchEmptyId.StatusCode);

                var branchInvalidReplay = await http.PostAsync(
                    "/replay/branch",
                    new StringContent(JsonSerializer.Serialize(new ReplayBranchRequest { ReplayJson = "{", NewGameId = "g-bad" }), Encoding.UTF8, "application/json"),
                    cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, branchInvalidReplay.StatusCode);

                new InSeparateScopeCommand(
                    serverScopeRef!,
                    new DelegatingCommand(() =>
                    {
                        var viaIoc = Ioc.Resolve<TransferableGame>("Replay.Branch", parsedReplay, "ioc-branch-1");
                        Assert.Equal("ioc-branch-1", viaIoc.GameId);
                        var viaIocStep = Ioc.Resolve<TransferableGame>("Replay.Branch", parsedReplay, "ioc-branch-2", (long?)1L);
                        Assert.Equal(1, viaIocStep.CurrentStep);
                        var viaIocWhatIf = Ioc.Resolve<TransferableGame>("Replay.Branch", parsedReplay, "ioc-branch-3", (long?)1L, rulesWhatIf);
                        Assert.Equal("2.0.0", viaIocWhatIf.RulesVersion);
                        Assert.Throws<InvalidOperationException>(
                            () => Ioc.Resolve<TransferableGame>("Replay.Branch", parsedReplay, "ioc-branch-1"));
                    })).Execute();

                var boundedScope = CreateBoundedFullServerScope();
                var branch503 = ReplayEndpointBuilder.ExecuteBranch(
                    JsonSerializer.Serialize(new ReplayBranchRequest
                    {
                        ReplayJson = replayJson,
                        NewGameId = "g-503",
                    }),
                    boundedScope);
                Assert.Equal(503, branch503.StatusCode);

                var viewerResp = await http.GetAsync("/replay/viewer", cts.Token);
                Assert.Equal(HttpStatusCode.OK, viewerResp.StatusCode);
                Assert.Equal("text/html", viewerResp.Content.Headers.ContentType?.MediaType);
                var viewerHtml = await viewerResp.Content.ReadAsStringAsync(cts.Token);
                Assert.Contains("<canvas id=\"arena\">", viewerHtml);

                var demoResp = await http.PostAsync("/replay/demo", null, cts.Token);
                Assert.Equal(HttpStatusCode.OK, demoResp.StatusCode);
                var demoJson = await demoResp.Content.ReadAsStringAsync(cts.Token);
                var demoParsed = MatchReplaySerializer.Deserialize(demoJson);
                Assert.Equal(16, demoParsed.Commands.Count);

                var demoGetResp = await http.GetAsync("/replay/demo-match", cts.Token);
                Assert.Equal(HttpStatusCode.OK, demoGetResp.StatusCode);

                var framesReq = JsonSerializer.Serialize(new ReplaySeekRequest { ReplayJson = demoJson, ToStep = 4 });
                var framesResp = await http.PostAsync(
                    "/replay/frames",
                    new StringContent(framesReq, Encoding.UTF8, "application/json"),
                    cts.Token);
                Assert.Equal(HttpStatusCode.OK, framesResp.StatusCode);
                using (var framesDoc = JsonDocument.Parse(await framesResp.Content.ReadAsStringAsync(cts.Token)))
                {
                    Assert.Equal(5, framesDoc.RootElement.GetProperty("frames").GetArrayLength());
                }

                var framesBadJson = await http.PostAsync("/replay/frames", new StringContent("{", Encoding.UTF8, "application/json"), cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, framesBadJson.StatusCode);

                var framesNull = await http.PostAsync("/replay/frames", new StringContent("null", Encoding.UTF8, "application/json"), cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, framesNull.StatusCode);

                var framesEmpty = await http.PostAsync("/replay/frames", new StringContent("{\"replay_json\":\"\"}", Encoding.UTF8, "application/json"), cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, framesEmpty.StatusCode);

                var framesInvalid = await http.PostAsync(
                    "/replay/frames",
                    new StringContent(JsonSerializer.Serialize(new ReplaySeekRequest { ReplayJson = "{" }), Encoding.UTF8, "application/json"),
                    cts.Token);
                Assert.Equal(HttpStatusCode.BadRequest, framesInvalid.StatusCode);

                var shutdownResp = await http.PostAsync("/admin/shutdown", null, cts.Token);
                Assert.Equal(HttpStatusCode.OK, shutdownResp.StatusCode);
            }
            finally
            {
                await serverTask.WaitAsync(Timeout);
            }
        }

        private static object CreateBoundedFullServerScope()
        {
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
            var rootScope = Ioc.Resolve<object>("IoC.Scope.Current");
            var boundedScope = Ioc.Resolve<object>("IoC.Scope.Create", rootScope);
            var connections = new GameConnectionRegistry();
            var exceptions = new ServerExceptionRecording();
            var baseInitializer = new DelegatingCommand(() =>
            {
                new RegisterIoCDependencySnapshotCodecs().Execute();
                new RegisterIoCDependencyAdapter(typeof(IMovingObject)).Execute();
                new RegisterIoCDependencyAdapter(typeof(IRotatingObject)).Execute();
                new RegisterIoCDependencyMoveCommand().Execute();
                new RegisterIoCDependencyRotateCommand().Execute();
                new RegisterIoCDependencyMacroCommand().Execute();
                new RegisterIoCDependencyAuthorizeCommand().Execute();
                new RegisterIoCDependencyGameRules().Execute();
                RegisterIoCDependencyTransferableGame.RegisterQuarantineDefaults();
                Ioc.Resolve<ICommand>("IoC.Register", "Commands.Empty", (Func<object[], object>)(_ => new DelegatingCommand(() => { }))).Execute();
                new RegisterIoCDependencyEndpointGameBase(connections, exceptions.Record).Execute();
            });

            new InSeparateScopeCommand(
                boundedScope,
                new DelegatingCommand(() =>
                {
                    new RegisterIoCDependencyEndpoint().Execute();
                    new RegisterIoCDependencyServerThread().Execute();
                    Ioc.Resolve<ICommand>("IoC.Register", "Exception.Handle", (Func<object[], object>)(_ => new DelegatingCommand(() => { }))).Execute();
                    new RegisterIoCDependencyScopeHierarchy(rootScope, baseInitializer).Execute();
                    new RegisterIoCDependencyTransferableGame().Execute();
                    new RegisterIoCDependencyReplay().Execute();

                    var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                    var worker = Ioc.Resolve<ServerThread>("Server.Thread.Create", 1);
                    runtime.EnsureThreadTracked(worker);
                    Assert.True(worker.TryReceive(new DelegatingCommand(() => { })));
                })).Execute();

            return boundedScope;
        }

        [Fact]
        public async Task CreateGame_AutoAttachesReplayRecording_GetReplayReturns200()
        {
            var context = ServerRegisterController.Initialize(new[] { "--urls", "http://127.0.0.1:0" }, null);
            try
            {
                var rulesJson = "{\"version\":\"1.0.0\",\"entities\":[{\"id\":1,\"properties\":{\"Position\":{\"type\":\"SpaceBattle.Lib.Vector\",\"value\":[0,0]},\"Angle\":{\"type\":\"SpaceBattle.Lib.Angle\",\"value\":[0,8]},\"Speed\":{\"type\":\"System.Int32\",\"value\":1}}}],\"actions\":{\"Move\":{\"steps\":[\"Commands.Move\"],\"order\":[]}}}";
                var created = context.CreateGame("auto-replay-game", rulesJson, 0, 100);
                Assert.Equal(201, created.StatusCode);

                var replayResult = ReplayEndpointBuilder.ExecuteGetReplay("auto-replay-game", context.ServerScope);
                Assert.Equal(200, replayResult.StatusCode);
                using var doc = JsonDocument.Parse(replayResult.Body);
                Assert.Equal("auto-replay-game", doc.RootElement.GetProperty("initial_snapshot").GetProperty("game_id").GetString());
            }
            finally
            {
                context.ServerRuntime.StopAllThreads(hard: true);
                await context.ServerRuntime.DisposeRemoteChannelsAsync();
            }
        }

        private static long ReadStepOnThread(TransferableGame game)
        {
            long step = 0;
            using var done = new ManualResetEventSlim();
            game.Thread.Receive(new DelegatingCommand(() =>
            {
                step = game.CurrentStep;
                done.Set();
            }));
            Assert.True(done.Wait(Timeout));
            return step;
        }
    }
}
