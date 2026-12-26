using App;

namespace SpaceBattle.Lib
{
    public interface IGameQuantumState
    {
        bool IsIdle { get; }

        bool IsDetached { get; }

        IGameQuantumState OnStart();

        IGameQuantumState OnMarkIdle();

        IGameQuantumState OnDetach();

        IGameQuantumState OnReattach();

        bool CanContinue(ref int executed, int commandLimit);

        void ExecuteQuantum(ICommand game, GameQuantumState owner, IGameScheduler scheduler, ICommand turn);

        void RescheduleIfReady(IGameScheduler scheduler, ICommand turn);
    }
}
