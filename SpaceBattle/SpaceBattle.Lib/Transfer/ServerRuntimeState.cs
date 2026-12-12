using System.Collections.Concurrent;
using App;

namespace SpaceBattle.Lib
{
    public sealed class ServerRuntimeState
    {
        private readonly object _sync = new object();
        private readonly Func<IGameReceiverRegistry> _createRegistry;
        private readonly Func<ServerThread, ICommand> _createSoftStop;

        public ServerRuntimeState(
            Func<IGameReceiverRegistry> createRegistry,
            Func<ServerThread, ICommand> createSoftStop)
        {
            _createRegistry = createRegistry;
            _createSoftStop = createSoftStop;
        }

        public List<ServerThread> Threads { get; } = new List<ServerThread>();

        public List<IGameReceiverRegistry> Registries { get; } = new List<IGameReceiverRegistry>();

        public ConcurrentDictionary<string, (TransferableGame Game, int ThreadIndex)> Games { get; } =
            new ConcurrentDictionary<string, (TransferableGame, int)>(StringComparer.Ordinal);

        public ConcurrentQueue<IAsyncDisposable> RemoteChannels { get; } = new ConcurrentQueue<IAsyncDisposable>();

        public HashSet<string> SupportedRulesVersions { get; } = new HashSet<string>(StringComparer.Ordinal);

        public TimeSpan ProxyDrainTimeout { get; set; } = TimeSpan.FromSeconds(5);

        public TimeSpan ThreadJoinTimeout { get; set; } = TimeSpan.FromSeconds(5);

        public int EnsureThreadTracked(ServerThread thread)
        {
            lock (_sync)
            {
                var existing = Threads.IndexOf(thread);
                if (existing >= 0)
                {
                    return existing;
                }

                var index = Threads.Count;
                Threads.Add(thread);
                Registries.Add(_createRegistry());
                return index;
            }
        }

        public IGameReceiverRegistry GetRegistry(int threadIndex)
        {
            lock (_sync)
            {
                return Registries[threadIndex];
            }
        }

        public void BindRegistryOnThread(TransferableGame game, int threadIndex)
        {
            GetRegistry(threadIndex).Set(game.GameId, game.Location);
        }

        public void PublishRoute(TransferableGame game, int threadIndex, IGameRouter? router)
        {
            Games[game.GameId] = (game, threadIndex);
            if (router != null)
            {
                var registry = GetRegistry(threadIndex);
                var route = Ioc.Resolve<IGameEndpointRoute>(
                    "Endpoint.Route.Create",
                    (Func<ICommand, bool>)game.Thread.TryReceive,
                    registry);
                router.Register(game.GameId, route);
            }
        }

        public void ResetForRestore()
        {
            lock (_sync)
            {
                Threads.Clear();
                Registries.Clear();
                Games.Clear();
            }
        }

        public ServerThread[] GetThreadsSnapshot()
        {
            lock (_sync)
            {
                return Threads.ToArray();
            }
        }

        public void StopAllThreads(bool hard)
        {
            var snapshot = GetThreadsSnapshot();

            for (var i = 0; i < snapshot.Length; i++)
            {
                if (hard)
                {
                    snapshot[i].State.RequestHardStop();
                }
                else
                {
                    snapshot[i].TryReceive(_createSoftStop(snapshot[i]));
                }
            }

            for (var i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].Join(ThreadJoinTimeout);
            }
        }

        public async Task DisposeRemoteChannelsAsync()
        {
            while (RemoteChannels.TryDequeue(out var disposable))
            {
                await disposable.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
