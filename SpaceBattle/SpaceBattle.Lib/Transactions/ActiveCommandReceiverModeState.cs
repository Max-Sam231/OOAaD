using App;

namespace SpaceBattle.Lib
{
    internal sealed class ActiveCommandReceiverModeState : ICommandReceiverModeState
    {
        private readonly ICommandReceiverModeState _parent;
        private readonly Action<ICommandReceiverModeState> _setState;
        private readonly List<ICommand> _commands = new List<ICommand>();

        public ActiveCommandReceiverModeState(
            ICommandReceiverModeState parent,
            Action<ICommandReceiverModeState> setState)
        {
            _parent = parent;
            _setState = setState;
        }

        public void Receive(ICommand command)
        {
            _commands.Add(command);
        }

        public ICommandReceiverModeState Begin()
        {
            return TransactionModeStateFactory.CreateActiveCommandReceiverState(this, _setState);
        }

        public void Commit()
        {
            _setState(_parent);
            _parent.MergeFrom(_commands);
        }

        public void Rollback()
        {
            _setState(_parent);
        }

        public void MergeFrom(List<ICommand> commands)
        {
            _commands.AddRange(commands);
        }
    }
}
