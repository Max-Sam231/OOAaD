using System.Collections.Concurrent;
using App;

namespace SpaceBattle.Lib
{
    public class ServerThreadLoopCommand : ICommand
    {
        private readonly ServerThreadState _state;
        private readonly IThreadLoopState _initialState;

        public ServerThreadLoopCommand(BlockingCollection<ICommand> inbox, IGameScheduler scheduler, ServerThreadState state)
        {
            ArgumentNullException.ThrowIfNull(inbox);
            ArgumentNullException.ThrowIfNull(scheduler);
            ArgumentNullException.ThrowIfNull(state);

            _state = state;
            _initialState = ThreadLoopStateFactory.Create(inbox, scheduler, state);
        }

        public void Execute()
        {
            IThreadLoopState? current = _initialState;
            while (current != null && _state.CanContinue)
            {
                current = current.Next();
            }
        }
    }
}
