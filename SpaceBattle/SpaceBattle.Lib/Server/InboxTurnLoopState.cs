using System.Collections.Concurrent;
using App;

namespace SpaceBattle.Lib
{
    internal sealed class InboxTurnLoopState : IThreadLoopState
    {
        private readonly BlockingCollection<ICommand> _inbox;
        private readonly IGameScheduler _scheduler;
        private readonly ServerThreadState _state;
        private IThreadLoopState _next = null!;

        public InboxTurnLoopState(
            BlockingCollection<ICommand> inbox,
            IGameScheduler scheduler,
            ServerThreadState state)
        {
            _inbox = inbox;
            _scheduler = scheduler;
            _state = state;
        }

        internal void SetNext(IThreadLoopState next)
        {
            _next = next;
        }

        public IThreadLoopState? Next()
        {
            if (_inbox.TryTake(out var message))
            {
                ThreadLoopStateFactory.ExecuteSafe(message);
                return _next;
            }

            if (_scheduler.TryTakeReady(out var game))
            {
                ThreadLoopStateFactory.ExecuteSafe(game);
                return _next;
            }

            return ThreadLoopStateFactory.TakeBlocking(_inbox, _state, _next);
        }
    }
}
