namespace SpaceBattle.Server.Api
{
    public sealed class PlayerSessionState : IWebSocketSessionState
    {
        private readonly IGameRouter _router;
        private readonly Func<bool> _isIngressPaused;
        private readonly ICommandMessageDecoding _decoder;
        private readonly IClientMessageSending _sender;
        private readonly Func<CommandDescription, CommandDescription> _identityEnforcer;
        private readonly Action _onMessageReceived;
        private readonly Dictionary<MessageRoutingStatus, Action<CommandDescription>> _routingStatusActions;

        public PlayerSessionState(
            IGameRouter router,
            Func<bool> isIngressPaused,
            ICommandMessageDecoding decoder,
            IClientMessageSending sender,
            string? authenticatedPlayerId = null,
            Action? onMessageReceived = null)
        {
            ArgumentNullException.ThrowIfNull(router);
            ArgumentNullException.ThrowIfNull(isIngressPaused);
            ArgumentNullException.ThrowIfNull(decoder);
            ArgumentNullException.ThrowIfNull(sender);

            _router = router;
            _isIngressPaused = isIngressPaused;
            _decoder = decoder;
            _sender = sender;
            _identityEnforcer = string.IsNullOrEmpty(authenticatedPlayerId)
                ? static msg => msg
                : msg => CommandMessageFactory.WithPlayerId(msg, authenticatedPlayerId);
            _onMessageReceived = onMessageReceived ?? (static () => { });
            _routingStatusActions = new Dictionary<MessageRoutingStatus, Action<CommandDescription>>
            {
                [MessageRoutingStatus.Accepted] = static _ => { },
                [MessageRoutingStatus.GameNotFound] = msg =>
                    _sender.TrySend(_decoder.EncodeError("game_not_found", msg.GameId, "game_not_found")),
                [MessageRoutingStatus.QueueFull] = msg =>
                    _sender.TrySend(_decoder.EncodeError("busy", msg.GameId, "busy")),
            };
        }

        public void HandleMessage(ReadOnlySpan<byte> payload)
        {
            _onMessageReceived();

            if (!_decoder.TryDecode(payload, out var message, out var errorCode))
            {
                _sender.TrySend(_decoder.EncodeError(errorCode, string.Empty, errorCode));
                return;
            }

            message = _identityEnforcer(message);

            if (_isIngressPaused())
            {
                _sender.TrySend(_decoder.EncodeError("busy", message.GameId, "ingress_paused"));
                return;
            }

            _routingStatusActions[_router.Route(message)](message);
        }
    }
}
