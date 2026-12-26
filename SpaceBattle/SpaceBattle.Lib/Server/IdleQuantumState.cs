using App;

namespace SpaceBattle.Lib
{
    internal sealed class IdleQuantumState : IGameQuantumState
    {
        public bool IsIdle => true;

        public bool IsDetached => false;

        public IGameQuantumState OnStart() => GameQuantumStateFactory.Attached;

        public IGameQuantumState OnMarkIdle() => this;

        public IGameQuantumState OnDetach() => GameQuantumStateFactory.Detached;

        public IGameQuantumState OnReattach() => this;

        public bool CanContinue(ref int executed, int commandLimit) => false;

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
        }
    }
}
