namespace SpaceBattle.Server
{
    public interface IGameTransferTransport
    {
        TransferResponse ImportGame(string targetBaseUrl, string gameId, string snapshotJson);
        TransferResponse ForwardMessage(string targetBaseUrl, CommandDescription description);
    }
}
