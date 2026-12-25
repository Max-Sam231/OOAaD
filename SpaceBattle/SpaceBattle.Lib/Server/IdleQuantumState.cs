using App;

namespace SpaceBattle.Lib
{
    public sealed class IdleQuantumState : IGameQuantumState
    {
        private readonly GameQuantumState _context;

        internal IdleQuantumState(GameQuantumState context)
        {
            _context = context;
        }

        public bool IsIdle => true;

        public bool IsDetached => false;

        public IGameQuantumState Start()
        {
            _context.ResetCounter();

            return _context.Attached;
        }

        public IGameQuantumState MarkIdle()
        {
            return this;
        }

        public IGameQuantumState Detach()
        {
            return _context.DetachedFromIdle;
        }

        public IGameQuantumState Reattach()
        {
            return this;
        }

        public bool CanContinue()
        {
            return false;
        }

        public void ExecuteQuantum(ICommand game, IGameScheduler scheduler, ICommand turn)
        {
            _context.RunQuantum(game, scheduler, turn);
        }

        public void ScheduleIfActive(IGameScheduler scheduler, ICommand turn)
        {
        }
    }
}
