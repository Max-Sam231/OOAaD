using App;

namespace SpaceBattle.Lib
{
    internal sealed class DirectCommandReceiverModeState : ICommandReceiverModeState
    {
        private readonly ICommandReceiver _inner;
        private readonly Action<ICommandReceiverModeState> _setState;

        public DirectCommandReceiverModeState(
            ICommandReceiver inner,
            Action<ICommandReceiverModeState> setState)
        {
            _inner = inner;
            _setState = setState;
        }

        public void Receive(ICommand command)
        {
            _inner.Receive(command);
        }

        public ICommandReceiverModeState Begin()
        {
            return TransactionModeStateFactory.CreateActiveCommandReceiverState(this, _setState);
        }

        public void Commit()
        {
            throw new InvalidOperationException("No transaction is open.");
        }

        public void Rollback()
        {
            throw new InvalidOperationException("No transaction is open.");
        }

        public void MergeFrom(List<ICommand> commands)
        {
            foreach (var command in commands)
            {
                _inner.Receive(command);
            }
        }
    }
}
