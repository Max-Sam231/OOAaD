using App;

namespace SpaceBattle.Lib
{
    public sealed class CheckFuelCommand : ICommand
    {
        private readonly IFuelBurningObject _target;

        public CheckFuelCommand(IFuelBurningObject target)
        {
            ArgumentNullException.ThrowIfNull(target);

            _target = target;
        }

        public void Execute()
        {
            if (_target.Fuel < _target.FuelConsumption)
            {
                throw new InvalidOperationException("Not enough fuel.");
            }
        }
    }
}
