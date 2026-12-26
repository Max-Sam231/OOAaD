using System.Threading.Channels;
using SpaceBattle.Server.Api.Auth;

namespace SpaceBattle.Server.Api
{
    public sealed class WebSocketSessionFactory
    {
        private readonly ServerRuntimeContext _context;
        private readonly Dictionary<string, Func<string, string?, ChannelClientMessageSending, (IWebSocketSessionState State, Action OnConnected, Action OnDisconnected)>> _modeFactories;

        public WebSocketSessionFactory(ServerRuntimeContext context)
        {
            _context = context;
            _modeFactories = new Dictionary<string, Func<string, string?, ChannelClientMessageSending, (IWebSocketSessionState State, Action OnConnected, Action OnDisconnected)>>(StringComparer.OrdinalIgnoreCase)
            {
                ["player"] = (gameId, playerId, sender) =>
                (
                    CreatePlayerState(
                        _context.Router,
                        _context.IsIngressPaused,
                        _context.Decoder,
                        sender,
                        playerId,
                        _context.Metrics.IncrementMessages),
                    static () => { },
                    static () => { }
                ),
                ["spectator"] = (gameId, _, sender) =>
                (
                    new SpectatorSessionState(gameId, _context.Decoder, sender),
                    _context.Metrics.IncrementSpectators,
                    _context.Metrics.DecrementSpectators
                ),
            };
        }

        public static IWebSocketSessionState CreatePlayerState(
            IGameRouter router,
            Func<bool> isIngressPaused,
            ICommandMessageDecoding decoder,
            IClientMessageSending sender,
            string? authenticatedPlayerId,
            Action? onMessageReceived)
        {
            return new PlayerSessionState(
                router,
                isIngressPaused,
                decoder,
                sender,
                authenticatedPlayerId,
                onMessageReceived);
        }

        public (ChannelClientMessageSending Sender, WebSocketMessageLoop Loop) Create()
        {
            TryCreate("player", string.Empty, null, out var sender, out var loop, out _, out _, out _);
            return (sender, loop);
        }

        public bool TryCreate(
            string? requestedMode,
            string gameId,
            AuthTokenPayload? user,
            out ChannelClientMessageSending sender,
            out WebSocketMessageLoop loop,
            out Action onConnected,
            out Action onDisconnected,
            out int errorStatusCode)
        {
            var isSpectatorRole = user != null && string.Equals(user.Role, UserRole.Spectator, StringComparison.Ordinal);
            var effectiveMode = string.IsNullOrWhiteSpace(requestedMode)
                ? (isSpectatorRole ? "spectator" : "player")
                : requestedMode.Trim();

            if (!_modeFactories.TryGetValue(effectiveMode, out var factory))
            {
                sender = null!;
                loop = null!;
                onConnected = static () => { };
                onDisconnected = static () => { };
                errorStatusCode = StatusCodes.Status400BadRequest;
                return false;
            }

            if (isSpectatorRole && string.Equals(effectiveMode, "player", StringComparison.OrdinalIgnoreCase))
            {
                sender = null!;
                loop = null!;
                onConnected = static () => { };
                onDisconnected = static () => { };
                errorStatusCode = StatusCodes.Status403Forbidden;
                return false;
            }

            var channel = Channel.CreateBounded<ReadOnlyMemory<byte>>(
                new BoundedChannelOptions(_context.Options.OutboundChannelCapacity)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode = BoundedChannelFullMode.DropOldest,
                });
            sender = new ChannelClientMessageSending(channel);
            var (state, connectedAction, disconnectedAction) = factory(gameId, user?.UserId, sender);
            loop = new WebSocketMessageLoop(
                state,
                _context.Decoder,
                sender,
                _context.Options.MaxWebSocketMessageBytes);
            onConnected = connectedAction;
            onDisconnected = disconnectedAction;
            errorStatusCode = 0;
            return true;
        }
    }
}
