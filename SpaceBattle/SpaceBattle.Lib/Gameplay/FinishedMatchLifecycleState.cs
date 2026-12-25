namespace SpaceBattle.Lib
{
    public sealed class FinishedMatchLifecycleState : IMatchLifecycleState
    {
        public bool IsGameOver => true;

        public IMatchLifecycleState Next()
        {
            return this;
        }

        public void RunWhenActive(Action action)
        {
            ArgumentNullException.ThrowIfNull(action);
        }
    }
}
