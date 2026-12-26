namespace SpaceBattle.Server.Api
{
    public sealed class NullGameConnectionRegistry : IGameConnectionRegistry
    {
        public void Subscribe(string gameId, string connectionId, IClientMessageSending sender)
        {
        }

        public void Unsubscribe(string gameId, string connectionId)
        {
        }

        public void Publish(string gameId, ReadOnlyMemory<byte> payload)
        {
        }

        public int GetConnectionCount(string gameId) => 0;
    }
}
