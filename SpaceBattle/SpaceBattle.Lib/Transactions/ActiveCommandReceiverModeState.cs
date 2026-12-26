using App;

namespace SpaceBattle.Lib
{
    internal sealed class ActiveCommandReceiverModeState : ICommandReceiverModeState
    {
        private readonly ICommandReceiverModeState _parent;
        private readonly List<ICommand> _frame = new List<ICommand>();

        public ActiveCommandReceiverModeState(ICommandReceiverModeState parent)
        {
            _parent = parent;
        }

        public void Receive(ICommand command)
        {
            _frame.Add(command);
        }

        public ICommandReceiverModeState Begin() =>
            TransactionModeStateFactory.CreateActiveReceiver(this);

        public ICommandReceiverModeState Commit()
        {
            _parent.AbsorbCommitted(_frame);
            return _parent;
        }

        public ICommandReceiverModeState Rollback() => _parent;

        public void AbsorbCommitted(List<ICommand> frame)
        {
            _frame.AddRange(frame);
        }
    }
}
