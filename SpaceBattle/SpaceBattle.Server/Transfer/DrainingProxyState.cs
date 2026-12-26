using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public sealed class DrainingProxyState : IGameProxyState
    {
        private readonly ITryCommandReceiver _target;
        private readonly Action<GameProxy> _onQueueEmpty;

        public DrainingProxyState(ITryCommandReceiver target, Action<GameProxy> onQueueEmpty)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(onQueueEmpty);

            _target = target;
            _onQueueEmpty = onQueueEmpty;
        }

        public bool IsRetired => false;

        public IGameProxyState AttachTarget(ITryCommandReceiver target) =>
            GameProxyStateFactory.CreateDraining(target, _onQueueEmpty);

        public IGameProxyState MarkQuarantineElapsed() =>
            GameProxyStateFactory.CreateDraining(_target, static proxy => proxy.Retire());

        public IGameProxyState ToRetired() =>
            GameProxyStateFactory.CreateRetired(this);

        public void Execute(GameProxy proxy)
        {
            while (proxy.CanContinueQuantum())
            {
                if (!proxy.TryPeekBuffered(out var head))
                {
                    proxy.MarkQuantumIdle();
                    _onQueueEmpty(proxy);
                    return;
                }

                bool accepted;
                try
                {
                    accepted = _target.TryReceive(head);
                }
                catch (Exception exception)
                {
                    proxy.TryDequeueBuffered(out _);
                    Ioc.Resolve<ICommand>("Exception.Handle", head, exception).Execute();
                    continue;
                }

                if (!accepted)
                {
                    return;
                }

                proxy.TryDequeueBuffered(out _);
            }
        }
    }
}
