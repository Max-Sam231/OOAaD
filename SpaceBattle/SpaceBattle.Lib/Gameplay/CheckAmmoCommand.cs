using App;

namespace SpaceBattle.Lib
{
    public sealed class CheckAmmoCommand : ICommand
    {
        private readonly IAmmoConsumingObject _target;

        public CheckAmmoCommand(IAmmoConsumingObject target)
        {
            ArgumentNullException.ThrowIfNull(target);

            _target = target;
        }

        public void Execute()
        {
            if (_target.Ammo <= 0)
            {
                throw new InvalidOperationException("Not enough ammo.");
            }
        }
    }
}
