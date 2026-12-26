using App;
using App.Scopes;
using SpaceBattle.Lib;

namespace SpaceBattle.Test
{
    public class FuelCommandsTests : IDisposable
    {
        public FuelCommandsTests()
        {
            new InitCommand().Execute();
            var root = Ioc.Resolve<object>("IoC.Scope.Current");
            var scope = Ioc.Resolve<object>("IoC.Scope.Create", root);
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", scope).Execute();

            new RegisterIoCDependencyAdapterFactory().Execute();
            new RegisterIoCDependencyCommandFactory().Execute();
            new RegisterIoCDependencyAdapter(typeof(IMovingObject)).Execute();
            new RegisterIoCDependencyMoveCommand().Execute();
            new RegisterIoCDependencyMacroCommand().Execute();
            new RegisterIoCDependencyFuelCommands().Execute();
            new RegisterIoCDependencyTransactions().Execute();
        }

        public void Dispose()
        {
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

        [Fact]
        public void Constructors_WithNullTarget_ThrowArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new CheckFuelCommand(null!));
            Assert.Throws<ArgumentNullException>(() => new BurnFuelCommand(null!));
        }

        [Fact]
        public void CheckFuelAndBurnFuel_HandleGreaterEqualAndLess()
        {
            var ship = new Dictionary<string, object>
            {
                ["Fuel"] = 10,
                ["FuelConsumption"] = 4,
            };

            Ioc.Resolve<ICommand>("Commands.CheckFuel", ship).Execute();
            Ioc.Resolve<ICommand>("Commands.BurnFuel", ship).Execute();
            Assert.Equal(6, (int)ship["Fuel"]);

            ship["Fuel"] = 4;
            Ioc.Resolve<ICommand>("Commands.CheckFuel", ship).Execute();
            Ioc.Resolve<ICommand>("Commands.BurnFuel", ship).Execute();
            Assert.Equal(0, (int)ship["Fuel"]);

            Assert.Throws<InvalidOperationException>(() => Ioc.Resolve<ICommand>("Commands.CheckFuel", ship).Execute());
        }

        [Fact]
        public void MacroFuelMove_RollsBackFuelAndPositionOnFailure()
        {
            var raw = new Dictionary<string, object>
            {
                ["Position"] = new Vector(1, 2),
                ["Angle"] = new Angle(0, 8),
                ["Speed"] = 3,
                ["Fuel"] = 5,
                ["FuelConsumption"] = 2,
            };
            var item = Ioc.Resolve<IDictionary<string, object>>("Game.Item.Create", raw);

            var failingMacro = Ioc.Resolve<ICommand>(
                "Commands.InTransaction",
                Ioc.Resolve<ICommand>(
                    "Commands.Macro",
                    new List<ICommand>
                    {
                        Ioc.Resolve<ICommand>("Commands.CheckFuel", item),
                        Ioc.Resolve<ICommand>("Commands.BurnFuel", item),
                        Ioc.Resolve<ICommand>("Commands.Move", item),
                        new DelegatingCommand(() => throw new InvalidOperationException("post-move-boom")),
                    }));

            Assert.Throws<InvalidOperationException>(() => failingMacro.Execute());
            Assert.Equal(5, (int)item["Fuel"]);
            Assert.Equal(new Vector(1, 2), (Vector)item["Position"]);

            var okMacro = Ioc.Resolve<ICommand>(
                "Commands.InTransaction",
                Ioc.Resolve<ICommand>(
                    "Commands.Macro",
                    new List<ICommand>
                    {
                        Ioc.Resolve<ICommand>("Commands.CheckFuel", item),
                        Ioc.Resolve<ICommand>("Commands.BurnFuel", item),
                        Ioc.Resolve<ICommand>("Commands.Move", item),
                    }));

            okMacro.Execute();
            Assert.Equal(3, (int)item["Fuel"]);
            Assert.Equal(new Vector(4, 2), (Vector)item["Position"]);
        }
    }
}
