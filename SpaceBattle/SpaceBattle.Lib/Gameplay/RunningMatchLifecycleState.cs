namespace SpaceBattle.Lib
{
    public sealed class RunningMatchLifecycleState : IMatchLifecycleState
    {
        private readonly IMatchLifecycleState _finished;

        public RunningMatchLifecycleState(IMatchLifecycleState finished)
        {
            ArgumentNullException.ThrowIfNull(finished);

            _finished = finished;
        }

        public bool IsGameOver => false;

        public IMatchLifecycleState Next()
        {
            return _finished;
        }

        public void RunWhenActive(Action action)
        {
            ArgumentNullException.ThrowIfNull(action);

            action();
        }
    }
}
