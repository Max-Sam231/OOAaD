using App;

namespace SpaceBattle.Lib
{
    public sealed class TransactionalCommandReceiver : ICommandReceiver, ITransactionParticipant
    {
        private ICommandReceiverModeState _state;

        public TransactionalCommandReceiver(ICommandReceiver inner)
        {
            ArgumentNullException.ThrowIfNull(inner);

            _state = TransactionModeStateFactory.CreateDirectCommandReceiverState(inner, SetState);
        }

        public void Receive(ICommand command)
        {
            ArgumentNullException.ThrowIfNull(command);

            _state.Receive(command);
        }

        public void Begin()
        {
            _state = _state.Begin();
        }

        public void Commit()
        {
            _state.Commit();
        }

        public void Rollback()
        {
            _state.Rollback();
        }

        private void SetState(ICommandReceiverModeState state)
        {
            _state = state;
        }
    }
}
