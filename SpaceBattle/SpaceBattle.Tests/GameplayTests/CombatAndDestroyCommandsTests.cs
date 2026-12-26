using App;
using App.Scopes;
using SpaceBattle.Lib;
using SpaceBattle.Server;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Test
{
    public class CombatAndDestroyCommandsTests : IDisposable
    {
        private readonly object _scope;
        private readonly Queue<ICommand> _queue = new Queue<ICommand>();

        public CombatAndDestroyCommandsTests()
        {
            new InitCommand().Execute();
            var root = Ioc.Resolve<object>("IoC.Scope.Current");
            _scope = Ioc.Resolve<object>("IoC.Scope.Create", root);
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", _scope).Execute();

            var receiver = new QueueReceiver(_queue);
            var rawRepo = new EnumerableGameObjectRepository();
            var activeActions = new ActiveActionRegistry();

            new RegisterIoCDependencyAdapterFactory().Execute();
            new RegisterIoCDependencyCommandFactory().Execute();
            new RegisterIoCDependencySnapshotCodecs().Execute();
            new RegisterIoCDependencyAdapter(typeof(IMovingObject)).Execute();
            new RegisterIoCDependencyMoveCommand().Execute();
            new RegisterIoCDependencyCommandInjectable().Execute();
            new RegisterIoCDependencyMacroCommand().Execute();
            new RegisterIoCDependencyCollisionMatrix(new CollisionMatrix(new HashSet<(int, int, int, int)> { (0, 0, 0, 0) })).Execute();
            new RegisterIoCDependencySectorCollisions().Execute();
            new RegisterIoCDependencyCollisionOutcomes().Execute();
            new RegisterIoCDependencyCombatCommands().Execute();
            new RegisterIoCDependencyTransactions(rawRepo, receiver).Execute();
            new RegisterIoCDependencyGameState("g-combat", new[] { "p1", "p2" }, false, null).Execute();
            new RegisterIoCDependencyGameControlCommands().Execute();

            Register("Commands.Empty", _ => new DelegatingCommand(() => { }));
            Register("Game.Actions.Registry", _ => activeActions);
            Register("Game.Victory.TargetType", _ => "Ship");
            Register("Game.Entity.Template.Resolve", args =>
            {
                var type = (string)args[0];
                if (string.Equals(type, "Mine", StringComparison.Ordinal))
                {
                    return new Dictionary<string, object>
                    {
                        ["Speed"] = 0,
                        ["IsAlive"] = true,
                        ["TickAction"] = "Commands.Empty",
                    };
                }

                return new Dictionary<string, object>();
            });
            Register("Game.Item.Owner", args =>
                ((IDictionary<string, object>)args[0]).TryGetValue("OwnerId", out var raw) && raw is string s ? s : string.Empty);
        }

        public void Dispose()
        {
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }

        private void DrainQueue(int maxSteps = 10)
        {
            var steps = 0;
            while (_queue.Count > 0 && steps < maxSteps)
            {
                steps++;
                _queue.Dequeue().Execute();
            }
        }

        private sealed class QueueReceiver : ICommandReceiver
        {
            private readonly Queue<ICommand> _target;

            public QueueReceiver(Queue<ICommand> target)
            {
                _target = target;
            }

            public void Receive(ICommand command)
            {
                _target.Enqueue(command);
            }
        }

        [Fact]
        public void ConstructorsAndEntityIdGenerator_ValidateArgumentsAndMonotonicity()
        {
            Assert.Throws<ArgumentNullException>(() => new CheckAmmoCommand(null!));
            Assert.Throws<ArgumentNullException>(() => new ConsumeAmmoCommand(null!));
            Assert.Throws<ArgumentNullException>(() => new SpawnEntityCommand(null!));
            Assert.Throws<ArgumentNullException>(() => new DestroyObjectCommand(null!));
            Assert.Throws<ArgumentOutOfRangeException>(() => new EntityIdGenerator(0));
            Assert.ThrowsAny<ArgumentException>(() => EntitySpawnFactory.Create(" ", "p1", new Vector(0, 0), new Angle(0, 8), 1));
            Assert.Throws<ArgumentNullException>(() => EntitySpawnFactory.Create("Torpedo", null!, new Vector(0, 0), new Angle(0, 8), 1));
            Assert.Throws<ArgumentNullException>(() => EntitySpawnFactory.Create("Torpedo", "p1", null!, new Angle(0, 8), 1));

            var gen = new EntityIdGenerator();
            Assert.Equal(1, gen.PeekNextId());
            Assert.Equal(1, gen.NextId());
            gen.SyncMinNextId(10);
            gen.SyncMinNextId(5);
            Assert.Equal(10, gen.PeekNextId());
            Assert.Equal(10, gen.NextId());
        }

        [Fact]
        public void BoolCodec_RoundTripsBooleanValues()
        {
            var codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs");
            Assert.True(codecs.TryWrite(true, out var writtenTrue));
            Assert.Equal(true, codecs.Read(writtenTrue));
            Assert.True(codecs.TryWrite(false, out var writtenFalse));
            Assert.Equal(false, codecs.Read(writtenFalse));
        }

        [Fact]
        public void CheckAmmoConsumeAmmoAndShootRollback_LeaveZeroPhantomEntities()
        {
            var spawner = Ioc.Resolve<IDictionary<string, object>>(
                "Game.Item.Create",
                new Dictionary<string, object>
                {
                    ["ObjectId"] = 1,
                    ["ObjectType"] = "Ship",
                    ["OwnerId"] = "p1",
                    ["Position"] = new Vector(0, 0),
                    ["Angle"] = new Angle(0, 8),
                    ["Speed"] = 0,
                    ["Ammo"] = 1,
                    ["ProjectileType"] = "Torpedo",
                    ["ProjectileSpeed"] = 5,
                    ["IsAlive"] = true,
                });
            Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable").Set(1, spawner);
            Ioc.Resolve<ICommand>("Game.State.Reindex", 2).Execute();

            var failingShoot = Ioc.Resolve<ICommand>(
                "Commands.InTransaction",
                Ioc.Resolve<ICommand>(
                    "Commands.Macro",
                    new List<ICommand>
                    {
                        Ioc.Resolve<ICommand>("Commands.CheckAmmo", spawner),
                        Ioc.Resolve<ICommand>("Commands.ConsumeAmmo", spawner),
                        Ioc.Resolve<ICommand>("Commands.SpawnEntity", spawner),
                        new DelegatingCommand(() => throw new InvalidOperationException("shoot-fail")),
                    }));

            Assert.Throws<InvalidOperationException>(() => failingShoot.Execute());
            Assert.Equal(1, (int)spawner["Ammo"]);
            Assert.Empty(_queue);
            Assert.Single(((IGameObjectIdSource)Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly")).Ids);

            var okShoot = Ioc.Resolve<ICommand>(
                "Commands.InTransaction",
                Ioc.Resolve<ICommand>(
                    "Commands.Macro",
                    new List<ICommand>
                    {
                        Ioc.Resolve<ICommand>("Commands.CheckAmmo", spawner),
                        Ioc.Resolve<ICommand>("Commands.ConsumeAmmo", spawner),
                        Ioc.Resolve<ICommand>("Commands.SpawnEntity", spawner),
                    }));

            okShoot.Execute();
            Assert.Equal(0, (int)spawner["Ammo"]);
            Assert.Single(_queue);
            Assert.Throws<InvalidOperationException>(() => Ioc.Resolve<ICommand>("Commands.CheckAmmo", spawner).Execute());

            DrainQueue(3);
            var repo = Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly");
            var spawnedId = ((IGameObjectIdSource)repo).Ids.Single(id => id != 1);
            var spawned = repo.Get(spawnedId);
            Assert.True(((Vector)spawned["Position"])[0] > 3);
        }

        [Fact]
        public void EntitySpawnFactory_HandlesMineSpawnCollisionPreRemovedRepeaterAndRepeaterException()
        {
            var repo = Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable");
            var readRepo = Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly");
            var grid = Ioc.Resolve<ISectorGrid>("Game.SectorGrid");
            var activeActions = Ioc.Resolve<IActiveActionTracking>("Game.Actions.Registry");

            var mineId = EntitySpawnFactory.Create("Mine", "p1", new Vector(10, 0), new Angle(0, 8), 99);
            var mineItem = readRepo.Get(mineId);
            Assert.Equal(0, (int)mineItem["Speed"]);
            Assert.True((bool)mineItem["IsAlive"]);
            Ioc.Resolve<ICommand>("Game.Entity.Launch", mineId).Execute();
            DrainQueue(3);
            Assert.True(grid.Contains(mineId));
            Assert.Empty(_queue);
            Assert.Empty(activeActions.Active);

            var blockerId = EntitySpawnFactory.Create("Torpedo", "p2", new Vector(30, 0), new Angle(0, 8), 0);
            grid.UpdateObject(blockerId, new Vector(30, 0));
            var collidingId = EntitySpawnFactory.Create("Torpedo", "p1", new Vector(30, 0), new Angle(0, 8), 0);
            Ioc.Resolve<ICommand>("Game.Entity.Launch", collidingId).Execute();
            DrainQueue(3);
            Assert.False(grid.Contains(collidingId));
            Assert.False(grid.Contains(blockerId));

            var dieAfterMoveId = EntitySpawnFactory.Create("Torpedo", "p1", new Vector(50, 0), new Angle(0, 8), 1);
            Ioc.Resolve<ICommand>("Game.Entity.Launch", dieAfterMoveId).Execute();
            DrainQueue(1);
            Assert.Single(activeActions.Active);
            grid.RemoveObject(dieAfterMoveId);
            DrainQueue(1);
            Assert.Empty(activeActions.Active);

            var dieDuringTickId = EntitySpawnFactory.Create("Torpedo", "p1", new Vector(70, 0), new Angle(0, 8), 1);
            readRepo.Get(dieDuringTickId)["TickAction"] = "Commands.Test.DieDuringTick";
            Register("Commands.Test.DieDuringTick", args => new DelegatingCommand(() =>
                Ioc.Resolve<ICommand>("Commands.Destroy", args[0]).Execute()));
            Ioc.Resolve<ICommand>("Game.Entity.Launch", dieDuringTickId).Execute();
            DrainQueue(3);
            Assert.Empty(activeActions.Active);

            var failTickId = EntitySpawnFactory.Create("Torpedo", "p1", new Vector(90, 0), new Angle(0, 8), 1);
            readRepo.Get(failTickId)["TickAction"] = "Commands.Test.FailTick";
            Register("Commands.Test.FailTick", _ => throw new InvalidOperationException("tick-boom"));
            Ioc.Resolve<ICommand>("Game.Entity.Launch", failTickId).Execute();
            DrainQueue(1);
            Assert.Throws<InvalidOperationException>(() => _queue.Dequeue().Execute());
            Assert.Empty(activeActions.Active);

            var headlessScope = Ioc.Resolve<object>("IoC.Scope.Create", _scope);
            new InSeparateScopeCommand(
                headlessScope,
                new DelegatingCommand(() =>
                {
                    var localRepo = new EnumerableGameObjectRepository();
                    var localQueue = new Queue<ICommand>();
                    new RegisterIoCDependencySnapshotCodecs().Execute();
                    new RegisterIoCDependencyCombatCommands().Execute();
                    new RegisterIoCDependencyTransactions(localRepo, new QueueReceiver(localQueue)).Execute();
                    new RegisterIoCDependencyGameState().Execute();
                    Register("Commands.Empty", _ => new DelegatingCommand(() => { }));
                    Register("Game.Entity.Template.Resolve", _ => new Dictionary<string, object>());
                    new RegisterIoCDependencyAdapterFactory().Execute();
                    new RegisterIoCDependencyCommandFactory().Execute();
                    new RegisterIoCDependencyAdapter(typeof(IMovingObject)).Execute();
                    new RegisterIoCDependencyMoveCommand().Execute();
                    new RegisterIoCDependencyCommandInjectable().Execute();
                    new RegisterIoCDependencyMacroCommand().Execute();
                    new RegisterIoCDependencyCollisionMatrix(new CollisionMatrix(new HashSet<(int, int, int, int)>())).Execute();
                    new RegisterIoCDependencySectorCollisions().Execute();
                    new RegisterIoCDependencyCollisionOutcomes().Execute();
                    Register("Game.Actions.Track", _ => throw new InvalidOperationException("track-boom"));
                    var failingTrackId = EntitySpawnFactory.Create("Torpedo", "p1", new Vector(0, 0), new Angle(0, 8), 1);
                    Ioc.Resolve<ICommand>("Game.Entity.Launch", failingTrackId).Execute();
                    Assert.Throws<InvalidOperationException>(() => localQueue.Dequeue().Execute());
                })).Execute();

            var noControlScope = Ioc.Resolve<object>("IoC.Scope.Create", Ioc.Resolve<object>("IoC.Scope.Parent"));
            new InSeparateScopeCommand(
                noControlScope,
                new DelegatingCommand(() =>
                {
                    var localRepo = new EnumerableGameObjectRepository();
                    var localQueue = new Queue<ICommand>();
                    new RegisterIoCDependencyAdapterFactory().Execute();
                    new RegisterIoCDependencyCommandFactory().Execute();
                    new RegisterIoCDependencySnapshotCodecs().Execute();
                    new RegisterIoCDependencyAdapter(typeof(IMovingObject)).Execute();
                    new RegisterIoCDependencyMoveCommand().Execute();
                    new RegisterIoCDependencyCommandInjectable().Execute();
                    new RegisterIoCDependencyMacroCommand().Execute();
                    new RegisterIoCDependencyCollisionMatrix(new CollisionMatrix(new HashSet<(int, int, int, int)>())).Execute();
                    new RegisterIoCDependencySectorCollisions().Execute();
                    new RegisterIoCDependencyCollisionOutcomes().Execute();
                    new RegisterIoCDependencyCombatCommands().Execute();
                    new RegisterIoCDependencyTransactions(localRepo, new QueueReceiver(localQueue)).Execute();
                    new RegisterIoCDependencyGameState().Execute();
                    Register("Commands.Empty", _ => new DelegatingCommand(() => { }));
                    Register("Game.Entity.Template.Resolve", _ => new Dictionary<string, object>());

                    var id = EntitySpawnFactory.Create("Torpedo", "p1", new Vector(0, 0), new Angle(0, 8), 1);
                    Ioc.Resolve<ICommand>("Game.Entity.Launch", id).Execute();
                    localQueue.Dequeue().Execute();
                    Ioc.Resolve<ISectorGrid>("Game.SectorGrid").RemoveObject(id);
                    localQueue.Dequeue().Execute();
                    Ioc.Resolve<ICommand>("Game.Actions.StopByObject", id).Execute();
                })).Execute();
        }

        [Fact]
        public void StartActionStopActionPropertiesSetAndDestroyObject_WorkEndToEnd()
        {
            Assert.Throws<ArgumentNullException>(() => new StartActionCommand(1, null!, new CommandArguments(new Dictionary<string, object>())));
            Assert.Throws<ArgumentNullException>(() => new StartActionCommand(1, new object(), null!));
            Assert.Throws<ArgumentNullException>(() => new StopActionCommand(1, null!));

            var item = Ioc.Resolve<IDictionary<string, object>>(
                "Game.Item.Create",
                new Dictionary<string, object>
                {
                    ["ObjectId"] = 42,
                    ["ObjectType"] = "Ship",
                    ["OwnerId"] = "p1",
                    ["Position"] = new Vector(0, 0),
                    ["Angle"] = new Angle(0, 8),
                    ["Speed"] = 1,
                    ["IsAlive"] = true,
                });
            Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable").Set(42, item);
            Ioc.Resolve<ISectorGrid>("Game.SectorGrid").UpdateObject(42, new Vector(0, 0));

            var ticks = 0;
            Register("Commands.Test.Tick", _ => new DelegatingCommand(() => ticks++));
            Register("Commands.Test.Boom", _ => throw new InvalidOperationException("action-boom"));

            Ioc.Resolve<ICommand>(
                "Commands.Actions.Start",
                item,
                new CommandArguments(new Dictionary<string, object>
                {
                    ["action"] = "Commands.Test.Tick",
                    ["property_key"] = "MoveAction",
                })).Execute();

            DrainQueue(2);
            Assert.Equal(2, ticks);

            Ioc.Resolve<ICommand>(
                "Commands.Actions.Stop",
                item,
                new CommandArguments(new Dictionary<string, object>
                {
                    ["property_key"] = "MoveAction",
                })).Execute();
            DrainQueue(2);
            Assert.Equal(2, ticks);

            Ioc.Resolve<ICommand>(
                "Commands.Actions.Start",
                item,
                new CommandArguments(new Dictionary<string, object>
                {
                    ["action"] = "Commands.Test.Tick",
                })).Execute();
            DrainQueue(1);
            Assert.Equal(3, ticks);

            Ioc.Resolve<ICommand>("Commands.Actions.Stop", item).Execute();
            DrainQueue(1);
            Assert.Equal(3, ticks);

            var activeActions = Ioc.Resolve<IActiveActionTracking>("Game.Actions.Registry");
            Ioc.Resolve<ICommand>(
                "Commands.Actions.Start",
                item,
                new CommandArguments(new Dictionary<string, object>
                {
                    ["action"] = "Commands.Test.Boom",
                })).Execute();
            Assert.Throws<InvalidOperationException>(() => _queue.Dequeue().Execute());
            Assert.Empty(activeActions.Active);

            Ioc.Resolve<ICommand>(
                "Commands.Properties.Set",
                item,
                new CommandArguments(new Dictionary<string, object>
                {
                    ["Speed"] = 7,
                    ["Custom"] = "ok",
                })).Execute();
            Assert.Equal(7, (int)item["Speed"]);
            Assert.Equal("ok", (string)item["Custom"]);

            Ioc.Resolve<ICommand>(
                "Commands.Actions.Start",
                item,
                new CommandArguments(new Dictionary<string, object>
                {
                    ["action"] = "Commands.Test.Tick",
                })).Execute();
            Assert.Single(activeActions.Active);

            Ioc.Resolve<ICommand>("Commands.Destroy", item).Execute();
            Assert.False((bool)item["IsAlive"]);
            Assert.Empty(activeActions.Active);
            Assert.False(Ioc.Resolve<ISectorGrid>("Game.SectorGrid").Contains(42));

            Ioc.Resolve<ICommand>("Commands.Destroy", item).Execute();
            Assert.False((bool)item["IsAlive"]);
        }
    }
}
