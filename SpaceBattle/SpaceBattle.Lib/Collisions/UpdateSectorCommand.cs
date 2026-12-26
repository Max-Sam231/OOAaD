using App;

namespace SpaceBattle.Lib
{
    public sealed class UpdateSectorCommand : ICommand
    {
        private readonly ISectorTrackingObject _target;

        public UpdateSectorCommand(ISectorTrackingObject target)
        {
            ArgumentNullException.ThrowIfNull(target);

            _target = target;
        }

        public void Execute()
        {
            var grid = Ioc.Resolve<ISectorGrid>("Game.SectorGrid");
            grid.UpdateObject(_target.ObjectId, _target.Position);
        }
    }
}
