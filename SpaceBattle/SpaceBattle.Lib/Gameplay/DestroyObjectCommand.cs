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
            Ioc.Resolve<IObjectDestructionState>("Game.Object.DestructionState", _target.IsAlive).Destroy(_target);
        }
    }
}
