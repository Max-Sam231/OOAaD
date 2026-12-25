using App;

namespace SpaceBattle.Lib
{
    public sealed class SpawnEntityCommand : ICommand
    {
        private readonly IEntitySpawningObject _spawner;

        public SpawnEntityCommand(IEntitySpawningObject spawner)
        {
            ArgumentNullException.ThrowIfNull(spawner);

            _spawner = spawner;
        }

        public void Execute()
        {
            var offset = Ioc.Resolve<int>("Game.Combat.SpawnOffset");
            double radians = _spawner.Angle;
            var delta = new Vector(
                (int)Math.Round(offset * Math.Cos(radians), MidpointRounding.AwayFromZero),
                (int)Math.Round(offset * Math.Sin(radians), MidpointRounding.AwayFromZero));
            var spawnPosition = _spawner.Position + delta;

            var entityId = Ioc.Resolve<int>(
                "Game.Entity.Create",
                _spawner.ProjectileType,
                _spawner.OwnerId,
                spawnPosition,
                _spawner.Angle,
                _spawner.ProjectileSpeed);

            Ioc.Resolve<ICommand>("Game.Entity.Launch", entityId).Execute();
        }
    }
}
