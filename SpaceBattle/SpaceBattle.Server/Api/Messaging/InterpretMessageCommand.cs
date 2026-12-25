using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public sealed class InterpretMessageCommand : ICommand
    {
        private static readonly Dictionary<bool, Action<CommandDescription>> StepActions = new()
        {
            [false] = static _ => { },
            [true] = ExecuteValidatedStep,
        };

        private readonly CommandDescription _description;

        public InterpretMessageCommand(CommandDescription description)
        {
            ArgumentNullException.ThrowIfNull(description);

            _description = description;
        }

        public void Execute()
        {
            var isValid = Ioc.Resolve<bool>("Game.Step.Validate", _description);
            StepActions[isValid](_description);
        }

        private static void ExecuteValidatedStep(CommandDescription description)
        {
            Ioc.Resolve<ICommand>("Game.Message.Command", description).Execute();
            Ioc.Resolve<ICommand>("Game.Step.Advance").Execute();
            Ioc.Resolve<ICommand>("Game.State.Broadcast", description.GameId).Execute();
        }
    }
}
