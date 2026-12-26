namespace SpaceBattle.Server.Api.Controllers
{
    public sealed class NoOpWebSocketSubscriptionPolicy : IWebSocketSubscriptionPolicy
    {
        private static readonly Action NoOp = static () => { };

        public Action Attach(
            ServerRuntimeContext context,
            string gameId,
            string connectionId,
            IClientMessageSending sender) => NoOp;
    }
}
