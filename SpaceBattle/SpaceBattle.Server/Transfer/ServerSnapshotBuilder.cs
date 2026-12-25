using System.Collections.Concurrent;
using App;
using SpaceBattle.Lib;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server
{
    public sealed class ServerRuntimeState
    {
        private static readonly Dictionary<bool, Func<ServerRuntimeState, ServerThread, int, int>> ThreadTrackers =
            new Dictionary<bool, Func<ServerRuntimeState, ServerThread, int, int>>
            {
                [true] = static (_, _, existing) => existing,
                [false] = static (state, thread, _) =>
                {
                    var index = state.Threads.Count;
                    state.Threads.Add(thread);
                    state.Registries.Add(new GameReceiverRegistry());
                    return index;
                },
            };

        private static readonly Dictionary<bool, Action<ServerRuntimeState, TransferableGame, int, IGameRouter?>> RoutePublishers =
            new Dictionary<bool, Action<ServerRuntimeState, TransferableGame, int, IGameRouter?>>
            {
                [false] = static (_, _, _, _) => { },
                [true] = static (state, game, threadIndex, router) =>
                {
                    var registry = state.GetRegistry(threadIndex);
                    var route = new ThreadGameEndpointRoute(
                        game.Thread.TryReceive,
                        msg => new DeliverMessageCommand(registry, msg));
                    router!.Register(game.GameId, route);
                },
            };

        private static readonly Dictionary<bool, Action<ServerThread>> ThreadStopStrategies =
            new Dictionary<bool, Action<ServerThread>>
            {
                [true] = static thread => thread.State.RequestHardStop(),
                [false] = static thread => thread.TryReceive(new SoftStopServerThreadCommand(thread.State)),
            };

        private readonly object _sync = new object();

        public List<ServerThread> Threads { get; } = new List<ServerThread>();

        public List<IGameReceiverRegistry> Registries { get; } = new List<IGameReceiverRegistry>();

        public ConcurrentDictionary<string, (TransferableGame Game, int ThreadIndex)> Games { get; } =
            new ConcurrentDictionary<string, (TransferableGame, int)>(StringComparer.Ordinal);

        public ConcurrentBag<IAsyncDisposable> RemoteChannels { get; } = new ConcurrentBag<IAsyncDisposable>();

        public HashSet<string> SupportedRulesVersions { get; } = new HashSet<string>(StringComparer.Ordinal);

        public TimeSpan ProxyDrainTimeout { get; set; } = TimeSpan.FromSeconds(5);

        public TimeSpan ThreadJoinTimeout { get; set; } = TimeSpan.FromSeconds(5);

        public int EnsureThreadTracked(ServerThread thread)
        {
            lock (_sync)
            {
                var existing = Threads.IndexOf(thread);
                return ThreadTrackers[existing >= 0](this, thread, existing);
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
            var registry = GetRegistry(threadIndex);
            registry.Set(game.GameId, new DelegatingGameCommandSending(desc => game.Location.Send(desc)));
        }

        public void PublishRoute(TransferableGame game, int threadIndex, IGameRouter? router)
        {
            Games[game.GameId] = (game, threadIndex);
            RoutePublishers[router != null](this, game, threadIndex, router);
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
            var stop = ThreadStopStrategies[hard];

            for (var i = 0; i < snapshot.Length; i++)
            {
                stop(snapshot[i]);
            }

            for (var i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].Join(ThreadJoinTimeout);
            }
        }

        public async Task DisposeRemoteChannelsAsync()
        {
            while (RemoteChannels.TryTake(out var disposable))
            {
                await disposable.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    public static class ServerSnapshotBuilder
    {
        private static readonly Dictionary<bool, Action<string>> TimeoutGuards =
            new Dictionary<bool, Action<string>>
            {
                [false] = static _ => { },
                [true] = static message =>
                {
                    Ioc.Resolve<ICommand>("Server.Ingress.Paused", false).Execute();
                    throw new TimeoutException(message);
                },
            };

        private static readonly Dictionary<bool, Action<object, string>> RulesParseActions =
            new Dictionary<bool, Action<object, string>>
            {
                [false] = static (_, _) => { },
                [true] = static (scope, rulesConfig) =>
                    new InSeparateScopeCommand(
                        scope,
                        new DelegatingCommand(() => Ioc.Resolve<GameRulesConfig>("Game.Rules.Parse", rulesConfig)))
                        .Execute(),
            };

        public static ServerSnapshot Build(ServerRuntimeState runtime)
        {
            var gameToThreadMap = new Dictionary<string, int>(StringComparer.Ordinal);
            var entries = new List<ServerGameSnapshotEntry>();
            var rulesVersion = "1.0.0";

            var orderedGames = new List<KeyValuePair<string, (TransferableGame Game, int ThreadIndex)>>(runtime.Games);
            orderedGames.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));

            for (var i = 0; i < orderedGames.Count; i++)
            {
                var pair = orderedGames[i];
                SnapshotValueCodecs codecs = null!;
                new InSeparateScopeCommand(
                    pair.Value.Game.Scope,
                    new DelegatingCommand(() => codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs"))).Execute();

                var gameSnapshot = GameSnapshotBuilder.Build(pair.Value.Game, codecs);
                rulesVersion = gameSnapshot.RulesVersion;
                gameToThreadMap[gameSnapshot.GameId] = pair.Value.ThreadIndex;
                entries.Add(new ServerGameSnapshotEntry
                {
                    ThreadIndex = pair.Value.ThreadIndex,
                    Snapshot = gameSnapshot,
                });
            }

            var threads = runtime.GetThreadsSnapshot();
            return new ServerSnapshot
            {
                SchemaVersion = 1,
                RulesVersion = rulesVersion,
                ThreadCount = Math.Max(1, threads.Length),
                GameToThreadMap = gameToThreadMap,
                Games = entries,
            };
        }

        public static void CaptureAndWrite(string filePath, ServerRuntimeState runtime)
        {
            Ioc.Resolve<ICommand>("Server.Ingress.Paused", true).Execute();
            var threads = runtime.GetThreadsSnapshot();

            var deadline = DateTime.UtcNow.Add(runtime.ProxyDrainTimeout);
            while (!AreAllProxiesDrained(threads))
            {
                TimeoutGuards[DateTime.UtcNow >= deadline](
                    "Timed out waiting for active GameProxy instances to drain.");
                Thread.Sleep(5);
            }

            for (var i = 0; i < threads.Length; i++)
            {
                Ioc.Resolve<ICommand>("Server.Thread.Quiesce", threads[i]).Execute();
            }

            for (var i = 0; i < threads.Length; i++)
            {
                TimeoutGuards[!threads[i].Join(runtime.ThreadJoinTimeout)](
                    "Timed out waiting for ServerThread to quiesce.");
            }

            var snapshot = Build(runtime);
            var json = ServerSnapshotSerializer.Serialize(snapshot);
            Ioc.Resolve<ISnapshotFileStore>("Server.Snapshot.Store").WriteAtomic(filePath, json);
        }

        public static void RestoreFromFile(string filePath, ServerRuntimeState runtime, IGameRouter router)
        {
            Ioc.Resolve<ICommand>("Server.Ingress.Paused", true).Execute();

            var json = Ioc.Resolve<ISnapshotFileStore>("Server.Snapshot.Store").ReadAll(filePath);
            var snapshot = ServerSnapshotSerializer.Deserialize(json);

            var holder = Ioc.Resolve<ScopeParentHolder>("Server.Scope.Holder");
            for (var i = 0; i < snapshot.Games.Count; i++)
            {
                var gameSnapshot = snapshot.Games[i].Snapshot;
                SnapshotValidationPolicy.Ensure(
                    runtime.SupportedRulesVersions.Count == 0
                    || runtime.SupportedRulesVersions.Contains(gameSnapshot.RulesVersion),
                    $"Unsupported rules_version '{gameSnapshot.RulesVersion}'.");

                RulesParseActions[gameSnapshot.RulesConfig.Length > 0](holder.Current, gameSnapshot.RulesConfig);
            }

            runtime.StopAllThreads(hard: true);
            foreach (var existingId in runtime.Games.Keys)
            {
                router.Unregister(existingId);
            }

            runtime.ResetForRestore();

            for (var t = 0; t < snapshot.ThreadCount; t++)
            {
                var thread = Ioc.Resolve<ServerThread>("Server.Thread.Create");
                runtime.EnsureThreadTracked(thread);
            }

            var restoredThreads = runtime.GetThreadsSnapshot();
            for (var i = 0; i < snapshot.Games.Count; i++)
            {
                var entry = snapshot.Games[i];
                var targetThread = restoredThreads[entry.ThreadIndex];
                var gameJson = GameSnapshotSerializer.Serialize(entry.Snapshot);
                Ioc.Resolve<TransferableGame>("Game.Restore", gameJson, targetThread);
            }

            for (var t = 0; t < restoredThreads.Length; t++)
            {
                restoredThreads[t].Start();
            }

            Ioc.Resolve<ICommand>("Server.Ingress.Paused", false).Execute();
        }

        private static bool AreAllProxiesDrained(IReadOnlyList<ServerThread> threads)
        {
            return threads.All(thread => thread.State.ActiveProxies == 0);
        }
    }
}
