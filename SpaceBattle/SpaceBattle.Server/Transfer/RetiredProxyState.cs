using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public sealed class RetiredProxyState : IGameProxyState
    {
        private readonly IGameProxyState _delegateState;

        public RetiredProxyState(IGameProxyState delegateState)
        {
            _delegateState = delegateState;
        }

        public bool IsRetired => true;

        public IGameProxyState Attach(ITryCommandReceiver target)
        {
            return this;
        }

        public IGameProxyState ToRetired()
        {
            return this;
        }

        public void OnRetire()
        {
        }

        public void Execute()
        {
            _delegateState.Execute();
        }
    }
}
