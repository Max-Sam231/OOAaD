using App;

namespace SpaceBattle.Lib
{
    public class GameQuantumState
    {
        private readonly int _commandLimit;
        private readonly Dictionary<bool, Func<bool>> _consumeStrategies;
        private int _executed;
        private IGameQuantumState _current;

        public GameQuantumState(int commandLimit)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(commandLimit);

            _commandLimit = commandLimit;
            _consumeStrategies = new Dictionary<bool, Func<bool>>
            {
                [true] = ConsumeCommand,
                [false] = () => false,
            };

            var states = GameQuantumStateFactory.Create(this);
            Attached = states.Attached;
            Idle = states.Idle;
            DetachedFromAttached = states.DetachedFromAttached;
            DetachedFromIdle = states.DetachedFromIdle;
            _current = Attached;
        }

        internal IGameQuantumState Attached { get; }

        internal IGameQuantumState Idle { get; }

        internal IGameQuantumState DetachedFromAttached { get; }

        internal IGameQuantumState DetachedFromIdle { get; }

        public bool IsIdle => _current.IsIdle;

        public bool IsDetached => _current.IsDetached;

        public void Start()
        {
            _current = _current.Start();
        }

        public void MarkIdle()
        {
            _current = _current.MarkIdle();
        }

        public void Detach()
        {
            _current = _current.Detach();
        }

        public void Reattach()
        {
            _current = _current.Reattach();
        }

        public bool CanContinue()
        {
            return _current.CanContinue();
        }

        internal void ResetCounter()
        {
            _executed = 0;
        }

        internal bool TryConsumeCommand()
        {
            return _consumeStrategies[_executed < _commandLimit]();
        }

        internal void ExecuteQuantum(ICommand game, IGameScheduler scheduler, ICommand turn)
        {
            _current.ExecuteQuantum(game, scheduler, turn);
        }

        internal void RunQuantum(ICommand game, IGameScheduler scheduler, ICommand turn)
        {
            Start();

            try
            {
                game.Execute();
            }
            finally
            {
                _current.ScheduleIfActive(scheduler, turn);
            }
        }

        private bool ConsumeCommand()
        {
            _executed++;

            return true;
        }
    }
}
