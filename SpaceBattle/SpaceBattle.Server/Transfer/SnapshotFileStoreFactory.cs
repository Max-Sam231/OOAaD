using System.Text;

namespace SpaceBattle.Server.Transfer
{
    public static class SnapshotFileStoreFactory
    {
        public static ISnapshotFileStore CreateAtomic()
        {
            return new AtomicSnapshotFileStore();
        }

        private sealed class AtomicSnapshotFileStore : ISnapshotFileStore
        {
            public void WriteAtomic(string filePath, string content)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
                ArgumentNullException.ThrowIfNull(content);

                var fullPath = Path.GetFullPath(filePath);
                var directory = Path.GetDirectoryName(fullPath)!;
                Directory.CreateDirectory(directory);

                var tempPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(tempPath, content, Encoding.UTF8);
                File.Move(tempPath, fullPath, overwrite: true);
            }

            public string ReadAll(string filePath)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

                return File.ReadAllText(filePath, Encoding.UTF8);
            }
        }
    }
}
