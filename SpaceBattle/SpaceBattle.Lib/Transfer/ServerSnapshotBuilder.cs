using App;

namespace SpaceBattle.Lib
{
    public static class ServerSnapshotBuilder
    {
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
                if (DateTime.UtcNow >= deadline)
                {
                    Ioc.Resolve<ICommand>("Server.Ingress.Paused", false).Execute();
                    throw new TimeoutException("Timed out waiting for active GameProxy instances to drain.");
                }

                Thread.Sleep(5);
            }

            for (var i = 0; i < threads.Length; i++)
            {
                Ioc.Resolve<ICommand>("Server.Thread.Quiesce", threads[i]).Execute();
            }

            for (var i = 0; i < threads.Length; i++)
            {
                if (!threads[i].Join(runtime.ThreadJoinTimeout))
                {
                    Ioc.Resolve<ICommand>("Server.Ingress.Paused", false).Execute();
                    throw new TimeoutException("Timed out waiting for ServerThread to quiesce.");
                }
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
                if (runtime.SupportedRulesVersions.Count > 0
                    && !runtime.SupportedRulesVersions.Contains(gameSnapshot.RulesVersion))
                {
                    throw new InvalidOperationException(
                        $"Unsupported rules_version '{gameSnapshot.RulesVersion}'.");
                }

                if (gameSnapshot.RulesConfig.Length > 0)
                {
                    new InSeparateScopeCommand(
                        holder.Current,
                        new DelegatingCommand(() => Ioc.Resolve<GameRulesConfig>("Game.Rules.Parse", gameSnapshot.RulesConfig)))
                        .Execute();
                }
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
            for (var i = 0; i < threads.Count; i++)
            {
                if (threads[i].State.ActiveProxies > 0)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
