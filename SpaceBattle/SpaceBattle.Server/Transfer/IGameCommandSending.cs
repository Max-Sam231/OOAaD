namespace SpaceBattle.Server
{
    public interface IGameCommandSending
    {
        void Send(CommandDescription description);
    }
}
