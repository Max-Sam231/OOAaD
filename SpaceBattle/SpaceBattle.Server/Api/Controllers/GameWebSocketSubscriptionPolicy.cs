namespace SpaceBattle.Server.Api.Controllers
{
    public sealed class GameWebSocketSubscriptionPolicy : IWebSocketSubscriptionPolicy
    {
        public Action Attach(
            ServerRuntimeContext context,
            string gameId,
            string connectionId,
            IClientMessageSending sender)
        {
            context.Connections.Subscribe(gameId, connectionId, sender);
            context.EnqueueInitialSnapshot(gameId, sender);
            return () => context.Connections.Unsubscribe(gameId, connectionId);
        }
    }
}
