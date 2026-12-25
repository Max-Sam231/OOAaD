namespace SpaceBattle.Server.Api.Controllers
{
    public sealed class GameWebSocketSubscriptionPolicy : IWebSocketSubscriptionPolicy
    {
        public Action Attach(
            IGameConnectionRegistry connections,
            string gameId,
            string connectionId,
            IClientMessageSending sender)
        {
            connections.Subscribe(gameId, connectionId, sender);
            return () => connections.Unsubscribe(gameId, connectionId);
        }
    }
}
