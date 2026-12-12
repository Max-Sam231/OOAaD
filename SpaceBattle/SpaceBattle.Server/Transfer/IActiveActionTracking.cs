using SpaceBattle.Lib;

namespace SpaceBattle.Server.Transfer
{
    public interface IActiveActionTracking
    {
        void Register(ActiveActionDescriptor descriptor, ICommandInjecting injectable);
        bool Unregister(string bridgeId);
        IReadOnlyList<ICommandInjecting> Drain(int gameItemId);
        IReadOnlyList<ICommandInjecting> Drain(int gameItemId, string propertyKey);
        IReadOnlyList<ICommandInjecting> DrainAll();
        IReadOnlyList<ActiveActionDescriptor> Active { get; }
    }
}
