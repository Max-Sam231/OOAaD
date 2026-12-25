namespace SpaceBattle.Server.Api.Controllers
{
    public static class WebSocketSubscriptionPolicyFactory
    {
        private static readonly Dictionary<bool, IWebSocketSubscriptionPolicy> Policies = new()
        {
            [false] = new NoOpWebSocketSubscriptionPolicy(),
            [true] = new GameWebSocketSubscriptionPolicy(),
        };

        public static IWebSocketSubscriptionPolicy ForGameId(string gameId) =>
            Policies[!string.IsNullOrWhiteSpace(gameId)];
    }
}
