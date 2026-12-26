using SpaceBattle.Server.Api;
using SpaceBattle.Server.Api.Auth;
using SpaceBattle.Server.Api.Controllers;
using SpaceBattle.Server.Api.Metrics;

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
            ServerRuntimeState serverRuntime,
            object serverScope,
            Action<string> executeHotReload,
            Action<string?> executeShutdown,
            Action<string, string> executeMigrateStart,
            IAuthService authService,
            AuthRequestValidator authValidator,
            ServerMetrics metrics,
            Action<string, IClientMessageSending> enqueueInitialSnapshot,
            Func<IReadOnlyList<GameSummaryDto>> listGames,
            Func<string, GameSummaryDto?> tryGetGame,
            Func<string?, string, int, int, (int StatusCode, string Body)> createGame,
            Func<string?, string, (int StatusCode, string Body)> createGameFromText,
            Func<string, int, (int StatusCode, string Body)> executeMigrateThread,
            Func<ClusterStateDto> getClusterState)
        {
            Router = router;
            IsIngressPaused = isIngressPaused;
            Connections = connections;
            Decoder = decoder;
            Options = options;
            ServerRuntime = serverRuntime;
            ServerScope = serverScope;
            ExecuteHotReload = executeHotReload;
            ExecuteShutdown = executeShutdown;
            ExecuteMigrateStart = executeMigrateStart;
            AuthService = authService;
            AuthValidator = authValidator;
            Metrics = metrics;
            EnqueueInitialSnapshot = enqueueInitialSnapshot;
            ListGames = listGames;
            TryGetGame = tryGetGame;
            CreateGame = createGame;
            CreateGameFromText = createGameFromText;
            ExecuteMigrateThread = executeMigrateThread;
            GetClusterState = getClusterState;
        }

        public IGameRouter Router { get; }

        public Func<bool> IsIngressPaused { get; }

        public IGameConnectionRegistry Connections { get; }

        public ICommandMessageDecoding Decoder { get; }

        public ServerOptions Options { get; }

        public ServerRuntimeState ServerRuntime { get; }

        public object ServerScope { get; }

        public Action<string> ExecuteHotReload { get; }

        public Action<string?> ExecuteShutdown { get; }

        public Action<string, string> ExecuteMigrateStart { get; }

        public IAuthService AuthService { get; }

        public AuthRequestValidator AuthValidator { get; }

        public ServerMetrics Metrics { get; }

        public Action<string, IClientMessageSending> EnqueueInitialSnapshot { get; }

        public Func<IReadOnlyList<GameSummaryDto>> ListGames { get; }

        public Func<string, GameSummaryDto?> TryGetGame { get; }

        public Func<string?, string, int, int, (int StatusCode, string Body)> CreateGame { get; }

        public Func<string?, string, (int StatusCode, string Body)> CreateGameFromText { get; }

        public Func<string, int, (int StatusCode, string Body)> ExecuteMigrateThread { get; }

        public Func<ClusterStateDto> GetClusterState { get; }
    }
}
