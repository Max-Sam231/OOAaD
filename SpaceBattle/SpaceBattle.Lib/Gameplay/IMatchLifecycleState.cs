namespace SpaceBattle.Lib
{
    public interface IMatchLifecycleState
    {
        bool IsGameOver { get; }
        IMatchLifecycleState Next();
        void RunWhenActive(Action action);
    }
}
