using SpaceBattle.Server.Api;

namespace SpaceBattle.Server
{
    public sealed class ServerRuntimeContext
    {
        public ServerRuntimeContext(
            IGameRouter router,
            Func<bool> isIngressPaused,
            IGameConnectionRegistry connections,
            ICommandMessageDecoding decoder,
            ServerOptions options,
            Action<string> executeHotReload,
            Action<string?> executeShutdown)
        {
            Router = router;
            IsIngressPaused = isIngressPaused;
            Connections = connections;
            Decoder = decoder;
            Options = options;
            ExecuteHotReload = executeHotReload;
            ExecuteShutdown = executeShutdown;
        }

        public IGameRouter Router { get; }

        public Func<bool> IsIngressPaused { get; }

        public IGameConnectionRegistry Connections { get; }

        public ICommandMessageDecoding Decoder { get; }

        public ServerOptions Options { get; }

        public Action<string> ExecuteHotReload { get; }

        public Action<string?> ExecuteShutdown { get; }
    }
}
