using App;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server.Transfer
{
    public sealed class RestoreServerFromSnapshotCommand : ICommand
    {
        private readonly string _filePath;
        private readonly ServerRuntimeState _runtime;
        private readonly IGameRouter _router;

        public RestoreServerFromSnapshotCommand(
            string filePath,
            ServerRuntimeState runtime,
            IGameRouter router)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
            ArgumentNullException.ThrowIfNull(runtime);
            ArgumentNullException.ThrowIfNull(router);

            _filePath = filePath;
            _runtime = runtime;
            _router = router;
        }

        public void Execute()
        {
            ServerSnapshotBuilder.RestoreFromFile(_filePath, _runtime, _router);
        }
    }
}
