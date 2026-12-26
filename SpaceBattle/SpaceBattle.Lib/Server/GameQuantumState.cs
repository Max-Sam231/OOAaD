namespace SpaceBattle.Lib
{
    public class GameQuantumState
    {
        private readonly int _commandLimit;
        private int _executed;
        private IGameQuantumState _mode = GameQuantumStateFactory.Attached;

        public GameQuantumState(int commandLimit)
        {
            if (commandLimit <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(commandLimit));
            }

            _commandLimit = commandLimit;
        }

        public bool IsIdle => _mode.IsIdle;

        public bool IsDetached => _mode.IsDetached;

        public void Start()
        {
            _executed = 0;
            _mode = _mode.OnStart();
        }

        public void MarkIdle()
        {
            _mode = _mode.OnMarkIdle();
        }

        public void Detach()
        {
            _mode = _mode.OnDetach();
        }

        public void Reattach()
        {
            _mode = _mode.OnReattach();
        }

        public bool CanContinue()
        {
            return _mode.CanContinue(ref _executed, _commandLimit);
        }

        internal void ExecuteQuantum(App.ICommand game, IGameScheduler scheduler, App.ICommand turn)
        {
            _mode.ExecuteQuantum(game, this, scheduler, turn);
        }

        internal void RescheduleIfReady(IGameScheduler scheduler, App.ICommand turn)
        {
            _mode.RescheduleIfReady(scheduler, turn);
        }
    }
}
