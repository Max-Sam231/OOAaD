using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public interface IGameProxyState
    {
        bool IsRetired { get; }

        IGameProxyState AttachTarget(ITryCommandReceiver target);

        IGameProxyState MarkQuarantineElapsed();

        IGameProxyState ToRetired();

        void Execute(GameProxy proxy);
    }
}
