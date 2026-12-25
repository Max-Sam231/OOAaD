using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public interface IGameProxyState
    {
        bool IsRetired { get; }

        IGameProxyState Attach(ITryCommandReceiver target);

        IGameProxyState ToRetired();

        void OnRetire();

        void Execute();
    }
}
