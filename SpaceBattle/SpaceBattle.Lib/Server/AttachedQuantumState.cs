using App;

namespace SpaceBattle.Lib
{
    internal sealed class AttachedQuantumState : IGameQuantumState
    {
        public bool IsIdle => false;

        public bool IsDetached => false;

        public IGameQuantumState OnStart() => this;

        public IGameQuantumState OnMarkIdle() => GameQuantumStateFactory.Idle;

        public IGameQuantumState OnDetach() => GameQuantumStateFactory.Detached;

        public IGameQuantumState OnReattach() => this;

        public bool CanContinue(ref int executed, int commandLimit)
        {
            if (executed >= commandLimit)
            {
                return false;
            }

            executed++;
            return true;
        }

        public void ExecuteQuantum(ICommand game, GameQuantumState owner, IGameScheduler scheduler, ICommand turn)
        {
            owner.Start();
            try
            {
                game.Execute();
            }
            finally
            {
                owner.RescheduleIfReady(scheduler, turn);
            }
        }

        public void RescheduleIfReady(IGameScheduler scheduler, ICommand turn)
        {
            scheduler.MakeReady(turn);
        }
    }
}
