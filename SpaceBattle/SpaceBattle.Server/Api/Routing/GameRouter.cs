using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public sealed class GameRouter : IGameRouter
    {
        private static readonly Dictionary<bool, MessageRoutingStatus> EnqueueStatuses =
            new Dictionary<bool, MessageRoutingStatus>
            {
                [false] = MessageRoutingStatus.QueueFull,
                [true] = MessageRoutingStatus.Accepted,
            };

        private static readonly Dictionary<bool, Func<IGameEndpointRoute, CommandDescription, MessageRoutingStatus>> RouteActions =
            new Dictionary<bool, Func<IGameEndpointRoute, CommandDescription, MessageRoutingStatus>>
            {
                [false] = static (_, _) => MessageRoutingStatus.GameNotFound,
                [true] = static (route, message) => EnqueueStatuses[route.TryRoute(message)],
            };

        private readonly ConcurrentDictionary<string, IGameEndpointRoute> _routes =
            new ConcurrentDictionary<string, IGameEndpointRoute>(StringComparer.Ordinal);

        public MessageRoutingStatus Route(CommandDescription message)
        {
            ArgumentNullException.ThrowIfNull(message);

            var found = _routes.TryGetValue(message.GameId, out var route);
            return RouteActions[found](route!, message);
        }

        public void Register(string gameId, IGameEndpointRoute route)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
            ArgumentNullException.ThrowIfNull(route);

            _routes[gameId] = route;
        }

        public bool Unregister(string gameId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);

            return _routes.TryRemove(gameId, out _);
        }

        public bool TryGetRoute(string gameId, [MaybeNullWhen(false)] out IGameEndpointRoute route)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);

            return _routes.TryGetValue(gameId, out route);
        }
    }
}
