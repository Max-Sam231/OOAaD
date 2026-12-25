using App;

namespace SpaceBattle.Lib
{
    public sealed class DetachedQuantumState : IGameQuantumState
    {
        private readonly GameQuantumState _context;
        private readonly IGameQuantumState _restoreState;

        internal DetachedQuantumState(GameQuantumState context, IGameQuantumState restoreState)
        {
            _context = context;
            _restoreState = restoreState;
        }

        public bool IsIdle => _restoreState.IsIdle;

        public bool IsDetached => true;

        public IGameQuantumState Start()
        {
            _context.ResetCounter();

            return _context.DetachedFromAttached;
        }

        public IGameQuantumState MarkIdle()
        {
            return _context.DetachedFromIdle;
        }

        public IGameQuantumState Detach()
        {
            return this;
        }

        public IGameQuantumState Reattach()
        {
            return _restoreState;
        }

        public bool CanContinue()
        {
            return false;
        }

        public void ExecuteQuantum(ICommand game, IGameScheduler scheduler, ICommand turn)
        {
        }

        public void ScheduleIfActive(IGameScheduler scheduler, ICommand turn)
        {
        }
    }
}
