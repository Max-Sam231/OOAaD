using App;

namespace SpaceBattle.Lib
{
    public sealed class RegisterIoCDependencyFuelCommands : ICommand
    {
        public void Execute()
        {
            new RegisterIoCDependencyAdapter(typeof(IFuelBurningObject)).Execute();

            Register(
                "Commands.CheckFuel",
                args => new CheckFuelCommand(Ioc.Resolve<IFuelBurningObject>("Adapters.IFuelBurningObject", args)));
            Register(
                "Commands.BurnFuel",
                args => new BurnFuelCommand(Ioc.Resolve<IFuelBurningObject>("Adapters.IFuelBurningObject", args)));
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
