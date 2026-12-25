using System.Collections.Concurrent;
using App;
using App.Scopes;
using NSubstitute;
using SpaceBattle.Lib;
using Xunit;
using SpaceBattle.Server.Api;
using SpaceBattle.Server;

namespace SpaceBattle.Test
{
    public class GameProxyTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private readonly List<object[]> _handled = new List<object[]>();
        private readonly object _scope;

        public GameProxyTests()
        {
            EnsureInitialized();
            _scope = Ioc.Resolve<object>("IoC.Scope.Create");
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", _scope).Execute();

            Register("Exception.Handle", args =>
            {
                _handled.Add(args);
                return new TestActionCommand(() => { });
            });
            new RegisterIoCDependencyServerThread().Execute();
            new RegisterIoCDependencySnapshotCodecs().Execute();
            RegisterIoCDependencyTransferableGame.RegisterQuarantineDefaults(TimeSpan.FromMilliseconds(20));
            new RegisterIoCDependencyTransferableGame().Execute();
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
        public void GameProxy_NullTargetBuffers_BackpressureKeepsHeadAndRespectsCommandLimit_PoisonRoutesToExceptionHandler_AndRetiresIdempotently()
        {
            var quantumState = new GameQuantumState(2);
            var retiredCount = 0;

            Assert.Throws<ArgumentNullException>(() => new GameProxy(null!, null, () => { }));
            Assert.Throws<ArgumentNullException>(() => new GameProxy(quantumState, null, null!));

            var proxy = new GameProxy(quantumState, null, () => retiredCount++);
            Assert.Throws<ArgumentNullException>(() => proxy.Receive(null!));
            Assert.Throws<ArgumentNullException>(() => proxy.AttachTarget(null!));

            var delivered = new List<string>();
            var cmd1 = new TestActionCommand(() => delivered.Add("1"));
            var poison = new TestActionCommand(() => delivered.Add("poison"));
            var cmd2 = new TestActionCommand(() => delivered.Add("2"));
            var cmd3 = new TestActionCommand(() => delivered.Add("3"));

            proxy.Receive(cmd1);
            proxy.Receive(poison);
            proxy.Receive(cmd2);
            proxy.Receive(cmd3);

            quantumState.Start();
            proxy.Execute();
            Assert.True(quantumState.IsIdle);
            Assert.Empty(delivered);

            Func<ICommand, bool> regularHandler = static _ => false;
            var targetHandlers = new Dictionary<ICommand, Func<ICommand, bool>>(ReferenceEqualityComparer.Instance)
            {
                [poison] = static _ => throw new InvalidOperationException("poison-message"),
            };
            var target = new FakeTryCommandReceiver(cmd =>
                targetHandlers.GetValueOrDefault(cmd, regularHandler)(cmd));

            proxy.AttachTarget(target);

            quantumState.Start();
            proxy.Execute();
            Assert.False(quantumState.IsIdle);
            Assert.Empty(delivered);

            regularHandler = static cmd =>
            {
                cmd.Execute();
                return true;
            };
            quantumState.Start();
            proxy.Execute();
            Assert.Equal(new[] { "1" }, delivered);
            Assert.Single(_handled);
            Assert.Same(poison, _handled[0][0]);
            Assert.False(proxy.IsRetired);

            quantumState.Start();
            proxy.Execute();
            Assert.Equal(new[] { "1", "2", "3" }, delivered);
            Assert.False(proxy.IsRetired);

            quantumState.Start();
            proxy.Execute();
            Assert.True(quantumState.IsIdle);
            Assert.False(proxy.IsRetired);

            proxy.MarkQuarantineElapsed();
            quantumState.Start();
            proxy.Execute();
            Assert.True(proxy.IsRetired);
            Assert.Equal(1, retiredCount);

            proxy.Retire();
            Assert.Equal(1, retiredCount);
        }

        [Fact]
        public void Quarantine_FakeDelayReschedulesWhenSourceInboxFull_AndTimerDelayFiresOnce()
        {
            Assert.Throws<ArgumentNullException>(() => new QuarantineCommand(null!, TimeSpan.Zero, () => { }));
            Assert.Throws<ArgumentOutOfRangeException>(() => new QuarantineCommand(Substitute.For<IQuarantineDelay>(), TimeSpan.FromMilliseconds(-1), () => { }));
            Assert.Throws<ArgumentNullException>(() => new QuarantineCommand(Substitute.For<IQuarantineDelay>(), TimeSpan.Zero, null!));

            var timerDelay = QuarantineDelayFactory.CreateTimer();
            Assert.Throws<ArgumentOutOfRangeException>(() => timerDelay.Schedule(TimeSpan.FromMilliseconds(-1), () => { }));
            Assert.Throws<ArgumentNullException>(() => timerDelay.Schedule(TimeSpan.Zero, null!));

            using var timerFired = new ManualResetEventSlim();
            var oneArgQuarantine = Ioc.Resolve<ICommand>("Game.Transfer.Quarantine", (Action)timerFired.Set);
            oneArgQuarantine.Execute();
            Assert.True(timerFired.Wait(Timeout));

            using var twoArgFired = new ManualResetEventSlim();
            var twoArgQuarantine = Ioc.Resolve<ICommand>(
                "Game.Transfer.Quarantine",
                TimeSpan.FromMilliseconds(1),
                (Action)twoArgFired.Set);
            twoArgQuarantine.Execute();
            Assert.True(twoArgFired.Wait(Timeout));

            var fakeDelay = new FakeQuarantineDelay();
            var boundedThread = Ioc.Resolve<ServerThread>("Server.Thread.Create", 1);
            var registry = new GameReceiverRegistry();
            GameProxyHandle? handle = null;
            handle = GameProxyFactory.Create(
                boundedThread,
                _scope,
                2,
                new FakeTryCommandReceiver(_ => true),
                desc => new TestActionCommand(() => { }),
                () => registry.RemoveIfSame("g1", handle!.Sending));
            registry.Set("g1", handle.Sending);

            Assert.True(boundedThread.TryReceive(new TestActionCommand(() => { })));

            GameProxyFactory.StartQuarantine(
                boundedThread,
                handle.Proxy,
                handle.Turn,
                cb => new QuarantineCommand(fakeDelay, TimeSpan.FromMilliseconds(10), cb).Execute());

            Assert.Equal(1, fakeDelay.ScheduledCount);
            fakeDelay.FireNext();
            Assert.Equal(2, fakeDelay.ScheduledCount);

            boundedThread.Start();
            var spinDeadline = DateTime.UtcNow.Add(Timeout);
            while (boundedThread.State.ActiveProxies > 0 && DateTime.UtcNow < spinDeadline)
            {
                for (var pending = Math.Min(1, fakeDelay.PendingCount); pending > 0; pending--)
                {
                    fakeDelay.FireNext();
                }

                Thread.Sleep(5);
            }

            Assert.Equal(0, boundedThread.State.ActiveProxies);
            Assert.False(registry.TryGet("g1", out _));
            Assert.Empty(_handled);
            Ioc.Resolve<ICommand>("Server.Thread.Stop.Soft", boundedThread).Execute();
            Assert.True(boundedThread.Join(Timeout));

            var hardStoppedBounded = Ioc.Resolve<ServerThread>("Server.Thread.Create", 1);
            Assert.True(hardStoppedBounded.TryReceive(new TestActionCommand(() => { })));
            var hardStopDelay = new FakeQuarantineDelay();
            var hardStopHandle = GameProxyFactory.Create(
                hardStoppedBounded,
                _scope,
                2,
                new FakeTryCommandReceiver(_ => true),
                _ => new TestActionCommand(() => { }),
                () => { });
            hardStoppedBounded.State.RequestHardStop();
            GameProxyFactory.StartQuarantine(
                hardStoppedBounded,
                hardStopHandle.Proxy,
                hardStopHandle.Turn,
                cb => new QuarantineCommand(hardStopDelay, TimeSpan.FromMilliseconds(5), cb).Execute());
            hardStopDelay.FireNext();
            Assert.Equal(0, hardStopDelay.PendingCount);
            Assert.True(hardStopHandle.Proxy.IsRetired);
            Assert.Equal(0, hardStoppedBounded.State.ActiveProxies);

            var preRetiredThread = Ioc.Resolve<ServerThread>("Server.Thread.Create", 1);
            var preRetiredDelay = new FakeQuarantineDelay();
            var preRetiredHandle = GameProxyFactory.Create(
                preRetiredThread,
                _scope,
                2,
                new FakeTryCommandReceiver(_ => true),
                _ => new TestActionCommand(() => { }),
                () => { });
            preRetiredHandle.Proxy.Retire();
            GameProxyFactory.StartQuarantine(
                preRetiredThread,
                preRetiredHandle.Proxy,
                preRetiredHandle.Turn,
                cb => new QuarantineCommand(preRetiredDelay, TimeSpan.FromMilliseconds(5), cb).Execute());
            preRetiredDelay.FireNext();
            Assert.Equal(0, preRetiredDelay.PendingCount);
        }

        [Fact]
        public async Task MutualMigration_OnBoundedCapacityOneThreads_WithHealthyThirdGame_CompletesWithoutDeadlockOrStarvation()
        {
            var log1 = new ConcurrentQueue<int>();
            var log2 = new ConcurrentQueue<int>();
            var healthyTicks = 0;
            var quarantineIntercepted = 0;
            using var game1Done = new ManualResetEventSlim();
            using var game1ReverseDone = new ManualResetEventSlim();
            using var game1RelayDone = new ManualResetEventSlim();
            using var game2Done = new ManualResetEventSlim();
            using var healthyDone = new ManualResetEventSlim();

            var scopeDict = (IDictionary<string, Func<object[], object>>)_scope;
            var originalQuarantine = scopeDict["Game.Transfer.Quarantine"];
            scopeDict["Game.Transfer.Quarantine"] = args =>
            {
                Interlocked.Increment(ref quarantineIntercepted);
                return originalQuarantine(args);
            };

            Register("Game.Rules.Mutual", _ => new TestActionCommand(() =>
            {
                var repo = Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable");
                repo.Set(1, Ioc.Resolve<IDictionary<string, object>>(
                    "Game.Item.Create",
                    new Dictionary<string, object> { ["Seq"] = 0 }));

                var game1Milestones = new Dictionary<int, Action>
                {
                    [6] = game1Done.Set,
                    [7] = game1ReverseDone.Set,
                    [8] = game1RelayDone.Set,
                };
                var game2Milestones = new Dictionary<int, Action>
                {
                    [6] = game2Done.Set,
                };

                Register("Commands.Step1", args => new TestActionCommand(() =>
                {
                    var item = (IDictionary<string, object>)args[0];
                    var next = (int)item["Seq"] + 1;
                    item["Seq"] = next;
                    log1.Enqueue(next);
                    game1Milestones.GetValueOrDefault(next, static () => { })();
                }));

                Register("Commands.Step2", args => new TestActionCommand(() =>
                {
                    var item = (IDictionary<string, object>)args[0];
                    var next = (int)item["Seq"] + 1;
                    item["Seq"] = next;
                    log2.Enqueue(next);
                    game2Milestones.GetValueOrDefault(next, static () => { })();
                }));
            }));

            new RegisterIoCDependencyGameCreate().Execute();

            var threadA = Ioc.Resolve<ServerThread>("Server.Thread.Create", 1);
            var threadB = Ioc.Resolve<ServerThread>("Server.Thread.Create", 1);

            var game1 = Ioc.Resolve<TransferableGame>("Game.Create.Transferable", threadA, 2, "Mutual");
            var game2 = Ioc.Resolve<TransferableGame>("Game.Create.Transferable", threadB, 2, "Mutual");
            var healthyGame3 = Ioc.Resolve<ICommandReceiver>("Game.Create", threadA, 2);

            threadA.Start();
            threadB.Start();

            var healthyMilestones = new Dictionary<int, Action>
            {
                [10] = healthyDone.Set,
            };
            for (var i = 0; i < 10; i++)
            {
                healthyGame3.Receive(new TestActionCommand(() =>
                {
                    healthyMilestones.GetValueOrDefault(Interlocked.Increment(ref healthyTicks), static () => { })();
                }));
            }

            for (var i = 0; i < 3; i++)
            {
                Ioc.Resolve<ICommand>("Game.Command.Send", game1, "Commands.Step1", 1).Execute();
                Ioc.Resolve<ICommand>("Game.Command.Send", game2, "Commands.Step2", 1).Execute();
            }

            var transfer1 = Ioc.Resolve<ICommand>("Game.Transfer", game1, threadB);
            var transfer2 = Ioc.Resolve<ICommand>("Game.Transfer", game2, threadA);
            var migrate1 = Task.Run(transfer1.Execute);
            var migrate2 = Task.Run(transfer2.Execute);
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
            await Task.WhenAll(migrate1, migrate2).WaitAsync(Timeout);
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", _scope).Execute();

            for (var i = 0; i < 3; i++)
            {
                Ioc.Resolve<ICommand>("Game.Command.Send", game1, "Commands.Step1", 1).Execute();
                Ioc.Resolve<ICommand>("Game.Command.Send", game2, "Commands.Step2", 1).Execute();
            }

            Assert.True(healthyDone.Wait(Timeout));
            Assert.True(game1Done.Wait(Timeout));
            Assert.True(game2Done.Wait(Timeout));

            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, log1.ToArray());
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, log2.ToArray());
            Assert.Equal(10, healthyTicks);

            var retireWait = DateTime.UtcNow.Add(Timeout);
            while (threadA.State.ActiveProxies > 0 && DateTime.UtcNow < retireWait)
            {
                Thread.Sleep(5);
            }

            Ioc.Resolve<ICommand>("Game.Transfer", game1, threadA).Execute();
            Ioc.Resolve<ICommand>("Game.Command.Send", game1, "Commands.Step1", 1).Execute();
            Assert.True(game1ReverseDone.Wait(Timeout));
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7 }, log1.ToArray());

            var retireWaitB = DateTime.UtcNow.Add(Timeout);
            while (threadB.State.ActiveProxies > 0 && DateTime.UtcNow < retireWaitB)
            {
                Thread.Sleep(5);
            }

            threadB.Receive(Ioc.Resolve<ICommand>("Game.Transfer.Step", game1.Successor!, threadB));
            Ioc.Resolve<ICommand>("Game.Command.Send", game1, "Commands.Step1", 1).Execute();
            Assert.True(game1RelayDone.Wait(Timeout));
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8 }, log1.ToArray());
            Assert.True(Volatile.Read(ref quarantineIntercepted) >= 4);

            Ioc.Resolve<ICommand>("Server.Thread.Stop.Soft", threadA).Execute();
            Ioc.Resolve<ICommand>("Server.Thread.Stop.Soft", threadB).Execute();

            Assert.True(threadA.Join(Timeout));
            Assert.True(threadB.Join(Timeout));
            Assert.Empty(_handled);
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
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

        private sealed class FakeQuarantineDelay : IQuarantineDelay
        {
            private readonly Queue<Action> _callbacks = new Queue<Action>();

            public int ScheduledCount { get; private set; }

            public int PendingCount => _callbacks.Count;

            public void Schedule(TimeSpan duration, Action onElapsed)
            {
                ScheduledCount++;
                _callbacks.Enqueue(onElapsed);
            }

            public void FireNext()
            {
                _callbacks.Dequeue()();
            }
        }
    }
}
