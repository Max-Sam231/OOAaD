namespace SpaceBattle.Server.Api.Controllers
{
    public interface IWebSocketSubscriptionPolicy
    {
        Action Attach(
            IGameConnectionRegistry connections,
            string gameId,
            string connectionId,
            IClientMessageSending sender);
    }
}
