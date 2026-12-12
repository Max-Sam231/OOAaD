using System.Text.Json;
using App;

namespace SpaceBattle.Lib
{
    public static class MatchReplayBuilder
    {
        private static readonly ICommand NoopCommand = new DelegatingCommand(static () => { });

        public static MatchReplay Build(
            GameSnapshot initialSnapshot,
            IReadOnlyList<CommandDescription> commands)
        {
            ArgumentNullException.ThrowIfNull(initialSnapshot);
            ArgumentNullException.ThrowIfNull(commands);

            return new MatchReplay
            {
                SchemaVersion = 1,
                InitialSnapshot = initialSnapshot,
                Commands = new List<CommandDescription>(commands),
            };
        }

        public static void AttachToGame(TransferableGame game, IMatchReplayRegistry registry)
        {
            ArgumentNullException.ThrowIfNull(game);
            ArgumentNullException.ThrowIfNull(registry);

            Action attach = () =>
            {
                new InSeparateScopeCommand(
                    game.Scope,
                    new DelegatingCommand(() =>
                    {
                        var codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs");
                        var initialSnapshot = GameSnapshotBuilder.Build(game, codecs);
                        var recorder = new TransactionalReplayRecorder(initialSnapshot);
                        game.Transactions.RegisterParticipant(recorder);

                        var scopeDict = (IDictionary<string, Func<object[], object>>)game.Scope;
                        scopeDict["Game.Message.Authorize"] = authArgs =>
                        {
                            var innerCommand = (ICommand)authArgs[0];
                            var message = (CommandDescription)authArgs[1];
                            var authorized = string.IsNullOrEmpty(message.PlayerId)
                                ? innerCommand
                                : Ioc.Resolve<ICommand>(
                                    "Commands.Authorize",
                                    innerCommand,
                                    message.PlayerId,
                                    Ioc.Resolve<string>("Game.Item.Owner", authArgs[2]));
                            return new RecordMessageCommand(authorized, message, recorder);
                        };

                        registry.Register(game.GameId, recorder);
                    })).Execute();
            };

            if (game.Thread.IsRunning)
            {
                GameProxyFactory.RunOnThreadAndWait(game.Thread, attach);
                return;
            }

            attach();
        }

        public static GameSnapshot ReplayToSnapshot(
            MatchReplay replay,
            long? toStep,
            string? rulesConfigOverride,
            object proxyScope)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ArgumentNullException.ThrowIfNull(proxyScope);

            var initial = replay.InitialSnapshot;
            if (toStep.HasValue && toStep.Value < initial.CurrentStep)
            {
                throw new ArgumentOutOfRangeException(nameof(toStep));
            }

            var rawRepository = new EnumerableGameObjectRepository();
            var noopReceiver = new DelegatingCommandReceiver(static _ => { });
            var quantum = new GameQuantumState(initial.CommandLimit);
            var replayScope = Ioc.Resolve<object>("IoC.Scope.Create", proxyScope);
            GameSnapshot result = null!;

            new InSeparateScopeCommand(
                replayScope,
                new DelegatingCommand(() =>
                {
                    var codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs");
                    new RegisterIoCDependencyGameQuantum(quantum).Execute();
                    new RegisterIoCDependencyTransactions(rawRepository, noopReceiver).Execute();
                    new RegisterIoCDependencyGameStep().Execute();
                    var stepState = Ioc.Resolve<GameStepState>("Game.Step.State");
                    stepState.Restore(initial.CurrentStep);

                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Game.State.Broadcast",
                        (Func<object[], object>)(_ => NoopCommand)).Execute();

                    var effectiveRulesConfig = !string.IsNullOrWhiteSpace(rulesConfigOverride)
                        ? rulesConfigOverride
                        : initial.RulesConfig;
                    var effectiveRulesVersion = initial.RulesVersion;

                    if (!string.IsNullOrEmpty(effectiveRulesConfig))
                    {
                        var parsed = Ioc.Resolve<GameRulesConfig>("Game.Rules.Parse", effectiveRulesConfig);
                        Ioc.Resolve<ICommand>("Game.Rules.Apply", parsed).Execute();
                        effectiveRulesVersion = parsed.Version;
                    }
                    else
                    {
                        Ioc.Resolve<ICommand>("Game.Rules." + initial.Rules).Execute();
                    }

                    RestoreItems(rawRepository, initial.Items, codecs);

                    var seenPlayers = new HashSet<string>(StringComparer.Ordinal);
                    var players = new List<string>();
                    for (var i = 0; i < initial.Players.Count; i++)
                    {
                        seenPlayers.Add(initial.Players[i]);
                        players.Add(initial.Players[i]);
                    }

                    var nextEntityId = initial.NextEntityId;
                    foreach (var currentId in rawRepository.Ids)
                    {
                        nextEntityId = Math.Max(nextEntityId, currentId + 1);
                        GameSnapshotBuilder.CollectOwner(rawRepository.Get(currentId), seenPlayers, players);
                    }

                    Ioc.Resolve<ICommand>("Game.State.Reindex", nextEntityId).Execute();

                    for (var i = 0; i < replay.Commands.Count; i++)
                    {
                        if (toStep.HasValue && stepState.CurrentStep >= toStep.Value)
                        {
                            break;
                        }

                        Ioc.Resolve<ICommand>("Commands.InterpretMessage", replay.Commands[i]).Execute();
                    }

                    var items = new Dictionary<int, Dictionary<string, Dictionary<string, JsonElement>>>();
                    foreach (var currentId in rawRepository.Ids)
                    {
                        var item = rawRepository.Get(currentId);
                        items[currentId] = WriteItem(item, codecs);
                        nextEntityId = Math.Max(nextEntityId, currentId + 1);
                        GameSnapshotBuilder.CollectOwner(item, seenPlayers, players);
                    }

                    result = new GameSnapshot
                    {
                        SchemaVersion = 2,
                        GameId = initial.GameId,
                        RulesVersion = effectiveRulesVersion,
                        Rules = initial.Rules,
                        RulesConfig = effectiveRulesConfig,
                        CurrentStep = stepState.CurrentStep,
                        NextEntityId = nextEntityId,
                        CommandLimit = initial.CommandLimit,
                        Players = players,
                        IsGameOver = initial.IsGameOver,
                        WinnerPlayerId = initial.WinnerPlayerId,
                        Items = items,
                        ActiveActions = new List<ActiveActionDescriptor>(initial.ActiveActions),
                        Commands = new List<CommandDescription>(),
                    };
                })).Execute();

            return result;
        }

        public static TransferableGame BranchToLiveGame(
            MatchReplay replay,
            long? toStep,
            string newGameId,
            string? rulesConfigOverride,
            object serverScope)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ArgumentException.ThrowIfNullOrWhiteSpace(newGameId);
            ArgumentNullException.ThrowIfNull(serverScope);

            TransferableGame branched = null!;
            new InSeparateScopeCommand(
                serverScope,
                new DelegatingCommand(() =>
                {
                    var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                    var proxyScope = Ioc.Resolve<object>("Server.Scope.Proxy");
                    if (runtime.Games.ContainsKey(newGameId))
                    {
                        throw new InvalidOperationException($"Game '{newGameId}' already exists.");
                    }

                    var rewound = ReplayToSnapshot(replay, toStep, rulesConfigOverride, proxyScope);
                    branched = RestoreBranchedSnapshot(rewound, newGameId, runtime);
                })).Execute();

            return branched;
        }

        public static TransferableGame RestoreBranchedSnapshot(
            GameSnapshot rewound,
            string newGameId,
            ServerRuntimeState runtime)
        {
            var branchedSnapshot = new GameSnapshot
            {
                SchemaVersion = 2,
                GameId = newGameId,
                RulesVersion = rewound.RulesVersion,
                Rules = rewound.Rules,
                RulesConfig = rewound.RulesConfig,
                CurrentStep = rewound.CurrentStep,
                NextEntityId = rewound.NextEntityId,
                CommandLimit = rewound.CommandLimit,
                Players = new List<string>(rewound.Players),
                IsGameOver = rewound.IsGameOver,
                WinnerPlayerId = rewound.WinnerPlayerId,
                Items = rewound.Items,
                ActiveActions = rewound.ActiveActions,
                Commands = new List<CommandDescription>(),
            };

            var threads = runtime.GetThreadsSnapshot();
            var targetIndex = (StringComparer.Ordinal.GetHashCode(newGameId) & int.MaxValue) % threads.Length;
            var snapshotJson = GameSnapshotSerializer.Serialize(branchedSnapshot);
            var branched = Ioc.Resolve<TransferableGame>("Game.Restore", snapshotJson, threads[targetIndex]);
            Ioc.Resolve<ICommand>("Replay.Start", branched).Execute();
            return branched;
        }

        private static void RestoreItems(
            EnumerableGameObjectRepository rawRepository,
            Dictionary<int, Dictionary<string, Dictionary<string, JsonElement>>> snapshotItems,
            SnapshotValueCodecs codecs)
        {
            var toRemove = new List<int>();
            foreach (var existingId in rawRepository.Ids)
            {
                if (!snapshotItems.ContainsKey(existingId))
                {
                    toRemove.Add(existingId);
                }
            }

            for (var i = 0; i < toRemove.Count; i++)
            {
                rawRepository.Remove(toRemove[i]);
            }

            foreach (var pair in snapshotItems)
            {
                var restoredProps = GameSnapshotBuilder.ReadItem(pair.Value, codecs);
                if (rawRepository.Contains(pair.Key))
                {
                    var merged = new Dictionary<string, object>(StringComparer.Ordinal);
                    foreach (var existingProp in rawRepository.Get(pair.Key))
                    {
                        if (!codecs.TryWrite(existingProp.Value, out _))
                        {
                            merged[existingProp.Key] = existingProp.Value;
                        }
                    }

                    foreach (var prop in restoredProps)
                    {
                        merged[prop.Key] = prop.Value;
                    }

                    rawRepository.Set(
                        pair.Key,
                        Ioc.Resolve<IDictionary<string, object>>("Game.Item.Create", merged));
                }
                else
                {
                    rawRepository.Set(
                        pair.Key,
                        Ioc.Resolve<IDictionary<string, object>>("Game.Item.Create", restoredProps));
                }
            }
        }

        private static Dictionary<string, Dictionary<string, JsonElement>> WriteItem(
            IDictionary<string, object> item,
            SnapshotValueCodecs codecs)
        {
            var written = new Dictionary<string, Dictionary<string, JsonElement>>();
            foreach (var property in item)
            {
                if (codecs.TryWrite(property.Value, out var value))
                {
                    written[property.Key] = value;
                }
            }

            return written;
        }
    }
}
