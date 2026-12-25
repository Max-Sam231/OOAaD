using App;

namespace SpaceBattle.Lib
{
    public sealed class AttachedQuantumState : IGameQuantumState
    {
        private readonly GameQuantumState _context;

        internal AttachedQuantumState(GameQuantumState context)
        {
            _context = context;
        }

        public bool IsIdle => false;

        public bool IsDetached => false;

        public IGameQuantumState Start()
        {
            _context.ResetCounter();

            return this;
        }

        public IGameQuantumState MarkIdle()
        {
            return _context.Idle;
        }

        public IGameQuantumState Detach()
        {
            return _context.DetachedFromAttached;
        }

        public IGameQuantumState Reattach()
        {
            return this;
        }

        public bool CanContinue()
        {
            return _context.TryConsumeCommand();
        }

        public void ExecuteQuantum(ICommand game, IGameScheduler scheduler, ICommand turn)
        {
            _context.RunQuantum(game, scheduler, turn);
        }

        public void ScheduleIfActive(IGameScheduler scheduler, ICommand turn)
        {
            scheduler.MakeReady(turn);
        }
    }
}
