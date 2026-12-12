using App;

namespace SpaceBattle.Server.Transfer
{
    public sealed class CaptureServerSnapshotCommand : ICommand
    {
        private readonly string _filePath;
        private readonly ServerRuntimeState _runtime;

        public CaptureServerSnapshotCommand(string filePath, ServerRuntimeState runtime)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
            ArgumentNullException.ThrowIfNull(runtime);

            _filePath = filePath;
            _runtime = runtime;
        }

        public void Execute()
        {
            ServerSnapshotBuilder.CaptureAndWrite(_filePath, _runtime);
        }
    }
}
