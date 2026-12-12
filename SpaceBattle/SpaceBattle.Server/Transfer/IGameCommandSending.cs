namespace SpaceBattle.Server.Transfer
{
    public interface IGameCommandSending
    {
        void Send(CommandDescription description);
    }
}
