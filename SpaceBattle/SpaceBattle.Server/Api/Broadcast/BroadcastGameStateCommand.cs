using App;

namespace SpaceBattle.Server.Api
{
    public sealed class BroadcastGameStateCommand : ICommand
    {
        private static readonly Dictionary<bool, Action<IGameConnectionRegistry, string>> DispatchActions =
            new Dictionary<bool, Action<IGameConnectionRegistry, string>>
            {
                [false] = static (_, _) => { },
                [true] = static (connections, gameId) =>
                {
                    var step = Ioc.Resolve<long>("Game.Step.Current");
                    var payload = Ioc.Resolve<ReadOnlyMemory<byte>>("Game.State.Serialize", gameId, step);
                    connections.Publish(gameId, payload);
                },
            };

        private readonly string _gameId;

        public BroadcastGameStateCommand(string gameId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);

            _gameId = gameId;
        }

        public void Execute()
        {
            var connections = Ioc.Resolve<IGameConnectionRegistry>("Server.Connections");
            DispatchActions[connections.GetConnectionCount(_gameId) > 0](connections, _gameId);
        }
    }
}
