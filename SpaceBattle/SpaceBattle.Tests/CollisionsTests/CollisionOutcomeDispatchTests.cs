using App;
using App.Scopes;
using NSubstitute;
using SpaceBattle.Lib;

namespace SpaceBattle.Test
{
    public class CollisionOutcomeDispatchTests : IDisposable
    {
        private readonly EnumerableGameObjectRepository _repo = new EnumerableGameObjectRepository();
        private readonly List<int> _destroyedIds = new List<int>();
        private int _gameOverChecks;

        public CollisionOutcomeDispatchTests()
        {
            new InitCommand().Execute();
            var root = Ioc.Resolve<object>("IoC.Scope.Current");
            var scope = Ioc.Resolve<object>("IoC.Scope.Create", root);
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", scope).Execute();

            new RegisterIoCDependencyMacroCommand().Execute();
            new RegisterIoCDependencyCollisionOutcomes().Execute();

            Register("Commands.Empty", _ => new DelegatingCommand(() => { }));
            Register("Game.Repository.ReadOnly", _ => _repo);
            Register(
                "Game.Item.Owner",
                args => ((IDictionary<string, object>)args[0]).TryGetValue("OwnerId", out var raw) && raw is string s
                    ? s
                    : string.Empty);
            Register(
                "Commands.DestroyById",
                args =>
                {
                    var id = (int)args[0];
                    return new DelegatingCommand(() => _destroyedIds.Add(id));
                });
            Register(
                "Commands.CheckGameOver",
                _ => new DelegatingCommand(() => _gameOverChecks++));
        }

        public void Dispose()
        {
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }

        private static IdentifiedCollidingObject MakeObj(int id, string type)
        {
            var inner = Substitute.For<ICollidingObject>();
            inner.Position.Returns(new Vector(0, 0));
            inner.Velocity.Returns(new Vector(0, 0));
            return new IdentifiedCollidingObject(id, type, inner);
        }

        [Fact]
        public void ShipShip_DestroysBothAndChecksGameOver()
        {
            _repo.Set(1, new Dictionary<string, object> { ["OwnerId"] = "p1" });
            _repo.Set(2, new Dictionary<string, object> { ["OwnerId"] = "p2" });

            Ioc.Resolve<ICommand>("Game.Collision.Event", MakeObj(1, "Ship"), MakeObj(2, "Ship")).Execute();

            Assert.Equal(new[] { 1, 2 }, _destroyedIds);
            Assert.Equal(1, _gameOverChecks);
        }

        [Fact]
        public void ShipTorpedo_EnemyAndNeutralDestroyBoth_FriendlyFireIsNoop_AndOrderIsNormalized()
        {
            _repo.Set(1, new Dictionary<string, object> { ["OwnerId"] = "p1" });
            _repo.Set(2, new Dictionary<string, object> { ["OwnerId"] = "p1" });
            _repo.Set(3, new Dictionary<string, object> { ["OwnerId"] = "p2" });
            _repo.Set(4, new Dictionary<string, object>());

            Ioc.Resolve<ICommand>("Game.Collision.Event", MakeObj(2, "Torpedo"), MakeObj(1, "Ship")).Execute();
            Assert.Empty(_destroyedIds);
            Assert.Equal(0, _gameOverChecks);

            Ioc.Resolve<ICommand>("Game.Collision.Event", MakeObj(3, "Torpedo"), MakeObj(1, "Ship")).Execute();
            Assert.Equal(new[] { 1, 3 }, _destroyedIds);
            Assert.Equal(1, _gameOverChecks);

            _destroyedIds.Clear();
            Ioc.Resolve<ICommand>("Game.Collision.Event", MakeObj(1, "Ship"), MakeObj(4, "Torpedo")).Execute();
            Assert.Equal(new[] { 1, 4 }, _destroyedIds);
            Assert.Equal(2, _gameOverChecks);

            _destroyedIds.Clear();
            Ioc.Resolve<ICommand>("Game.Collision.Event", MakeObj(4, "Ship"), MakeObj(1, "Torpedo")).Execute();
            Assert.Equal(new[] { 4, 1 }, _destroyedIds);
            Assert.Equal(3, _gameOverChecks);
        }

        [Fact]
        public void TorpedoTorpedo_DestroysBothWithoutGameOverCheck()
        {
            Ioc.Resolve<ICommand>("Game.Collision.Event", MakeObj(10, "Torpedo"), MakeObj(11, "Torpedo")).Execute();

            Assert.Equal(new[] { 10, 11 }, _destroyedIds);
            Assert.Equal(0, _gameOverChecks);
        }

        [Fact]
        public void DestroyFirstAndDestroySecond_AndCustomRulesPair_Work()
        {
            Ioc.Resolve<ICommand>("Commands.Collision.DestroyFirst", 5, 6).Execute();
            Assert.Equal(new[] { 5 }, _destroyedIds);
            Assert.Equal(1, _gameOverChecks);

            _destroyedIds.Clear();
            Ioc.Resolve<ICommand>("Commands.Collision.DestroySecond", 5, 6).Execute();
            Assert.Equal(new[] { 6 }, _destroyedIds);
            Assert.Equal(2, _gameOverChecks);

            _destroyedIds.Clear();
            Register(
                "Game.Collision.Handle.Mine.Ship",
                args => Ioc.Resolve<ICommand>("Commands.Collision.DestroySecond", (int)args[0], (int)args[1]));
            Ioc.Resolve<ICommand>("Game.Collision.Event", MakeObj(20, "Ship"), MakeObj(21, "Mine")).Execute();
            Assert.Equal(new[] { 20 }, _destroyedIds);
        }

        [Fact]
        public void UnknownPair_FallsBackToDefault_AndHandlerExceptionsPropagate()
        {
            var defaultCalled = false;
            var childScope = Ioc.Resolve<object>("IoC.Scope.Create", Ioc.Resolve<object>("IoC.Scope.Current"));
            new InSeparateScopeCommand(
                childScope,
                new DelegatingCommand(() =>
                {
                    Register("Game.Collision.Default", _ => new DelegatingCommand(() => defaultCalled = true));
                    Ioc.Resolve<ICommand>("Game.Collision.Event", MakeObj(1, "Asteroid"), MakeObj(2, "Comet")).Execute();
                    Assert.True(defaultCalled);

                    Register(
                        "Game.Collision.Handle.Asteroid.Comet",
                        _ => throw new InvalidOperationException("handler-failed"));
                    Assert.Throws<InvalidOperationException>(() =>
                        Ioc.Resolve<ICommand>("Game.Collision.Event", MakeObj(1, "Asteroid"), MakeObj(2, "Comet")));
                })).Execute();
        }
    }
}
