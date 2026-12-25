using System.Collections.Concurrent;
using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public sealed class BufferingProxyState : IGameProxyState
    {
        private readonly ConcurrentQueue<ICommand> _queue;
        private readonly GameQuantumState _quantumState;
        private readonly Action _onQueueEmpty;
        private readonly Action _onRetired;

        public BufferingProxyState(
            ConcurrentQueue<ICommand> queue,
            GameQuantumState quantumState,
            Action onQueueEmpty,
            Action onRetired)
        {
            _queue = queue;
            _quantumState = quantumState;
            _onQueueEmpty = onQueueEmpty;
            _onRetired = onRetired;
        }

        public bool IsRetired => false;

        public IGameProxyState Attach(ITryCommandReceiver target)
        {
            return GameProxyStateFactory.CreateDraining(_queue, _quantumState, target, _onQueueEmpty, _onRetired);
        }

        public IGameProxyState ToRetired()
        {
            return GameProxyStateFactory.CreateRetired(this);
        }

        public void OnRetire()
        {
            _onRetired();
        }

        public void Execute()
        {
            _quantumState.MarkIdle();
        }
    }
}
