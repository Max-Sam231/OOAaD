namespace SpaceBattle.Server.Api
{
    public sealed class SpectatorSessionState : IWebSocketSessionState
    {
        private readonly string _gameId;
        private readonly ICommandMessageDecoding _decoder;
        private readonly IClientMessageSending _sender;

        public SpectatorSessionState(
            string gameId,
            ICommandMessageDecoding decoder,
            IClientMessageSending sender)
        {
            ArgumentNullException.ThrowIfNull(gameId);
            ArgumentNullException.ThrowIfNull(decoder);
            ArgumentNullException.ThrowIfNull(sender);

            _gameId = gameId;
            _decoder = decoder;
            _sender = sender;
        }

        public void HandleMessage(ReadOnlySpan<byte> payload)
        {
            _sender.TrySend(_decoder.EncodeError("spectator_read_only", _gameId, "spectator_read_only"));
        }
    }
}
