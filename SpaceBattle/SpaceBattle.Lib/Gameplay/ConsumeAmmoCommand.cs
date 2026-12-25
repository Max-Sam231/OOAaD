using App;

namespace SpaceBattle.Lib
{
    public sealed class ConsumeAmmoCommand : ICommand
    {
        private readonly IAmmoConsumingObject _target;

        public ConsumeAmmoCommand(IAmmoConsumingObject target)
        {
            ArgumentNullException.ThrowIfNull(target);

            _target = target;
        }

        public void Execute()
        {
            _target.Ammo -= 1;
        }
    }
}
