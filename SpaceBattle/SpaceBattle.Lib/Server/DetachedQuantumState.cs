using App;

namespace SpaceBattle.Lib
{
    internal sealed class DetachedQuantumState : IGameQuantumState
    {
        public bool IsIdle => false;

        public bool IsDetached => true;

        public IGameQuantumState OnStart() => this;

        public IGameQuantumState OnMarkIdle() => this;

        public IGameQuantumState OnDetach() => this;

        public IGameQuantumState OnReattach() => GameQuantumStateFactory.Attached;

        public bool CanContinue(ref int executed, int commandLimit) => false;

        public void ExecuteQuantum(ICommand game, GameQuantumState owner, IGameScheduler scheduler, ICommand turn)
        {
        }

        public void RescheduleIfReady(IGameScheduler scheduler, ICommand turn)
        {
        }
    }
}
