using App;

namespace SpaceBattle.Lib
{
    internal interface ICommandReceiverModeState
    {
        void Receive(ICommand command);

        ICommandReceiverModeState Begin();

        void Commit();

        void Rollback();

        void MergeFrom(List<ICommand> commands);
    }
}
