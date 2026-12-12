using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Transfer
{
    public sealed class GameProxy : ICommand, ICommandReceiver
    {
        private readonly ConcurrentQueue<ICommand> _queue = new ConcurrentQueue<ICommand>();
        private readonly GameQuantumState _quantumState;
        private readonly Action _onRetired;
        private ITryCommandReceiver? _target;
        private int _quarantineElapsed;
        private int _retired;

        public GameProxy(
            GameQuantumState quantumState,
            ITryCommandReceiver? initialTarget,
            Action onRetired)
        {
            ArgumentNullException.ThrowIfNull(quantumState);
            ArgumentNullException.ThrowIfNull(onRetired);

            _quantumState = quantumState;
            Volatile.Write(ref _target, initialTarget);
            _onRetired = onRetired;
        }

        public bool IsRetired => Volatile.Read(ref _retired) != 0;

        public void Receive(ICommand command)
        {
            ArgumentNullException.ThrowIfNull(command);

            _queue.Enqueue(command);
        }

        public void AttachTarget(ITryCommandReceiver target)
        {
            ArgumentNullException.ThrowIfNull(target);

            Volatile.Write(ref _target, target);
        }

        public void MarkQuarantineElapsed()
        {
            Volatile.Write(ref _quarantineElapsed, 1);
        }

        public bool TryDequeueBuffered([MaybeNullWhen(false)] out ICommand command)
        {
            return _queue.TryDequeue(out command);
        }

        public void Retire()
        {
            if (Interlocked.Exchange(ref _retired, 1) == 0)
            {
                _onRetired();
            }
        }

        public void Execute()
        {
            var target = Volatile.Read(ref _target);
            if (target == null)
            {
                _quantumState.MarkIdle();
                return;
            }

            while (_quantumState.CanContinue())
            {
                if (!_queue.TryPeek(out var head))
                {
                    _quantumState.MarkIdle();
                    if (Volatile.Read(ref _quarantineElapsed) != 0)
                    {
                        Retire();
                    }

                    return;
                }

                bool accepted;
                try
                {
                    accepted = target.TryReceive(head);
                }
                catch (Exception exception)
                {
                    _queue.TryDequeue(out _);
                    Ioc.Resolve<ICommand>("Exception.Handle", head, exception).Execute();
                    continue;
                }

                if (!accepted)
                {
                    return;
                }

                _queue.TryDequeue(out _);
            }
        }
    }
}
