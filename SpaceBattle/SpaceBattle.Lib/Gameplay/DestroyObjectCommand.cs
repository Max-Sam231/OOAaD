using App;

namespace SpaceBattle.Lib
{
    public sealed class DestroyObjectCommand : ICommand
    {
        private readonly IDestroyingObject _target;

        public DestroyObjectCommand(IDestroyingObject target)
        {
            ArgumentNullException.ThrowIfNull(target);

            _target = target;
        }

        public void Execute()
        {
            if (!_target.IsAlive)
            {
                return;
            }

            _target.IsAlive = false;
            var objectId = _target.ObjectId;
            Ioc.Resolve<ICommand>("Game.Actions.StopByObject", objectId).Execute();
            Ioc.Resolve<ISectorGrid>("Game.SectorGrid").RemoveObject(objectId);
            Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable").Remove(objectId);
        }
    }
}
