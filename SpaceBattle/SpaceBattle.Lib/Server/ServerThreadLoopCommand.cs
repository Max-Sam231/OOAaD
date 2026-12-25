using System.Collections.Concurrent;
using App;

namespace SpaceBattle.Lib
{
    public class ServerThreadLoopCommand : ICommand
    {
        private readonly ServerThreadState _state;
        private IThreadLoopState _loopState;

        public ServerThreadLoopCommand(BlockingCollection<ICommand> inbox, IGameScheduler scheduler, ServerThreadState state)
        {
            ArgumentNullException.ThrowIfNull(inbox);
            ArgumentNullException.ThrowIfNull(scheduler);
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _loopState = ThreadLoopStateFactory.Create(inbox, scheduler, _state);
        }

        public void Execute()
        {
            while (_state.CanContinue)
            {
                ICommand command;
                try
                {
                    var current = _loopState;
                    _loopState = current.Advance();
                    command = current.Next();
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                try
                {
                    command.Execute();
                }
                catch (Exception exception)
                {
                    Ioc.Resolve<ICommand>("Exception.Handle", command, exception).Execute();
                }
            }
        }
    }
}
