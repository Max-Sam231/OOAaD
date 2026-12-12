namespace SpaceBattle.Server.Api
{
    public interface IClientMessageSending
    {
        bool TrySend(ReadOnlyMemory<byte> payload);
        void Complete();
    }
}
