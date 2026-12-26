namespace SpaceBattle.Server.Api
{
    public interface IWebSocketSessionState
    {
        void HandleMessage(ReadOnlySpan<byte> payload);
    }
}
