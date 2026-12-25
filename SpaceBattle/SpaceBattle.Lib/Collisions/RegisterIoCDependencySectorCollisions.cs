using App;
using SpaceBattle.Lib;

[assembly: Dependency(typeof(ICollidingObject), "Velocity", typeof(VelocityFromAngleAndSpeedStrategy), "Resolve")]
[assembly: Dependency(typeof(ISectorTrackingObject), "Velocity", typeof(VelocityFromAngleAndSpeedStrategy), "Resolve")]

namespace SpaceBattle.Lib
{
    public sealed class RegisterIoCDependencySectorCollisions : ICommand
    {
        public void Execute()
        {
            new RegisterIoCDependencyAdapter(typeof(ICollidingObject)).Execute();
            new RegisterIoCDependencyAdapter(typeof(ISectorTrackingObject)).Execute();

            Register(
                "Commands.CheckCollision",
                args => new CheckCollisionCommand((ICollidingObject)args[0], (ICollidingObject)args[1]));
            Register(
                "Commands.CheckPairCollision",
                args =>
                {
                    var repository = Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly");
                    var wrapped1 = WrapColliding(repository.Get((int)args[0]));
                    var wrapped2 = WrapColliding(repository.Get((int)args[1]));
                    return Ioc.Resolve<ICommand>("Commands.CheckCollision", wrapped1, wrapped2);
                });
            Register(
                "Commands.UpdateSector",
                args => new UpdateSectorCommand(Ioc.Resolve<ISectorTrackingObject>("Adapters.ISectorTrackingObject", args)));
            Register(
                "Commands.CheckSectorCollisions",
                args => new CheckSectorCollisionsCommand(Ioc.Resolve<ISectorTrackingObject>("Adapters.ISectorTrackingObject", args)));
        }

        private static IdentifiedCollidingObject WrapColliding(IDictionary<string, object> item)
        {
            var tracked = Ioc.Resolve<ISectorTrackingObject>("Adapters.ISectorTrackingObject", item);
            var colliding = Ioc.Resolve<ICollidingObject>("Adapters.ICollidingObject", item);
            return new IdentifiedCollidingObject(tracked.ObjectId, tracked.ObjectType, colliding);
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
