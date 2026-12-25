namespace SpaceBattle.Server
{
    public interface IRemoteMigrationOutcome
    {
        void Complete(RemoteMigrationContext context, TransferResponse response);
    }
}
