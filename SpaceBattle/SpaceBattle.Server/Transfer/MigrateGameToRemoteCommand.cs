using App;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server
{
    public sealed class MigrateGameToRemoteCommand : ICommand
    {
        private readonly string _gameId;
        private readonly string _targetBaseUrl;
        private readonly ServerRuntimeState _runtime;
        private readonly IGameRouter _router;
        private readonly IGameTransferTransport _transport;
        private readonly object _serverScope;

        public MigrateGameToRemoteCommand(
            string gameId,
            string targetBaseUrl,
            ServerRuntimeState runtime,
            IGameRouter router,
            IGameTransferTransport transport,
            object serverScope)
        {
            ArgumentNullException.ThrowIfNull(gameId);
            ArgumentNullException.ThrowIfNull(targetBaseUrl);
            ArgumentNullException.ThrowIfNull(runtime);
            ArgumentNullException.ThrowIfNull(router);
            ArgumentNullException.ThrowIfNull(transport);
            ArgumentNullException.ThrowIfNull(serverScope);

            _gameId = gameId;
            _targetBaseUrl = targetBaseUrl;
            _runtime = runtime;
            _router = router;
            _transport = transport;
            _serverScope = serverScope;
        }

        public void Execute()
        {
            GameProxyFactory.ExecuteRemoteMigration(
                _gameId,
                _targetBaseUrl,
                _runtime,
                _router,
                _transport,
                _serverScope);

            _runtime.Connections.Publish(
                _gameId,
                CommandMessageFactory.EncodeGameMigrated(_gameId, _targetBaseUrl));
        }
    }
}
