using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public sealed class GameProxy : ICommand, ICommandReceiver
    {
        private static readonly Action NoOp = static () => { };

        private readonly ConcurrentQueue<ICommand> _queue = new ConcurrentQueue<ICommand>();
        private readonly GameQuantumState _quantumState;
        private readonly object _stateLock = new object();
        private IGameProxyState _state;
        private Action _onRetired;

        public GameProxy(
            GameQuantumState quantumState,
            ITryCommandReceiver? initialTarget,
            Action onRetired)
        {
            ArgumentNullException.ThrowIfNull(quantumState);
            ArgumentNullException.ThrowIfNull(onRetired);

            _quantumState = quantumState;
            _state = GameProxyStateFactory.CreateInitial(initialTarget);
            _onRetired = onRetired;
        }

        public bool IsRetired => Volatile.Read(ref _state).IsRetired;

        public void Receive(ICommand command)
        {
            ArgumentNullException.ThrowIfNull(command);

            _queue.Enqueue(command);
        }

        public void AttachTarget(ITryCommandReceiver target)
        {
            ArgumentNullException.ThrowIfNull(target);

            lock (_stateLock)
            {
                Volatile.Write(ref _state, _state.AttachTarget(target));
            }
        }

        public void MarkQuarantineElapsed()
        {
            lock (_stateLock)
            {
                Volatile.Write(ref _state, _state.MarkQuarantineElapsed());
            }
        }

        public bool TryDequeueBuffered([MaybeNullWhen(false)] out ICommand command)
        {
            return _queue.TryDequeue(out command);
        }

        public void Retire()
        {
            lock (_stateLock)
            {
                Volatile.Write(ref _state, _state.ToRetired());
            }

            Interlocked.Exchange(ref _onRetired, NoOp)();
        }

        public void Execute()
        {
            Volatile.Read(ref _state).Execute(this);
        }

        internal void MarkQuantumIdle()
        {
            _quantumState.MarkIdle();
        }

        internal bool CanContinueQuantum()
        {
            return _quantumState.CanContinue();
        }

        internal bool TryPeekBuffered([MaybeNullWhen(false)] out ICommand command)
        {
            return _queue.TryPeek(out command);
        }
    }
}
