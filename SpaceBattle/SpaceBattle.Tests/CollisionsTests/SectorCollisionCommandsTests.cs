using App;
using App.Scopes;
using NSubstitute;
using SpaceBattle.Lib;

namespace SpaceBattle.Test
{
    public class SectorCollisionCommandsTests : IDisposable
    {
        public SectorCollisionCommandsTests()
        {
            new InitCommand().Execute();
            var root = Ioc.Resolve<object>("IoC.Scope.Current");
            var scope = Ioc.Resolve<object>("IoC.Scope.Create", root);
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", scope).Execute();

            new RegisterIoCDependencyAdapterFactory().Execute();
            new RegisterIoCDependencyCommandFactory().Execute();
            new RegisterIoCDependencySectorCollisions().Execute();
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
        public void IdentifiedCollidingObject_ValidatesAndForwardsProperties()
        {
            var inner = Substitute.For<ICollidingObject>();
            inner.Position.Returns(new Vector(3, 4));
            inner.Velocity.Returns(new Vector(1, -2));

            Assert.ThrowsAny<ArgumentException>(() => new IdentifiedCollidingObject(1, " ", inner));
            Assert.Throws<ArgumentNullException>(() => new IdentifiedCollidingObject(1, "Ship", null!));

            var wrapped = new IdentifiedCollidingObject(7, "Ship", inner);
            Assert.Equal(7, wrapped.ObjectId);
            Assert.Equal("Ship", wrapped.ObjectType);
            Assert.Equal(new Vector(3, 4), wrapped.Position);
            Assert.Equal(new Vector(1, -2), wrapped.Velocity);
        }

        [Fact]
        public void UpdateSectorCommand_ValidatesAndUpdatesGrid()
        {
            Assert.Throws<ArgumentNullException>(() => new UpdateSectorCommand(null!));

            var grid = new SectorGrid();
            Register("Game.SectorGrid", _ => grid);

            var item = new Dictionary<string, object>
            {
                ["ObjectId"] = 1,
                ["ObjectType"] = "Ship",
                ["Position"] = new Vector(10, 5),
                ["Angle"] = new Angle(0, 8),
                ["Speed"] = 2,
            };

            Ioc.Resolve<ICommand>("Commands.UpdateSector", item).Execute();
            Assert.True(grid.Contains(1));
        }

        [Fact]
        public void CheckSectorCollisionsCommand_HandlesZeroNeighborsSelfDeathAndNeighborDeath()
        {
            Assert.Throws<ArgumentNullException>(() => new CheckSectorCollisionsCommand(null!));

            var grid = new SectorGrid();
            Register("Game.SectorGrid", _ => grid);
            var repo = new EnumerableGameObjectRepository();
            Register("Game.Repository.ReadOnly", _ => repo);

            var checkedPairs = new List<(int A, int B)>();
            Register("Game.Collision.Check", _ => true);
            var onCollisionTarget = new Dictionary<int, Action>
            {
                [2] = () => grid.RemoveObject(2),
                [3] = () => grid.RemoveObject(1),
            };
            Register("Game.Collision.Event", args =>
            {
                var a = (IdentifiedCollidingObject)args[0];
                var b = (IdentifiedCollidingObject)args[1];
                checkedPairs.Add((a.ObjectId, b.ObjectId));
                onCollisionTarget.GetValueOrDefault(b.ObjectId, static () => { })();

                return new DelegatingCommand(() => { });
            });

            var ship1 = new Dictionary<string, object>
            {
                ["ObjectId"] = 1,
                ["ObjectType"] = "Ship",
                ["Position"] = new Vector(0, 0),
                ["Angle"] = new Angle(0, 8),
                ["Speed"] = 1,
            };
            repo.Set(1, ship1);
            grid.UpdateObject(1, new Vector(0, 0));

            Ioc.Resolve<ICommand>("Commands.CheckSectorCollisions", ship1).Execute();
            Assert.Empty(checkedPairs);

            var ship2 = new Dictionary<string, object>
            {
                ["ObjectId"] = 2,
                ["ObjectType"] = "Ship",
                ["Position"] = new Vector(1, 0),
                ["Angle"] = new Angle(0, 8),
                ["Speed"] = 0,
            };
            var ship3 = new Dictionary<string, object>
            {
                ["ObjectId"] = 3,
                ["ObjectType"] = "Ship",
                ["Position"] = new Vector(2, 0),
                ["Angle"] = new Angle(0, 8),
                ["Speed"] = 0,
            };
            var ship4 = new Dictionary<string, object>
            {
                ["ObjectId"] = 4,
                ["ObjectType"] = "Ship",
                ["Position"] = new Vector(3, 0),
                ["Angle"] = new Angle(0, 8),
                ["Speed"] = 0,
            };
            repo.Set(2, ship2);
            repo.Set(3, ship3);
            repo.Set(4, ship4);
            grid.UpdateObject(2, new Vector(1, 0));
            grid.UpdateObject(3, new Vector(2, 0));
            grid.UpdateObject(4, new Vector(3, 0));

            var fakeGrid = Substitute.For<ISectorGrid>();
            fakeGrid.GetNeighborIds(1).Returns(new[] { 2, 3, 4 });
            fakeGrid.Contains(1).Returns(true, true, false);
            fakeGrid.Contains(2).Returns(false);
            fakeGrid.Contains(3).Returns(true);
            var childScope = Ioc.Resolve<object>("IoC.Scope.Create", Ioc.Resolve<object>("IoC.Scope.Current"));
            new InSeparateScopeCommand(
                childScope,
                new DelegatingCommand(() =>
                {
                    Register("Game.SectorGrid", _ => fakeGrid);
                    Ioc.Resolve<ICommand>("Commands.CheckSectorCollisions", ship1).Execute();
                })).Execute();
            Assert.Single(checkedPairs);
            Assert.Equal((1, 3), checkedPairs[0]);
        }
    }
}
