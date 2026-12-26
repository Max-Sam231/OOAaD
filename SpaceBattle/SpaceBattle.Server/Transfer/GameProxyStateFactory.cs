using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public static class GameProxyStateFactory
    {
        private static readonly Action<GameProxy> NoOp = static _ => { };
        private static readonly Action<GameProxy> RetireProxy = static proxy => proxy.Retire();
        private static readonly IGameProxyState InitialBuffering = new BufferingProxyState(false);
        private static readonly IGameProxyState ElapsedBuffering = new BufferingProxyState(true);

        public static IGameProxyState CreateInitial(ITryCommandReceiver? initialTarget) =>
            initialTarget is null
                ? InitialBuffering
                : CreateDraining(initialTarget, false);

        public static IGameProxyState CreateBuffering(bool quarantineElapsed) =>
            quarantineElapsed ? ElapsedBuffering : InitialBuffering;

        public static IGameProxyState CreateDraining(ITryCommandReceiver target, bool quarantineElapsed) =>
            new DrainingProxyState(target, quarantineElapsed ? RetireProxy : NoOp);

        public static IGameProxyState CreateDraining(ITryCommandReceiver target, Action<GameProxy> onQueueEmpty) =>
            new DrainingProxyState(target, onQueueEmpty);

        public static IGameProxyState CreateRetired(IGameProxyState delegateState) =>
            new RetiredProxyState(delegateState);
    }
}
