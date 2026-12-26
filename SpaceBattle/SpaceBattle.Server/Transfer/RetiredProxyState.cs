using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public sealed class RetiredProxyState : IGameProxyState
    {
        private readonly IGameProxyState _delegateState;

        public RetiredProxyState(IGameProxyState delegateState)
        {
            ArgumentNullException.ThrowIfNull(delegateState);

            _delegateState = delegateState;
        }

        public bool IsRetired => true;

        public IGameProxyState AttachTarget(ITryCommandReceiver target) =>
            GameProxyStateFactory.CreateRetired(_delegateState.AttachTarget(target));

        public IGameProxyState MarkQuarantineElapsed() => this;

        public IGameProxyState ToRetired() => this;

        public void Execute(GameProxy proxy)
        {
            _delegateState.Execute(proxy);
        }
    }
}
