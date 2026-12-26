using App;

namespace SpaceBattle.Lib
{
    public sealed class AliveObjectDestructionState : IObjectDestructionState
    {
        public void Destroy(IDestroyingObject target)
        {
            target.IsAlive = false;
            var objectId = target.ObjectId;
            Ioc.Resolve<ICommand>("Game.Actions.StopByObject", objectId).Execute();
            Ioc.Resolve<ISectorGrid>("Game.SectorGrid").RemoveObject(objectId);
            Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable").Remove(objectId);
        }
    }
}
