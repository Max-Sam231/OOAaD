using System.Collections.Concurrent;
using App;
using App.Scopes;
using SpaceBattle.Lib;
using Xunit;

namespace SpaceBattle.Test
{
    public class ServerThreadTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private readonly List<string> _log = new List<string>();
        private readonly List<object[]> _handled = new List<object[]>();
        private readonly BlockingCollection<ICommand> _inbox = new BlockingCollection<ICommand>();
        private readonly RoundRobinGameScheduler _scheduler = new RoundRobinGameScheduler();
        private readonly ServerThreadState _state;
        private readonly ServerThreadLoopCommand _loop;

        public ServerThreadTests()
        {
            new InitCommand().Execute();

            var scope = Ioc.Resolve<object>("IoC.Scope.Create");

            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", scope).Execute();

            Ioc.Resolve<ICommand>(
                "IoC.Register",
                "Exception.Handle",
                (Func<object[], object>)(args =>
                {
                    _handled.Add(args);

                    return new TestActionCommand(() => { });
                })
            ).Execute();

            new RegisterIoCDependencyServerThread().Execute();

            _state = new ServerThreadState(_inbox, _scheduler);
            _loop = new ServerThreadLoopCommand(_inbox, _scheduler, _state);
        }

        private TestActionCommand Log(string entry)
        {
            return new TestActionCommand(() => _log.Add(entry));
        }

        [Fact]
        public void Loop_HardStop_SkipsRemainingInboxCommands()
        {
            _inbox.Add(Log("first"));
            _inbox.Add(new HardStopServerThreadCommand(_state));
            _inbox.Add(Log("second"));

            _loop.Execute();

            Assert.Equal(new[] { "first" }, _log);
        }

        [Fact]
        public void Loop_SoftStop_DrainsInboxBeforeStopping()
        {
            _inbox.Add(new SoftStopServerThreadCommand(_state));
            _inbox.Add(Log("first"));
            _inbox.Add(Log("second"));

            _loop.Execute();

            Assert.Equal(new[] { "first", "second" }, _log);
        }

        [Fact]
        public void Loop_CommandThrows_RoutesToExceptionHandlerAndContinues()
        {
            var exception = new InvalidOperationException();
            var failing = new TestActionCommand(() => throw exception);
            _inbox.Add(failing);
            _inbox.Add(Log("next"));
            _inbox.Add(new SoftStopServerThreadCommand(_state));

            _loop.Execute();

            var handled = Assert.Single(_handled);
            Assert.Same(failing, handled[0]);
            Assert.Same(exception, handled[1]);
            Assert.Equal(new[] { "next" }, _log);
        }

        [Fact]
        public void Loop_SoftStop_KeepsRunningReadyGamesUntilNoneIsReady()
        {
            var turns = 0;
            ICommand? game = null;
            var rescheduleOnTurn = new Dictionary<int, Action>
            {
                [1] = () => _scheduler.MakeReady(game!),
                [2] = () => _scheduler.MakeReady(game!),
            };
            game = new TestActionCommand(() =>
            {
                turns++;
                _log.Add("game");
                rescheduleOnTurn.GetValueOrDefault(turns, static () => { })();
            });
            _scheduler.MakeReady(game);
            _inbox.Add(new SoftStopServerThreadCommand(_state));

            _loop.Execute();

            Assert.Equal(new[] { "game", "game", "game" }, _log);
        }

        [Fact]
        public void Loop_WithReadyGame_AlternatesInboxCommandsAndGameTurns()
        {
            ICommand? game = null;
            game = new TestActionCommand(() =>
            {
                _log.Add("game");
                _scheduler.MakeReady(game!);
            });
            _scheduler.MakeReady(game);
            _inbox.Add(Log("message 1"));
            _inbox.Add(Log("message 2"));
            _inbox.Add(new HardStopServerThreadCommand(_state));

            _loop.Execute();

            Assert.Equal(new[] { "message 1", "game", "message 2", "game" }, _log);
        }

        [Fact]
        public void Thread_ExecutesReceivedCommandsOnItsOwnThread_AndSoftStops()
        {
            var executedOn = 0;
            var thread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            thread.Receive(new TestActionCommand(() => executedOn = Environment.CurrentManagedThreadId));
            Ioc.Resolve<ICommand>("Server.Thread.Stop.Soft", thread).Execute();

            thread.Start();

            Assert.True(thread.Join(Timeout));
            Assert.NotEqual(0, executedOn);
            Assert.NotEqual(Environment.CurrentManagedThreadId, executedOn);
        }

        [Fact]
        public void Thread_HardStop_SkipsCommandsReceivedAfterIt()
        {
            using var beforeEntered = new ManualResetEventSlim();
            using var releaseBefore = new ManualResetEventSlim();
            var thread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            thread.Receive(new TestActionCommand(() =>
            {
                _log.Add("before");
                beforeEntered.Set();
                releaseBefore.Wait(Timeout);
            }));

            thread.Start();
            Assert.True(beforeEntered.Wait(Timeout));

            thread.Receive(Log("after"));
            Ioc.Resolve<ICommand>("Server.Thread.Stop.Hard", thread).Execute();
            releaseBefore.Set();

            Assert.True(thread.Join(Timeout));
            Assert.Equal(new[] { "before" }, _log);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        public void ThreadCreate_WithNonPositiveBoundedCapacity_ThrowsArgumentOutOfRangeException(int capacity)
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => Ioc.Resolve<ServerThread>("Server.Thread.Create", capacity));
        }

        [Fact]
        public void TryReceive_AndTryEnqueue_EnforceBoundedCapacityWithoutBlocking()
        {
            var thread = Ioc.Resolve<ServerThread>("Server.Thread.Create", 1);
            var tryEnqueue = Ioc.Resolve<Func<ICommand, bool>>("Server.Thread.TryEnqueue", thread);

            Assert.Throws<ArgumentNullException>(() => thread.TryReceive(null!));
            Assert.True(tryEnqueue(Log("one")));
            Assert.False(tryEnqueue(Log("two")));

            Ioc.Resolve<ICommand>("Server.Thread.Stop.Soft", thread);
            thread.Start();

            using var drained = new ManualResetEventSlim();
            var spinDeadline = DateTime.UtcNow.Add(Timeout);
            while (!thread.TryReceive(new TestActionCommand(drained.Set)) && DateTime.UtcNow < spinDeadline)
            {
                Thread.Yield();
            }

            Assert.True(drained.Wait(Timeout));
            Ioc.Resolve<ICommand>("Server.Thread.Stop.Soft", thread).Execute();
            Assert.True(thread.Join(Timeout));
            Assert.Equal(new[] { "one" }, _log);
        }

        [Fact]
        public void HardStop_WakesIdleThreadAndStopsFullBoundedThreadWithoutBlocking()
        {
            var idleThread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            idleThread.Start();
            Thread.Sleep(15);
            Ioc.Resolve<ICommand>("Server.Thread.Stop.Hard", idleThread).Execute();
            Assert.True(idleThread.Join(Timeout));

            using var started = new ManualResetEventSlim();
            using var gate = new ManualResetEventSlim();
            var fullThread = Ioc.Resolve<ServerThread>("Server.Thread.Create", 1);
            fullThread.Receive(new TestActionCommand(() =>
            {
                started.Set();
                gate.Wait(Timeout);
            }));
            fullThread.Start();
            Assert.True(started.Wait(Timeout));

            Assert.True(fullThread.TryReceive(Log("fills-single-slot")));
            Assert.False(fullThread.TryReceive(Log("rejected")));

            Ioc.Resolve<ICommand>("Server.Thread.Stop.Hard", fullThread).Execute();
            gate.Set();

            Assert.True(fullThread.Join(Timeout));
            Assert.Empty(_log);
        }

        [Fact]
        public void SoftStop_WaitsUntilActiveProxiesReachZero()
        {
            var state = new ServerThreadState(_inbox, _scheduler);
            state.RegisterActiveProxy();
            Assert.Equal(1, state.ActiveProxies);

            state.RequestSoftStop();
            Assert.True(state.CanContinue);

            state.UnregisterActiveProxy();
            Assert.Equal(0, state.ActiveProxies);
            Assert.False(state.CanContinue);
        }

        [Fact]
        public void Quiesce_StopsThreadAfterCurrentQuantumLeavingRemainingGameQueueIntact()
        {
            Assert.Throws<ArgumentNullException>(() => new QuiesceServerThreadCommand(null!));

            var thread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            var quantumState = new GameQuantumState(2);
            var gameScope = Ioc.Resolve<object>("IoC.Scope.Create");
            new InSeparateScopeCommand(gameScope, new RegisterIoCDependencyGameQuantum(quantumState)).Execute();

            var rawGame = new Game();
            var turn = new GameQuantumCommand(new InSeparateScopeCommand(gameScope, rawGame), quantumState, thread.Scheduler);
            var receiver = new SchedulingCommandReceiver(rawGame, thread.Scheduler, turn);

            thread.Receive(new TestActionCommand(() =>
            {
                for (var i = 1; i <= 5; i++)
                {
                    var index = i;
                    receiver.Receive(Log($"cmd-{index}"));
                }
            }));

            Ioc.Resolve<ICommand>("Server.Thread.Quiesce", thread).Execute();
            thread.Start();

            Assert.True(thread.Join(Timeout));
            Assert.Equal(new[] { "cmd-1", "cmd-2" }, _log);
            Assert.True(thread.Scheduler.HasReady);
        }

        [Fact]
        public void QuantumState_DetachAndReattach_PreventExecutionAndReschedulingUntilReattached()
        {
            var state = new GameQuantumState(3);
            var scheduler = new RoundRobinGameScheduler();
            var executed = 0;

            var onStep = new Dictionary<int, Action>
            {
                [1] = state.Detach,
            };
            ICommand? inner = null;
            inner = new TestActionCommand(() =>
            {
                while (state.CanContinue())
                {
                    executed++;
                    onStep.GetValueOrDefault(executed, static () => { })();
                }
            });

            var turn = new GameQuantumCommand(inner, state, scheduler);
            turn.Execute();

            Assert.True(state.IsDetached);
            Assert.Equal(1, executed);
            Assert.False(scheduler.HasReady);

            turn.Execute();
            Assert.Equal(1, executed);
            Assert.False(scheduler.HasReady);

            state.Reattach();
            Assert.False(state.IsDetached);

            turn.Execute();
            Assert.Equal(4, executed);
            Assert.True(scheduler.HasReady);
        }

        [Fact]
        public void Thread_ResolvesDependenciesFromTheScopeItWasCreatedIn()
        {
            var failing = new TestActionCommand(() => throw new InvalidOperationException());
            var thread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            thread.Receive(failing);
            Ioc.Resolve<ICommand>("Server.Thread.Stop.Soft", thread).Execute();

            thread.Start();

            Assert.True(thread.Join(Timeout));
            Assert.Same(failing, Assert.Single(_handled)[0]);
        }
    }
}
