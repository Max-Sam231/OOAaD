using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public sealed class BufferingProxyState : IGameProxyState
    {
        private readonly bool _quarantineElapsed;

        public BufferingProxyState(bool quarantineElapsed)
        {
            _quarantineElapsed = quarantineElapsed;
        }

        public bool IsRetired => false;

        public IGameProxyState AttachTarget(ITryCommandReceiver target) =>
            GameProxyStateFactory.CreateDraining(target, _quarantineElapsed);

        public IGameProxyState MarkQuarantineElapsed() =>
            GameProxyStateFactory.CreateBuffering(true);

        public IGameProxyState ToRetired() =>
            GameProxyStateFactory.CreateRetired(this);

        public void Execute(GameProxy proxy)
        {
            proxy.MarkQuantumIdle();
        }
    }
}
