using App;

namespace SpaceBattle.Server
{
    public class JournaledCommand : ICommand
    {
        private static readonly Dictionary<bool, Action<ICommand>> ExecutionHandlers =
            new Dictionary<bool, Action<ICommand>>
            {
                [false] = static _ => { },
                [true] = static command => command.Execute(),
            };

        private readonly ICommand _command;
        private readonly PendingCommandJournal _journal;
        private readonly string _id;

        public JournaledCommand(ICommand command, PendingCommandJournal journal, string id)
        {
            _command = command ?? throw new ArgumentNullException(nameof(command));
            _journal = journal ?? throw new ArgumentNullException(nameof(journal));
            _id = id ?? throw new ArgumentNullException(nameof(id));
        }

        public void Execute()
        {
            ExecutionHandlers[_journal.Remove(_id)](_command);
        }
    }
}
