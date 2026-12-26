namespace SpaceBattle.Server.Api.Controllers
{
    public static class WebSocketSubscriptionPolicyFactory
    {
        private static readonly IWebSocketSubscriptionPolicy GamePolicy = new GameWebSocketSubscriptionPolicy();
        private static readonly IWebSocketSubscriptionPolicy NoOpPolicy = new NoOpWebSocketSubscriptionPolicy();

        public static IWebSocketSubscriptionPolicy ForGameId(string gameId) =>
            string.IsNullOrWhiteSpace(gameId) ? NoOpPolicy : GamePolicy;
    }
}
