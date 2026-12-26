using App;

namespace SpaceBattle.Lib
{
    internal interface ICommandReceiverModeState
    {
        void Receive(ICommand command);

        ICommandReceiverModeState Begin();

        ICommandReceiverModeState Commit();

        ICommandReceiverModeState Rollback();

        void AbsorbCommitted(List<ICommand> frame);
    }
}
