using App;

namespace SpaceBattle.Lib
{
    public sealed class TransactionalCommandReceiver : ICommandReceiver, ITransactionParticipant
    {
        private ICommandReceiverModeState _mode;

        public TransactionalCommandReceiver(ICommandReceiver inner)
        {
            ArgumentNullException.ThrowIfNull(inner);

            _mode = TransactionModeStateFactory.CreateDirectReceiver(inner);
        }

        public void Receive(ICommand command)
        {
            ArgumentNullException.ThrowIfNull(command);

            _mode.Receive(command);
        }

        public void Begin()
        {
            _mode = _mode.Begin();
        }

        public void Commit()
        {
            _mode = _mode.Commit();
        }

        public void Rollback()
        {
            _mode = _mode.Rollback();
        }
    }
}
