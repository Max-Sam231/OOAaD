using App;

namespace SpaceBattle.Lib
{
    public interface IGameQuantumState
    {
        bool IsIdle { get; }

        bool IsDetached { get; }

        IGameQuantumState Start();

        IGameQuantumState MarkIdle();

        IGameQuantumState Detach();

        IGameQuantumState Reattach();

        bool CanContinue();

        void ExecuteQuantum(ICommand game, IGameScheduler scheduler, ICommand turn);

        void ScheduleIfActive(IGameScheduler scheduler, ICommand turn);
    }
}
