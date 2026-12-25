using System.Collections.Concurrent;
using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public sealed class DrainingProxyState : IGameProxyState
    {
        private readonly ConcurrentQueue<ICommand> _queue;
        private readonly GameQuantumState _quantumState;
        private readonly ITryCommandReceiver _target;
        private readonly Action _onQueueEmpty;
        private readonly Action _onRetired;
        private readonly Dictionary<bool, Func<ICommand?, bool>> _peekDispatch;
        private readonly Dictionary<bool, Func<bool>> _acceptDispatch;

        public DrainingProxyState(
            ConcurrentQueue<ICommand> queue,
            GameQuantumState quantumState,
            ITryCommandReceiver target,
            Action onQueueEmpty,
            Action onRetired)
        {
            _queue = queue;
            _quantumState = quantumState;
            _target = target;
            _onQueueEmpty = onQueueEmpty;
            _onRetired = onRetired;
            _peekDispatch = new Dictionary<bool, Func<ICommand?, bool>>
            {
                [false] = _ => HandleEmpty(),
                [true] = Deliver,
            };
            _acceptDispatch = new Dictionary<bool, Func<bool>>
            {
                [true] = DequeueAndContinue,
                [false] = static () => false,
            };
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
            while (_quantumState.CanContinue() && Step())
            {
            }
        }

        private bool Step()
        {
            var hasHead = _queue.TryPeek(out var head);
            return _peekDispatch[hasHead](head);
        }

        private bool Deliver(ICommand? head)
        {
            try
            {
                return _acceptDispatch[_target.TryReceive(head!)]();
            }
            catch (Exception exception)
            {
                _queue.TryDequeue(out _);
                Ioc.Resolve<ICommand>("Exception.Handle", head!, exception).Execute();
                return true;
            }
        }

        private bool HandleEmpty()
        {
            _quantumState.MarkIdle();
            _onQueueEmpty();
            return false;
        }

        private bool DequeueAndContinue()
        {
            _queue.TryDequeue(out _);
            return true;
        }
    }
}
