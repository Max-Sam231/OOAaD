namespace SpaceBattle.Server.Api.Controllers
{
    public interface IWebSocketSubscriptionPolicy
    {
        Action Attach(ServerRuntimeContext context, string gameId, string connectionId, IClientMessageSending sender);
    }
}
