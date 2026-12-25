using App;
using App.Scopes;
using SpaceBattle.Lib;
using SpaceBattle.Server;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Test
{
    public class MatchStateAndGameOverTests : IDisposable
    {
        public MatchStateAndGameOverTests()
        {
            new InitCommand().Execute();
            var root = Ioc.Resolve<object>("IoC.Scope.Current");
            var scope = Ioc.Resolve<object>("IoC.Scope.Create", root);
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", scope).Execute();
        }

        public void Dispose()
        {
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }

        [Fact]
        public void LifecycleStatesAndMatchState_EnforceGoFStateAndValidation()
        {
            var finished = new FinishedMatchLifecycleState();
            var running = new RunningMatchLifecycleState(finished);

            Assert.Throws<ArgumentNullException>(() => new RunningMatchLifecycleState(null!));
            Assert.Throws<ArgumentNullException>(() => running.RunWhenActive(null!));
            Assert.Throws<ArgumentNullException>(() => finished.RunWhenActive(null!));
            Assert.Throws<ArgumentNullException>(() => new MatchState(null!));
            Assert.Throws<ArgumentNullException>(() => new MatchState(running, null!, null));
            Assert.Throws<ArgumentNullException>(() => new CheckGameOverCommand(null!));

            Assert.False(running.IsGameOver);
            Assert.True(finished.IsGameOver);
            Assert.Same(finished, running.Next());
            Assert.Same(finished, finished.Next());

            var state = new MatchState(running);
            Assert.Throws<ArgumentNullException>(() => state.TryComplete(null!));
            Assert.Throws<ArgumentNullException>(() => state.CountAliveTargets(null!, new EnumerableGameObjectRepository()));
            Assert.Throws<ArgumentNullException>(() => state.CountAliveTargets(new EnumerableGameObjectRepository(), null!));

            Assert.Same(running, state.Lifecycle);
            state.Finish("p1");
            Assert.True(state.IsGameOver);
            Assert.Equal("p1", state.WinnerPlayerId);
            Assert.Same(finished, state.Lifecycle);

            state.Finish("p2");
            Assert.Equal("p1", state.WinnerPlayerId);
        }

        [Fact]
        public void CountAliveTargetsAndCheckGameOver_SupportCustomVictoryTargetWinnerDrawAndIdempotency()
        {
            var repo = new EnumerableGameObjectRepository();
            Register("Game.Repository.ReadOnly", _ => repo);
            Register("Game.Victory.TargetType", _ => "Cruiser");

            var publishedWinners = new List<string?>();
            var finishedCalls = 0;
            Register("Game.Events.PublishGameOver", args => new DelegatingCommand(() => publishedWinners.Add((string?)args[0])));
            Register("Game.Finish", _ => new DelegatingCommand(() => finishedCalls++));

            repo.Set(1, new Dictionary<string, object> { ["ObjectType"] = "Ship", ["IsAlive"] = true, ["OwnerId"] = "p1" });
            repo.Set(2, new Dictionary<string, object> { ["ObjectType"] = "Cruiser", ["IsAlive"] = false, ["OwnerId"] = "p1" });
            repo.Set(3, new Dictionary<string, object> { ["ObjectType"] = "Cruiser", ["IsAlive"] = true, ["OwnerId"] = "   " });
            repo.Set(7, new Dictionary<string, object> { ["ObjectType"] = "Cruiser", ["OwnerId"] = "p1" });
            repo.Set(8, new Dictionary<string, object> { ["ObjectType"] = "Cruiser", ["IsAlive"] = "yes", ["OwnerId"] = "p1" });
            repo.Set(9, new Dictionary<string, object> { ["ObjectType"] = "Cruiser", ["IsAlive"] = true });
            repo.Set(10, new Dictionary<string, object> { ["ObjectType"] = "Cruiser", ["IsAlive"] = true, ["OwnerId"] = 123 });
            repo.Set(4, new Dictionary<string, object> { ["ObjectType"] = "Cruiser", ["IsAlive"] = true, ["OwnerId"] = "p1" });
            repo.Set(5, new Dictionary<string, object> { ["ObjectType"] = "Cruiser", ["IsAlive"] = true, ["OwnerId"] = "p1" });
            repo.Set(6, new Dictionary<string, object> { ["ObjectType"] = "Cruiser", ["IsAlive"] = true, ["OwnerId"] = "p2" });

            var state = new MatchState(new RunningMatchLifecycleState(new FinishedMatchLifecycleState()));
            var cmd = new CheckGameOverCommand(state);

            cmd.Execute();
            Assert.False(state.IsGameOver);
            Assert.Equal(0, finishedCalls);
            Assert.Equal(new[] { "p1", "p2" }, state.Players);

            repo.Get(6)["IsAlive"] = false;
            cmd.Execute();
            Assert.True(state.IsGameOver);
            Assert.Equal("p1", state.WinnerPlayerId);
            Assert.Single(publishedWinners);
            Assert.Equal("p1", publishedWinners[0]);
            Assert.Equal(1, finishedCalls);

            cmd.Execute();
            Assert.Equal(1, finishedCalls);

            var drawState = new MatchState(
                new RunningMatchLifecycleState(new FinishedMatchLifecycleState()),
                new[] { "p1", "p2" },
                null);
            repo.Get(4)["IsAlive"] = false;
            repo.Get(5)["IsAlive"] = false;
            new CheckGameOverCommand(drawState).Execute();
            Assert.True(drawState.IsGameOver);
            Assert.Null(drawState.WinnerPlayerId);
            Assert.Null(publishedWinners[1]);
        }

        [Fact]
        public void RegisterIoCDependencyGameState_ReindexFinishAndServerPublish_WorkWithAndWithoutConnections()
        {
            Assert.Throws<ArgumentNullException>(() => new RegisterIoCDependencyGameState(null!, Array.Empty<string>(), false, null));
            Assert.Throws<ArgumentNullException>(() => new RegisterIoCDependencyGameState("g", null!, false, null));

            var rawRepo = new EnumerableGameObjectRepository();
            var receiver = new NoopReceiver();
            var connections = new GameConnectionRegistry();
            var activeActions = new ActiveActionRegistry();
            var stopped = false;
            var bridge = new CommandInjectableCommand();
            bridge.Inject(new DelegatingCommand(() => { }));
            activeActions.Register(
                new ActiveActionDescriptor { BridgeId = "b1", GameItemId = 1, ActionType = "Commands.Test" },
                bridge);

            new RegisterIoCDependencyTransactions(rawRepo, receiver).Execute();
            Register("Commands.Empty", _ => new DelegatingCommand(() => stopped = true));
            Register("Game.Victory.TargetType", _ => "Ship");
            Register("Game.Step.Current", _ => 7L);
            Register("Server.Connections", _ => connections);
            Register("Game.Actions.Registry", _ => activeActions);
            new RegisterIoCDependencyGameControlCommands().Execute();
            new RegisterIoCDependencyGameState("g-1", new[] { "p1", "p2" }, false, null).Execute();

            var repo = Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable");
            repo.Set(1, new Dictionary<string, object> { ["OwnerId"] = "p1", ["IsAlive"] = true, ["Position"] = new Vector(1, 2), ["ObjectType"] = "Ship" });
            repo.Set(2, new Dictionary<string, object> { ["OwnerId"] = "p2", ["IsAlive"] = false, ["Position"] = new Vector(3, 4), ["ObjectType"] = "Ship" });
            repo.Set(3, new Dictionary<string, object>());
            repo.Set(4, new Dictionary<string, object> { ["IsAlive"] = true, ["Position"] = "invalid" });
            repo.Set(5, new Dictionary<string, object> { ["IsAlive"] = "yes" });

            Ioc.Resolve<ICommand>("Game.State.Reindex").Execute();
            Ioc.Resolve<ICommand>("Game.State.Reindex", 10).Execute();
            var grid = Ioc.Resolve<ISectorGrid>("Game.SectorGrid");
            Assert.True(grid.Contains(1));
            Assert.False(grid.Contains(2));
            Assert.False(grid.Contains(3));
            Assert.Equal(10, Ioc.Resolve<IEntityIdGenerating>("Game.EntityId.Generator").PeekNextId());

            Ioc.Resolve<ICommand>("Game.Events.PublishGameOver", "p1").Execute();

            var received = new List<ReadOnlyMemory<byte>>();
            connections.Subscribe("g-1", "c-1", new TestSender(received));
            Ioc.Resolve<ICommand>("Game.Events.PublishGameOver", "p1").Execute();
            Ioc.Resolve<ICommand>("Game.Events.PublishGameOver").Execute();
            Assert.Equal(2, received.Count);

            Ioc.Resolve<ICommand>("Game.Finish").Execute();
            Assert.Empty(activeActions.Active);
            bridge.Execute();
            Assert.True(stopped);

            var restoredScope = Ioc.Resolve<object>("IoC.Scope.Create", Ioc.Resolve<object>("IoC.Scope.Parent"));
            new InSeparateScopeCommand(
                restoredScope,
                new DelegatingCommand(() =>
                {
                    new RegisterIoCDependencyTransactions().Execute();
                    Register("Game.Victory.TargetType", _ => "Ship");
                    Register("Commands.Empty", _ => new DelegatingCommand(() => { }));
                    new RegisterIoCDependencyGameState("g-restored", new[] { "p1" }, true, "p1").Execute();

                    var restoredState = Ioc.Resolve<MatchState>("Game.Match.State");
                    Assert.True(restoredState.IsGameOver);
                    Assert.Equal("p1", restoredState.WinnerPlayerId);

                    Ioc.Resolve<ICommand>("Game.Events.PublishGameOver", "p1").Execute();
                    Ioc.Resolve<ICommand>("Game.Finish").Execute();
                })).Execute();
        }

        private sealed class NoopReceiver : ICommandReceiver
        {
            public void Receive(ICommand command)
            {
            }
        }

        private sealed class TestSender : IClientMessageSending
        {
            private readonly List<ReadOnlyMemory<byte>> _messages;

            public TestSender(List<ReadOnlyMemory<byte>> messages)
            {
                _messages = messages;
            }

            public bool TrySend(ReadOnlyMemory<byte> payload)
            {
                _messages.Add(payload);
                return true;
            }

            public void Complete()
            {
            }
        }
    }
}
