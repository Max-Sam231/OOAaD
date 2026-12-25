namespace SpaceBattle.Server.Api.Controllers
{
    public sealed class NoOpWebSocketSubscriptionPolicy : IWebSocketSubscriptionPolicy
    {
        private static readonly Action NoOpDetach = static () => { };

        public Action Attach(
            IGameConnectionRegistry connections,
            string gameId,
            string connectionId,
            IClientMessageSending sender) =>
            NoOpDetach;
    }
}
