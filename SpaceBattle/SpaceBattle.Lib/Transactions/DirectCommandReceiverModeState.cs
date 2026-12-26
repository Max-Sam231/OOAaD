using App;

namespace SpaceBattle.Lib
{
    internal sealed class DirectCommandReceiverModeState : ICommandReceiverModeState
    {
        private readonly ICommandReceiver _inner;

        public DirectCommandReceiverModeState(ICommandReceiver inner)
        {
            _inner = inner;
        }

        public void Receive(ICommand command)
        {
            _inner.Receive(command);
        }

        public ICommandReceiverModeState Begin() =>
            TransactionModeStateFactory.CreateActiveReceiver(this);

        public ICommandReceiverModeState Commit() =>
            throw new InvalidOperationException("No command receiver transaction is open.");

        public ICommandReceiverModeState Rollback() =>
            throw new InvalidOperationException("No command receiver transaction is open.");

        public void AbsorbCommitted(List<ICommand> frame)
        {
            foreach (var command in frame)
            {
                _inner.Receive(command);
            }
        }
    }
}
