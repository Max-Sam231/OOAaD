using System.Collections.Concurrent;

namespace SpaceBattle.Server.Api
{
    public sealed class GameConnectionRegistry : IGameConnectionRegistry
    {
        private static readonly ConcurrentDictionary<string, IClientMessageSending> EmptyConnections =
            new ConcurrentDictionary<string, IClientMessageSending>(StringComparer.Ordinal);

        private static readonly Dictionary<bool, Action<ConcurrentDictionary<string, ConcurrentDictionary<string, IClientMessageSending>>, string>> EmptyGameCleanupActions =
            new Dictionary<bool, Action<ConcurrentDictionary<string, ConcurrentDictionary<string, IClientMessageSending>>, string>>
            {
                [false] = static (_, _) => { },
                [true] = static (games, gameId) => games.TryRemove(gameId, out _),
            };

        private readonly object _sync = new object();
        private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, IClientMessageSending>> _games =
            new ConcurrentDictionary<string, ConcurrentDictionary<string, IClientMessageSending>>(StringComparer.Ordinal);

        public void Subscribe(string gameId, string connectionId, IClientMessageSending sender)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
            ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
            ArgumentNullException.ThrowIfNull(sender);

            lock (_sync)
            {
                var connections = _games.GetOrAdd(
                    gameId,
                    _ => new ConcurrentDictionary<string, IClientMessageSending>(StringComparer.Ordinal));
                connections[connectionId] = sender;
            }
        }

        public void Unsubscribe(string gameId, string connectionId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
            ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

            lock (_sync)
            {
                var connections = _games.GetValueOrDefault(gameId, EmptyConnections);
                connections.TryRemove(connectionId, out _);
                EmptyGameCleanupActions[connections.IsEmpty](_games, gameId);
            }
        }

        public void Publish(string gameId, ReadOnlyMemory<byte> payload)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);

            foreach (var pair in _games.GetValueOrDefault(gameId, EmptyConnections))
            {
                pair.Value.TrySend(payload);
            }
        }

        public int GetConnectionCount(string gameId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);

            return _games.GetValueOrDefault(gameId, EmptyConnections).Count;
        }
    }
}
