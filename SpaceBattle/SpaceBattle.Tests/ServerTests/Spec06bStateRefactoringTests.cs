using System.Collections.Concurrent;
using App;
using App.Scopes;
using NSubstitute;
using SpaceBattle.Lib;
using SpaceBattle.Server;
using SpaceBattle.Server.Api;
using SpaceBattle.Server.Api.Auth;
using SpaceBattle.Server.Api.Controllers;

namespace SpaceBattle.Test
{
    [Collection("Benchmarks")]
    public class Spec06bStateRefactoringTests : IDisposable
    {
        public void Dispose()
        {
            new InitCommand().Execute();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

        [Fact]
        public void ThreadLoopState_AlternatesHandlesExceptionsAndStopsOnCancel()
        {
            var handled = new List<Exception>();
            Ioc.Resolve<ICommand>(
                "IoC.Register",
                "Exception.Handle",
                (Func<object[], object>)(args => new DelegatingCommand(() => handled.Add((Exception)args[1])))).Execute();

            var inbox = new BlockingCollection<ICommand>();
            var scheduler = new RoundRobinGameScheduler();
            var state = new ServerThreadState(inbox, scheduler);
            var log = new List<string>();

            var loopState = ThreadLoopStateFactory.Create(inbox, scheduler, state);
            inbox.Add(new DelegatingCommand(() => log.Add("msg")));
            loopState = loopState.Next()!;
            Assert.Equal(new[] { "msg" }, log);

            scheduler.MakeReady(new DelegatingCommand(() => throw new InvalidOperationException("boom")));
            loopState = loopState.Next()!;
            Assert.Single(handled);

            inbox.Add(new DelegatingCommand(() => log.Add("blocking")));
            loopState = loopState.Next()!;
            Assert.Equal(new[] { "msg", "blocking" }, log);

            scheduler.MakeReady(new DelegatingCommand(() => log.Add("game-on-inbox-turn")));
            loopState = loopState.Next()!;
            Assert.Equal(new[] { "msg", "blocking", "game-on-inbox-turn" }, log);

            state.RequestHardStop();
            Assert.Null(loopState.Next());

            var cmd = new ServerThreadLoopCommand(inbox, scheduler, state);
            cmd.Execute();

            Assert.Throws<ArgumentNullException>(() => new ServerThreadLoopCommand(null!, scheduler, state));
            Assert.Throws<ArgumentNullException>(() => new ServerThreadLoopCommand(inbox, null!, state));
            Assert.Throws<ArgumentNullException>(() => new ServerThreadLoopCommand(inbox, scheduler, null!));
        }

        [Fact]
        public void GameQuantumState_CoversAllStateTransitions()
        {
            var scheduler = new RoundRobinGameScheduler();
            var turn = new DelegatingCommand(() => { });
            var game = new DelegatingCommand(() => { });

            Assert.Throws<ArgumentOutOfRangeException>(() => new GameQuantumState(0));

            var attached = GameQuantumStateFactory.Attached;
            var idle = GameQuantumStateFactory.Idle;
            var detached = GameQuantumStateFactory.Detached;

            Assert.False(attached.IsIdle);
            Assert.False(attached.IsDetached);
            Assert.Same(attached, attached.OnStart());
            Assert.Same(attached, attached.OnReattach());
            Assert.Same(idle, attached.OnMarkIdle());
            Assert.Same(detached, attached.OnDetach());

            var executed = 0;
            Assert.True(attached.CanContinue(ref executed, 1));
            Assert.False(attached.CanContinue(ref executed, 1));

            Assert.True(idle.IsIdle);
            Assert.False(idle.IsDetached);
            Assert.Same(attached, idle.OnStart());
            Assert.Same(idle, idle.OnMarkIdle());
            Assert.Same(detached, idle.OnDetach());
            Assert.Same(idle, idle.OnReattach());
            Assert.False(idle.CanContinue(ref executed, 10));

            var ownerFromIdle = new GameQuantumState(2);
            ownerFromIdle.MarkIdle();
            new GameQuantumCommand(new DelegatingCommand(() => ownerFromIdle.MarkIdle()), ownerFromIdle, scheduler).Execute();
            Assert.True(ownerFromIdle.IsIdle);
            Assert.False(scheduler.HasReady);

            Assert.False(detached.IsIdle);
            Assert.True(detached.IsDetached);
            Assert.Same(detached, detached.OnStart());
            Assert.Same(detached, detached.OnMarkIdle());
            Assert.Same(detached, detached.OnDetach());
            Assert.Same(attached, detached.OnReattach());
            Assert.False(detached.CanContinue(ref executed, 10));
            detached.ExecuteQuantum(game, ownerFromIdle, scheduler, turn);
            detached.RescheduleIfReady(scheduler, turn);
            Assert.False(scheduler.HasReady);
        }

        [Fact]
        public void GameProxyState_CoversBufferingDrainingAndRetiredTransitions()
        {
            var quantum = new GameQuantumState(5);
            var retiredCount = 0;
            var target = Substitute.For<ITryCommandReceiver>();
            target.TryReceive(Arg.Any<ICommand>()).Returns(true);

            var proxy = new GameProxy(quantum, null, () => retiredCount++);
            proxy.MarkQuarantineElapsed();
            quantum.Start();
            proxy.Execute();
            Assert.True(quantum.IsIdle);
            Assert.False(proxy.IsRetired);

            proxy.AttachTarget(target);
            quantum.Start();
            proxy.Execute();
            Assert.True(proxy.IsRetired);
            Assert.Equal(1, retiredCount);

            proxy.MarkQuarantineElapsed();
            proxy.Retire();
            Assert.Equal(1, retiredCount);

            proxy.AttachTarget(target);
            proxy.Receive(new DelegatingCommand(() => { }));
            quantum.Start();
            proxy.Execute();
            target.Received(1).TryReceive(Arg.Any<ICommand>());

            var directTarget = Substitute.For<ITryCommandReceiver>();
            directTarget.TryReceive(Arg.Any<ICommand>()).Returns(true);
            var draining = GameProxyStateFactory.CreateDraining(directTarget, false);
            draining = draining.AttachTarget(target);
            Assert.False(draining.IsRetired);
            Assert.Throws<ArgumentNullException>(() => GameProxyStateFactory.CreateRetired(null!));
            Assert.Throws<ArgumentNullException>(() => new DrainingProxyState(null!, _ => { }));
            Assert.Throws<ArgumentNullException>(() => new DrainingProxyState(directTarget, null!));

            var buffering = GameProxyStateFactory.CreateBuffering(false);
            var retiredBuffering = buffering.ToRetired();
            Assert.True(retiredBuffering.IsRetired);
            Assert.Same(retiredBuffering, retiredBuffering.ToRetired());
            Assert.Same(retiredBuffering, retiredBuffering.MarkQuarantineElapsed());
        }

        [Fact]
        public void PoliciesAndNullRegistry_BehaveAsExpected()
        {
            var nullRegistry = new NullGameConnectionRegistry();
            var sender = Substitute.For<IClientMessageSending>();
            nullRegistry.Subscribe("g1", "c1", sender);
            nullRegistry.Unsubscribe("g1", "c1");
            nullRegistry.Publish("g1", ReadOnlyMemory<byte>.Empty);
            Assert.Equal(0, nullRegistry.GetConnectionCount("g1"));

            var context = ServerRegisterController.Initialize([], null);
            try
            {
                var noopDetach = WebSocketSubscriptionPolicyFactory.ForGameId("   ").Attach(context, "", "c1", sender);
                noopDetach();
                Assert.Equal(0, context.Connections.GetConnectionCount("g1"));

                var gameDetach = WebSocketSubscriptionPolicyFactory.ForGameId("g1").Attach(context, "g1", "c1", sender);
                Assert.Equal(1, context.Connections.GetConnectionCount("g1"));
                gameDetach();
                Assert.Equal(0, context.Connections.GetConnectionCount("g1"));

                var anon = new AnonymousAuthorizationPolicy();
                var command = new DelegatingCommand(() => { });
                Assert.Same(command, anon.Authorize(command, new CommandDescription(), new object()));

                var snapshotCalled = false;
                new InSeparateScopeCommand(
                    context.ServerScope,
                    new DelegatingCommand(() =>
                    {
                        var dict = (IDictionary<string, Func<object[], object>>)context.ServerScope;
                        dict["Server.Admin.Shutdown.Snapshot"] = _ => new DelegatingCommand(() => snapshotCalled = true);
                        Ioc.Resolve<ICommand>("Server.Admin.Shutdown", "snap.json").Execute();
                    })).Execute();
                Assert.True(snapshotCalled);
            }
            finally
            {
                context.ServerRuntime.StopAllThreads(hard: true);
            }
        }
    }
}
