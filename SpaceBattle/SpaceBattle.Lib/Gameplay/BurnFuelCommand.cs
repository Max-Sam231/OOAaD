using App;

namespace SpaceBattle.Lib
{
    public sealed class BurnFuelCommand : ICommand
    {
        private readonly IFuelBurningObject _target;

        public BurnFuelCommand(IFuelBurningObject target)
        {
            ArgumentNullException.ThrowIfNull(target);

            _target = target;
        }

        public void Execute()
        {
            _target.Fuel -= _target.FuelConsumption;
        }
    }
}
