using System.Collections.Concurrent;
using App;

namespace SpaceBattle.Lib
{
    public sealed class InboxTurnLoopState : IThreadLoopState
    {
        private readonly BlockingCollection<ICommand> _inbox;
        private readonly IGameScheduler _scheduler;
        private readonly ServerThreadState _state;
        private readonly Dictionary<bool, Func<ICommand>> _readyStrategies;
        private readonly Dictionary<bool, Func<ICommand?, ICommand>> _inboxStrategies;
        private IThreadLoopState _next = null!;

        internal InboxTurnLoopState(
            BlockingCollection<ICommand> inbox,
            IGameScheduler scheduler,
            ServerThreadState state)
        {
            _inbox = inbox;
            _scheduler = scheduler;
            _state = state;
            _readyStrategies = new Dictionary<bool, Func<ICommand>>
            {
                [false] = () => _inbox.Take(_state.HardStopToken),
                [true] = TakeInboxOrReady,
            };
            _inboxStrategies = new Dictionary<bool, Func<ICommand?, ICommand>>
            {
                [true] = message => message!,
                [false] = _ => TakeReady(),
            };
        }

        internal void SetNext(IThreadLoopState next)
        {
            _next = next;
        }

        public ICommand Next()
        {
            return _readyStrategies[_scheduler.HasReady]();
        }

        public IThreadLoopState Advance()
        {
            return _next;
        }

        private ICommand TakeInboxOrReady()
        {
            var taken = _inbox.TryTake(out var message);

            return _inboxStrategies[taken](message);
        }

        private ICommand TakeReady()
        {
            _scheduler.TryTakeReady(out var game);

            return game!;
        }
    }
}
