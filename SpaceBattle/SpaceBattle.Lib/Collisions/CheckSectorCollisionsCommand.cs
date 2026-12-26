using App;

namespace SpaceBattle.Lib
{
    public sealed class CheckSectorCollisionsCommand : ICommand
    {
        private readonly ISectorTrackingObject _target;

        public CheckSectorCollisionsCommand(ISectorTrackingObject target)
        {
            ArgumentNullException.ThrowIfNull(target);

            _target = target;
        }

        public void Execute()
        {
            var grid = Ioc.Resolve<ISectorGrid>("Game.SectorGrid");
            var selfId = _target.ObjectId;
            var activeNeighbors = grid.GetNeighborIds(selfId)
                .TakeWhile(_ => grid.Contains(selfId))
                .Where(grid.Contains);

            foreach (var neighborId in activeNeighbors)
            {
                Ioc.Resolve<ICommand>("Commands.CheckPairCollision", selfId, neighborId).Execute();
            }
        }
    }
}
