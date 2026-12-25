using System.Collections.Concurrent;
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
    public class TransferStateRefactoringTests : IDisposable
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private readonly object _scope;
        private readonly List<object[]> _handled = new List<object[]>();

        public TransferStateRefactoringTests()
        {
            EnsureInitialized();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
            _scope = Ioc.Resolve<object>("IoC.Scope.Create");
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", _scope).Execute();

            Register("Exception.Handle", args =>
            {
                _handled.Add(args);
                return new DelegatingCommand(() => { });
            });
            new RegisterIoCDependencyServerThread().Execute();
            new RegisterIoCDependencySnapshotCodecs().Execute();
            RegisterIoCDependencyTransferableGame.RegisterQuarantineDefaults(TimeSpan.FromMilliseconds(10));
            new RegisterIoCDependencyTransferableGame().Execute();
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

        private static void Register(string key, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", key, strategy).Execute();
        }

        [Fact]
        public void GameProxyStates_BufferingDrainingRetired_HandleTransitionsAndQuarantineBeforeAttach()
        {
            var quantum = new GameQuantumState(2);
            var queue = new ConcurrentQueue<ICommand>();
            var retiredCount = 0;
            var emptyInvocations = 0;
            var delivered = new List<string>();

            var buffering = GameProxyStateFactory.CreateBuffering(
                queue,
                quantum,
                () => emptyInvocations++,
                () => retiredCount++);
            Assert.False(buffering.IsRetired);
            quantum.Start();
            buffering.Execute();
            Assert.True(quantum.IsIdle);

            var targetA = new FakeTryCommandReceiver(cmd =>
            {
                cmd.Execute();
                return true;
            });
            var targetB = new FakeTryCommandReceiver(cmd =>
            {
                delivered.Add("B");
                cmd.Execute();
                return true;
            });

            var drainingA = buffering.Attach(targetA);
            Assert.IsType<DrainingProxyState>(drainingA);
            Assert.False(drainingA.IsRetired);

            var drainingB = drainingA.Attach(targetB);
            Assert.IsType<DrainingProxyState>(drainingB);
            Assert.NotSame(drainingA, drainingB);

            queue.Enqueue(new DelegatingCommand(() => delivered.Add("cmd")));
            quantum.Start();
            drainingB.Execute();
            Assert.Equal(new[] { "B", "cmd" }, delivered);
            Assert.Equal(1, emptyInvocations);
            Assert.True(quantum.IsIdle);

            drainingB.OnRetire();
            Assert.Equal(1, retiredCount);

            var retired = buffering.ToRetired();
            Assert.True(retired.IsRetired);
            Assert.Same(retired, retired.Attach(targetA));
            Assert.Same(retired, retired.ToRetired());
            retired.OnRetire();
            Assert.Equal(1, retiredCount);
            quantum.Start();
            retired.Execute();
            Assert.True(quantum.IsIdle);

            var proxyRetiredCount = 0;
            var proxyQuantum = new GameQuantumState(2);
            var proxy = new GameProxy(proxyQuantum, null, () => proxyRetiredCount++);
            Assert.False(proxy.TryDequeueBuffered(out _));

            proxy.MarkQuarantineElapsed();
            proxy.AttachTarget(targetA);
            proxyQuantum.Start();
            proxy.Execute();
            Assert.True(proxy.IsRetired);
            Assert.Equal(1, proxyRetiredCount);

            proxy.Retire();
            Assert.Equal(1, proxyRetiredCount);

            proxy.AttachTarget(targetB);
            Assert.True(proxy.IsRetired);
            proxyQuantum.Start();
            proxy.Execute();
            Assert.True(proxyQuantum.IsIdle);
            Assert.Equal(1, proxyRetiredCount);

            var lateDelivered = new List<string>();
            proxy.Receive(new DelegatingCommand(() => lateDelivered.Add("late")));
            proxyQuantum.Start();
            proxy.Execute();
            Assert.Equal(new[] { "late" }, lateDelivered);
        }

        [Fact]
        public void GameProxy_InitialTarget_DrainingRespectsLimitBackpressureAndExceptions_AndStopsWhenCanContinueFalse()
        {
            var quantum = new GameQuantumState(1);
            var delivered = new List<string>();
            var retiredCount = 0;
            var poison = new DelegatingCommand(() => { });
            Func<ICommand, bool> regularHandler = static _ => false;
            var targetHandlers = new Dictionary<ICommand, Func<ICommand, bool>>(ReferenceEqualityComparer.Instance)
            {
                [poison] = static _ => throw new InvalidOperationException("draining-poison"),
            };
            var target = new FakeTryCommandReceiver(cmd =>
                targetHandlers.GetValueOrDefault(cmd, regularHandler)(cmd));

            var proxy = new GameProxy(quantum, target, () => retiredCount++);
            var first = new DelegatingCommand(() => delivered.Add("first"));
            var second = new DelegatingCommand(() => delivered.Add("second"));

            proxy.Receive(first);
            proxy.Receive(poison);
            proxy.Receive(second);

            proxy.Execute();
            Assert.Empty(delivered);

            quantum.Start();
            proxy.Execute();
            Assert.Empty(delivered);
            Assert.False(quantum.IsIdle);

            regularHandler = static cmd =>
            {
                cmd.Execute();
                return true;
            };
            quantum.Start();
            proxy.Execute();
            Assert.Equal(new[] { "first" }, delivered);
            Assert.False(quantum.IsIdle);

            var newTargetDelivered = new List<string>();
            var rerouteHandlers = new Dictionary<ICommand, Func<ICommand, bool>>(ReferenceEqualityComparer.Instance)
            {
                [poison] = static _ => throw new InvalidOperationException("draining-poison"),
            };
            proxy.AttachTarget(new FakeTryCommandReceiver(cmd =>
                rerouteHandlers.GetValueOrDefault(
                    cmd,
                    _ =>
                    {
                        newTargetDelivered.Add("rerouted");
                        return true;
                    })(cmd)));

            quantum.Start();
            proxy.Execute();
            Assert.Single(_handled);
            Assert.Same(poison, _handled[0][0]);
            Assert.Empty(newTargetDelivered);

            quantum.Start();
            proxy.Execute();
            Assert.Equal(new[] { "rerouted" }, newTargetDelivered);

            Assert.False(proxy.TryDequeueBuffered(out _));
            proxy.Receive(new DelegatingCommand(() => { }));
            Assert.True(proxy.TryDequeueBuffered(out var dequeued));
            Assert.NotNull(dequeued);

            proxy.Retire();
            Assert.True(proxy.IsRetired);
            Assert.Equal(1, retiredCount);
        }

        [Fact]
        public void TransferHttpRequestBuilder_ForwardStatusMap_AndMigrationErrorResponses_MatchContract()
        {
            var router = Substitute.For<IGameRouter>();
            var payload = "{\"game_id\":\"g1\",\"type\":\"Macro.Move\",\"game_item_id\":1}";

            router.Route(Arg.Any<CommandDescription>()).Returns(MessageRoutingStatus.Accepted);
            Assert.Equal((200, "{\"status\":\"accepted\"}"), TransferHttpRequestBuilder.ExecuteMigrateForward(payload, router));

            router.Route(Arg.Any<CommandDescription>()).Returns(MessageRoutingStatus.GameNotFound);
            Assert.Equal((404, "{\"error\":\"game_not_found\"}"), TransferHttpRequestBuilder.ExecuteMigrateForward(payload, router));

            router.Route(Arg.Any<CommandDescription>()).Returns(MessageRoutingStatus.QueueFull);
            Assert.Equal((503, "{\"error\":\"queue_full\"}"), TransferHttpRequestBuilder.ExecuteMigrateForward(payload, router));

            var startPayload = "{\"game_id\":\"g1\",\"target_url\":\"http://127.0.0.1:8080\"}";
            Assert.Equal(
                (409, "{\"error\":\"conflict\"}"),
                TransferHttpRequestBuilder.ExecuteMigrateStart(
                    startPayload,
                    (_, _) => throw new RemoteMigrationFailedException(409, "conflict")));
            Assert.Equal(
                (502, "{\"error\":\"bad_gateway\"}"),
                TransferHttpRequestBuilder.ExecuteMigrateStart(
                    startPayload,
                    (_, _) => throw new RemoteMigrationFailedException(502, "gateway")));
            Assert.Equal(
                (502, "{\"error\":\"bad_gateway\"}"),
                TransferHttpRequestBuilder.ExecuteMigrateStart(
                    startPayload,
                    (_, _) => throw new RemoteMigrationFailedException(503, "other")));
        }

        [Fact]
        public void GameInitializationPolicies_FreshAndRestoring_AndRulesLoadingPolicies_BehaveCorrectly()
        {
            var fresh = GameInitializationPolicyFactory.GetInitializationMode(restoring: false);
            var restoring = GameInitializationPolicyFactory.GetInitializationMode(restoring: true);
            Assert.IsType<FreshGameInitializationMode>(fresh);
            Assert.IsType<RestoringGameInitializationMode>(restoring);

            var snapshot = new GameSnapshot
            {
                GameId = "g-init",
                Rules = "CustomNamed",
                RulesVersion = "3.0.0",
                CurrentStep = 7,
                NextEntityId = 42,
                CommandLimit = 4,
            };

            Assert.Equal(1, fresh.GetInitialNextEntityId(snapshot));
            Assert.Equal(42, restoring.GetInitialNextEntityId(snapshot));

            var rawRepo = new EnumerableGameObjectRepository();
            var codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs");
            var stepState = new GameStepState();
            var activeActions = new ActiveActionRegistry();
            var journal = new PendingCommandJournal();
            var game = new Game();

            fresh.RestoreStep(stepState, snapshot);
            fresh.RestoreItems(rawRepo, snapshot, codecs);
            fresh.RestoreWork(snapshot, 1, codecs, rawRepo, activeActions, journal, game, d => d, (d, _) => new DelegatingCommand(() => { }));
            Assert.Equal(0, stepState.CurrentStep);

            restoring.RestoreStep(stepState, snapshot);
            Assert.Equal(7, stepState.CurrentStep);

            var namedApplied = false;
            Register("Game.Rules.CustomNamed", _ => new DelegatingCommand(() => namedApplied = true));
            var namedPolicy = GameInitializationPolicyFactory.GetRulesLoadingPolicy("");
            Assert.IsType<NamedRulesLoadingPolicy>(namedPolicy);
            Assert.Equal("3.0.0", namedPolicy.Load(snapshot));
            Assert.True(namedApplied);

            var jsonRules = "{\"version\":\"4.5.0\",\"entities\":[],\"actions\":{}}";
            var jsonSnapshot = new GameSnapshot
            {
                GameId = "g-json",
                RulesConfig = jsonRules,
                CommandLimit = 2,
            };
            new RegisterIoCDependencyGameRules().Execute();
            var jsonPolicy = GameInitializationPolicyFactory.GetRulesLoadingPolicy(jsonRules);
            Assert.IsType<JsonRulesLoadingPolicy>(jsonPolicy);
            Assert.Equal("4.5.0", jsonPolicy.Load(jsonSnapshot));

            var args = GameInitializationPolicyFactory.CreateArguments(new Dictionary<string, object> { ["X"] = 9 });
            Assert.Equal(9, args.Get<int>("X"));

            var executed = false;
            GameInitializationPolicyFactory.CreateCommand(() => executed = true).Execute();
            Assert.True(executed);
        }

        [Fact]
        public void RemoteMigrationOutcomes_ContextAndFactoryHelpers_HandleSuccessAndFailure()
        {
            var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
            var router = Substitute.For<IGameRouter>();
            var transport = Substitute.For<IGameTransferTransport>();
            var thread = Ioc.Resolve<ServerThread>("Server.Thread.Create");

            Assert.Throws<KeyNotFoundException>(() =>
                GameProxyFactory.ExecuteRemoteMigration("missing-game", "http://127.0.0.1:9999", runtime, router, transport, _scope));

            Register("Game.Rules.Minimal", _ => new DelegatingCommand(() => { }));
            var game = Ioc.Resolve<TransferableGame>("Game.Create.Transferable", thread, 4, "Minimal", "g-ctx", "");

            var context = new RemoteMigrationContext(
                "g-ctx",
                "http://127.0.0.1:9999",
                runtime,
                router,
                transport,
                _scope,
                game,
                thread,
                0);

            Assert.Equal("g-ctx", context.GameId);
            Assert.Equal("http://127.0.0.1:9999", context.TargetBaseUrl);
            Assert.Same(runtime, context.Runtime);
            Assert.Same(router, context.Router);
            Assert.Same(transport, context.Transport);
            Assert.Same(_scope, context.ServerScope);
            Assert.Same(game, context.Game);
            Assert.Same(thread, context.SourceThread);
            Assert.Equal(0, context.ThreadIndex);

            var desc1 = new CommandDescription { Id = "d1", GameId = "g-ctx", Type = "Macro.Move", GameItemId = 1 };
            var desc2 = new CommandDescription { Id = "d2", GameId = "g-ctx", Type = "Macro.Move", GameItemId = 1 };
            context.DispatchBuffered(desc1);
            context.RecordBuffered(desc1);
            Assert.Single(context.BufferedDescriptions);

            context.StopBuffering();
            context.RecordBuffered(desc2);
            Assert.Single(context.BufferedDescriptions);

            var dispatched = new List<CommandDescription>();
            context.SetDispatcher(dispatched.Add);
            context.DispatchBuffered(desc2);
            Assert.Single(dispatched);

            transport.ForwardMessage("http://127.0.0.1:9999", desc1)
                .Returns(new TransferResponse { IsSuccess = true, StatusCode = 200 });
            var forwardCmd = GameProxyFactory.CreateForwardCommand(transport, "http://127.0.0.1:9999", desc1);
            forwardCmd.Execute();
            transport.Received(1).ForwardMessage("http://127.0.0.1:9999", desc1);

            var route = GameProxyFactory.CreateRemoteRoute(_ => true, _ => new DelegatingCommand(() => { }));
            Assert.True(route.TryRoute(desc1));

            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", _scope).Execute();
        }

        [Fact]
        public void RegisterTransferableGame_EnsureIdAndRunningThreadBinding_AndFullRestoreInbox_WorkCorrectly()
        {
            new RegisterIoCDependencyGameRules().Execute();
            var runningThread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            var log = new List<string>();
            Register("Game.Rules.DirectLog", _ => new DelegatingCommand(() =>
            {
                var repo = Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable");
                repo.Set(1, Ioc.Resolve<IDictionary<string, object>>(
                    "Game.Item.Create",
                    new Dictionary<string, object> { ["Name"] = "ship" }));
                Register("Commands.LogHit", _ => new DelegatingCommand(() =>
                {
                    lock (log)
                    {
                        log.Add("hit");
                    }
                }));
            }));

            runningThread.Start();
            var game = Ioc.Resolve<TransferableGame>("Game.Create.Transferable", runningThread, 4, "DirectLog");
            game.Sending.Send(new CommandDescription { Id = "", GameId = "", Type = "Commands.LogHit", GameItemId = 1 });
            game.Sending.Send(new CommandDescription { Id = "explicit-id", GameId = "", Type = "Commands.LogHit", GameItemId = 1 });

            bool HasBothEntries()
            {
                lock (log)
                {
                    return log.Count == 2;
                }
            }

            var deadline = DateTime.UtcNow.Add(Timeout);
            while (!HasBothEntries() && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(5);
            }

            lock (log)
            {
                Assert.Equal(2, log.Count);
            }

            var fullThread = Ioc.Resolve<ServerThread>("Server.Thread.Create", 1);
            Assert.True(fullThread.TryReceive(new DelegatingCommand(() => { })));
            var snapJson = GameSnapshotSerializer.Serialize(new GameSnapshot
            {
                GameId = "g-full",
                Rules = "DirectLog",
                CommandLimit = 2,
            });
            Assert.Throws<InvalidOperationException>(() =>
                Ioc.Resolve<TransferableGame>("Game.Restore", snapJson, fullThread));

            Ioc.Resolve<ICommand>("Server.Thread.Stop.Soft", runningThread).Execute();
            Assert.True(runningThread.Join(Timeout));
        }

        private sealed class FakeTryCommandReceiver : ITryCommandReceiver
        {
            private readonly Func<ICommand, bool> _tryReceive;

            public FakeTryCommandReceiver(Func<ICommand, bool> tryReceive)
            {
                _tryReceive = tryReceive;
            }

            public void Receive(ICommand command) => _tryReceive(command);

            public bool TryReceive(ICommand command) => _tryReceive(command);
        }
    }
}
