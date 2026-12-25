using System.Collections.Concurrent;
using App;
using NSubstitute;
using SpaceBattle.Lib;
using Xunit;

namespace SpaceBattle.Test
{
    public class ServerLoopStateTests
    {
        [Fact]
        public void ThreadLoopStateFactory_WithNullArguments_ThrowsArgumentNullException()
        {
            var inbox = new BlockingCollection<ICommand>();
            var scheduler = new RoundRobinGameScheduler();
            var state = new ServerThreadState(inbox, scheduler);

            Assert.Throws<ArgumentNullException>(() => ThreadLoopStateFactory.Create(null!, scheduler, state));
            Assert.Throws<ArgumentNullException>(() => ThreadLoopStateFactory.Create(inbox, null!, state));
            Assert.Throws<ArgumentNullException>(() => ThreadLoopStateFactory.Create(inbox, scheduler, null!));
        }

        [Fact]
        public void ThreadLoopStates_AlternateAndHandleEmptyAndReadyCases()
        {
            var inbox = new BlockingCollection<ICommand>();
            var scheduler = new RoundRobinGameScheduler();
            var state = new ServerThreadState(inbox, scheduler);
            var msg1 = Substitute.For<ICommand>();
            var msg2 = Substitute.For<ICommand>();
            var msg3 = Substitute.For<ICommand>();
            var game1 = Substitute.For<ICommand>();
            var game2 = Substitute.For<ICommand>();

            var inboxTurn = ThreadLoopStateFactory.Create(inbox, scheduler, state);
            Assert.IsType<InboxTurnLoopState>(inboxTurn);

            inbox.Add(msg1);
            Assert.Same(msg1, inboxTurn.Next());

            var schedulerTurn = inboxTurn.Advance();
            Assert.IsType<SchedulerTurnLoopState>(schedulerTurn);

            inbox.Add(msg2);
            Assert.Same(msg2, schedulerTurn.Next());

            Assert.Same(inboxTurn, schedulerTurn.Advance());

            scheduler.MakeReady(game1);
            inbox.Add(msg3);
            Assert.Same(msg3, inboxTurn.Next());
            Assert.Same(game1, schedulerTurn.Next());

            scheduler.MakeReady(game2);
            Assert.Same(game2, inboxTurn.Next());
        }

        [Fact]
        public void ThreadLoopCommand_WhenWaitingWithoutReadyGame_ExitsOnHardStopCancellation()
        {
            var inbox = new BlockingCollection<ICommand>();
            var scheduler = new RoundRobinGameScheduler();
            var state = new ServerThreadState(inbox, scheduler);
            var loop = new ServerThreadLoopCommand(inbox, scheduler, state);

            using var started = new ManualResetEventSlim();
            using var done = new ManualResetEventSlim();
            var worker = new Thread(() =>
            {
                started.Set();
                loop.Execute();
                done.Set();
            })
            {
                IsBackground = true,
            };

            worker.Start();
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
            Thread.Sleep(15);
            state.RequestHardStop();
            Assert.True(done.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
        }

        [Fact]
        public void ThreadLoopCommand_WhenReadyGamesAndInboxPresent_AlternatesFairly()
        {
            var inbox = new BlockingCollection<ICommand>();
            var scheduler = new RoundRobinGameScheduler();
            var state = new ServerThreadState(inbox, scheduler);
            var log = new List<string>();
            var gameRuns = 0;
            ICommand? game = null;
            var onRun = new Dictionary<int, Action>
            {
                [1] = () => scheduler.MakeReady(game!),
            };
            game = new TestActionCommand(() =>
            {
                gameRuns++;
                log.Add($"game-{gameRuns}");
                onRun.GetValueOrDefault(gameRuns, static () => { })();
            });

            scheduler.MakeReady(game);
            inbox.Add(new TestActionCommand(() => log.Add("msg-1")));
            inbox.Add(new TestActionCommand(() => log.Add("msg-2")));
            inbox.Add(new HardStopServerThreadCommand(state));

            new ServerThreadLoopCommand(inbox, scheduler, state).Execute();

            Assert.Equal(new[] { "msg-1", "game-1", "msg-2", "game-2" }, log);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-3)]
        public void QuantumState_WithNonPositiveLimit_ThrowsArgumentOutOfRangeException(int limit)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new GameQuantumState(limit));
        }

        [Fact]
        public void QuantumState_AttachedTransitions_MatchExpectedSemantics()
        {
            var state = new GameQuantumState(1);

            Assert.False(state.IsIdle);
            Assert.False(state.IsDetached);

            state.Reattach();
            Assert.False(state.IsIdle);
            Assert.False(state.IsDetached);

            Assert.True(state.CanContinue());
            Assert.False(state.CanContinue());

            state.Start();
            Assert.False(state.IsIdle);
            Assert.False(state.IsDetached);
            Assert.True(state.CanContinue());
        }

        [Fact]
        public void QuantumState_IdleTransitions_MatchExpectedSemantics()
        {
            var state = new GameQuantumState(2);
            state.MarkIdle();

            Assert.True(state.IsIdle);
            Assert.False(state.IsDetached);
            Assert.False(state.CanContinue());

            state.MarkIdle();
            Assert.True(state.IsIdle);

            state.Reattach();
            Assert.True(state.IsIdle);
            Assert.False(state.IsDetached);

            state.Start();
            Assert.False(state.IsIdle);
            Assert.False(state.IsDetached);
            Assert.True(state.CanContinue());
        }

        [Fact]
        public void QuantumState_DetachWhileIdle_ReattachesAsIdleUntilStart()
        {
            var state = new GameQuantumState(2);
            state.MarkIdle();
            state.Detach();

            Assert.True(state.IsIdle);
            Assert.True(state.IsDetached);
            Assert.False(state.CanContinue());

            state.Detach();
            state.MarkIdle();
            Assert.True(state.IsIdle);
            Assert.True(state.IsDetached);

            state.Reattach();
            Assert.True(state.IsIdle);
            Assert.False(state.IsDetached);
            Assert.False(state.CanContinue());

            state.Start();
            Assert.False(state.IsIdle);
            Assert.False(state.IsDetached);
            Assert.True(state.CanContinue());
        }

        [Fact]
        public void QuantumState_DetachThenMarkIdle_ReattachesAsIdle_AndStartClearsIdleWhileDetached()
        {
            var state = new GameQuantumState(1);
            state.Detach();

            Assert.False(state.IsIdle);
            Assert.True(state.IsDetached);
            Assert.False(state.CanContinue());

            state.Detach();
            Assert.True(state.IsDetached);
            Assert.False(state.IsIdle);

            state.MarkIdle();
            Assert.True(state.IsDetached);
            Assert.True(state.IsIdle);

            state.Start();
            Assert.True(state.IsDetached);
            Assert.False(state.IsIdle);

            state.Reattach();
            Assert.False(state.IsDetached);
            Assert.False(state.IsIdle);
            Assert.True(state.CanContinue());
        }

        [Fact]
        public void QuantumCommand_IdleAndDetachedExecution_FollowsExactSemantics()
        {
            var state = new GameQuantumState(2);
            var scheduler = new RoundRobinGameScheduler();
            var runs = 0;
            var turn = new GameQuantumCommand(new TestActionCommand(() => runs++), state, scheduler);

            state.MarkIdle();
            turn.Execute();
            Assert.Equal(1, runs);
            Assert.False(state.IsIdle);
            Assert.True(scheduler.TryTakeReady(out var ready));
            Assert.Same(turn, ready);

            state.Detach();
            turn.Execute();
            Assert.Equal(1, runs);
            Assert.False(scheduler.HasReady);

            state.Reattach();
            var detachDuringTurn = new GameQuantumCommand(new TestActionCommand(state.Detach), state, scheduler);
            detachDuringTurn.Execute();
            Assert.True(state.IsDetached);
            Assert.False(scheduler.HasReady);

            state.Reattach();
            var idleDuringTurn = new GameQuantumCommand(new TestActionCommand(state.MarkIdle), state, scheduler);
            idleDuringTurn.Execute();
            Assert.True(state.IsIdle);
            Assert.False(scheduler.HasReady);

            state.Start();
            var detachAndReattachDuringTurn = new GameQuantumCommand(
                new TestActionCommand(() =>
                {
                    state.Detach();
                    state.Reattach();
                }),
                state,
                scheduler);
            detachAndReattachDuringTurn.Execute();
            Assert.True(scheduler.TryTakeReady(out var reattachedReady));
            Assert.Same(detachAndReattachDuringTurn, reattachedReady);

            var idleDetachReattachDuringTurn = new GameQuantumCommand(
                new TestActionCommand(() =>
                {
                    state.MarkIdle();
                    state.Detach();
                    state.Reattach();
                }),
                state,
                scheduler);
            idleDetachReattachDuringTurn.Execute();
            Assert.True(state.IsIdle);
            Assert.False(scheduler.HasReady);
        }

        [Fact]
        public void RoundRobinScheduler_HandlesEmptyDuplicatesAndOrder()
        {
            var scheduler = new RoundRobinGameScheduler();
            var first = Substitute.For<ICommand>();
            var second = Substitute.For<ICommand>();

            Assert.False(scheduler.HasReady);
            Assert.False(scheduler.TryTakeReady(out var none));
            Assert.Null(none);

            scheduler.MakeReady(first);
            scheduler.MakeReady(first);
            scheduler.MakeReady(second);

            Assert.True(scheduler.HasReady);
            Assert.True(scheduler.TryTakeReady(out var takenFirst));
            Assert.Same(first, takenFirst);
            Assert.True(scheduler.TryTakeReady(out var takenSecond));
            Assert.Same(second, takenSecond);
            Assert.False(scheduler.HasReady);

            scheduler.MakeReady(first);
            Assert.True(scheduler.HasReady);
        }
    }
}
