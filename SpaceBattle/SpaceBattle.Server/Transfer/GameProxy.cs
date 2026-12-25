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
        private Action _onQueueEmpty = NoOp;
        private IGameProxyState _state;

        public GameProxy(
            GameQuantumState quantumState,
            ITryCommandReceiver? initialTarget,
            Action onRetired)
        {
            ArgumentNullException.ThrowIfNull(quantumState);
            ArgumentNullException.ThrowIfNull(onRetired);

            _state = GameProxyStateFactory.CreateInitial(
                _queue,
                quantumState,
                initialTarget,
                InvokeOnQueueEmpty,
                onRetired);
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

            var current = Volatile.Read(ref _state);
            Volatile.Write(ref _state, current.Attach(target));
        }

        public void MarkQuarantineElapsed()
        {
            Volatile.Write(ref _onQueueEmpty, Retire);
        }

        public bool TryDequeueBuffered([MaybeNullWhen(false)] out ICommand command)
        {
            return _queue.TryDequeue(out command);
        }

        public void Retire()
        {
            Volatile.Write(ref _onQueueEmpty, NoOp);
            var retired = Volatile.Read(ref _state).ToRetired();
            Interlocked.Exchange(ref _state, retired).OnRetire();
        }

        public void Execute()
        {
            Volatile.Read(ref _state).Execute();
        }

        private void InvokeOnQueueEmpty()
        {
            Volatile.Read(ref _onQueueEmpty)();
        }
    }
}
