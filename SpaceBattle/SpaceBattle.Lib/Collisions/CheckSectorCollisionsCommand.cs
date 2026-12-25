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
            var neighbors = grid.GetNeighborIds(selfId);

            for (var i = 0; i < neighbors.Count; i++)
            {
                if (!grid.Contains(selfId))
                {
                    break;
                }

                var neighborId = neighbors[i];
                if (!grid.Contains(neighborId))
                {
                    continue;
                }

                Ioc.Resolve<ICommand>("Commands.CheckPairCollision", selfId, neighborId).Execute();
            }
        }
    }
}
