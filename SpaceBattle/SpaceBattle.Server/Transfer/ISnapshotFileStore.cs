namespace SpaceBattle.Server.Transfer
{
    public interface ISnapshotFileStore
    {
        void WriteAtomic(string filePath, string content);
        string ReadAll(string filePath);
    }
}
