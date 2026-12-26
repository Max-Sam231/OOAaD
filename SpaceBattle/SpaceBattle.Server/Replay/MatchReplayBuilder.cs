using System.Text.Json;
using App;
using SpaceBattle.Lib;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server
{
    public static class MatchReplayBuilder
    {
        private const string DemoRulesJson =
            "{\"version\":\"1.0.0\",\"entities\":[" +
            "{\"id\":1,\"properties\":{\"OwnerId\":{\"type\":\"System.String\",\"value\":\"alpha\"},\"Position\":{\"type\":\"SpaceBattle.Lib.Vector\",\"value\":[-14,-4]},\"Angle\":{\"type\":\"SpaceBattle.Lib.Angle\",\"value\":[0,8]},\"Speed\":{\"type\":\"System.Int32\",\"value\":4},\"AngularVelocity\":{\"type\":\"SpaceBattle.Lib.Angle\",\"value\":[1,8]}}}," +
            "{\"id\":2,\"properties\":{\"OwnerId\":{\"type\":\"System.String\",\"value\":\"nova\"},\"Position\":{\"type\":\"SpaceBattle.Lib.Vector\",\"value\":[14,4]},\"Angle\":{\"type\":\"SpaceBattle.Lib.Angle\",\"value\":[4,8]},\"Speed\":{\"type\":\"System.Int32\",\"value\":4},\"AngularVelocity\":{\"type\":\"SpaceBattle.Lib.Angle\",\"value\":[1,8]}}}," +
            "{\"id\":3,\"properties\":{\"OwnerId\":{\"type\":\"System.String\",\"value\":\"alpha\"},\"Position\":{\"type\":\"SpaceBattle.Lib.Vector\",\"value\":[-12,8]},\"Angle\":{\"type\":\"SpaceBattle.Lib.Angle\",\"value\":[7,8]},\"Speed\":{\"type\":\"System.Int32\",\"value\":3},\"AngularVelocity\":{\"type\":\"SpaceBattle.Lib.Angle\",\"value\":[1,8]}}}" +
            "],\"actions\":{" +
            "\"Move\":{\"steps\":[\"Commands.Move\"],\"order\":[]}," +
            "\"Rotate\":{\"steps\":[\"Commands.Rotate\"],\"order\":[]}," +
            "\"TurnAndBurn\":{\"steps\":[\"Commands.Rotate\",\"Commands.Move\"],\"order\":[\"Commands.Rotate before Commands.Move\"]}" +
            "}}";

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
                            var policyKey = string.IsNullOrEmpty(message.PlayerId)
                                ? "Game.Message.Authorize.Anonymous"
                                : "Game.Message.Authorize.Owner";
                            var authorized = Ioc.Resolve<IMessageAuthorizationPolicy>(policyKey)
                                .Authorize(innerCommand, message, authArgs[2]);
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
            var response = ReplayToFrames(replay, toStep, rulesConfigOverride, proxyScope);
            return response.Frames[^1].Snapshot;
        }

        public static ReplayFramesResponse ReplayToFrames(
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
            var frames = new List<ReplayFrame>();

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
                        "Game.Actions.Registry",
                        (Func<object[], object>)(_ => new ActiveActionRegistry())).Execute();
                    new RegisterIoCDependencyGameState(initial.GameId, initial.Players, initial.IsGameOver, initial.WinnerPlayerId).Execute();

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

                    frames.Add(new ReplayFrame
                    {
                        Step = stepState.CurrentStep,
                        Command = null,
                        Snapshot = BuildFrameSnapshot(
                            initial,
                            rawRepository,
                            codecs,
                            effectiveRulesVersion,
                            effectiveRulesConfig,
                            stepState.CurrentStep,
                            seenPlayers,
                            players,
                            ref nextEntityId),
                    });

                    for (var i = 0; i < replay.Commands.Count; i++)
                    {
                        if (toStep.HasValue && stepState.CurrentStep >= toStep.Value)
                        {
                            break;
                        }

                        var command = replay.Commands[i];
                        Ioc.Resolve<ICommand>("Commands.InterpretMessage", command).Execute();
                        frames.Add(new ReplayFrame
                        {
                            Step = stepState.CurrentStep,
                            Command = command,
                            Snapshot = BuildFrameSnapshot(
                                initial,
                                rawRepository,
                                codecs,
                                effectiveRulesVersion,
                                effectiveRulesConfig,
                                stepState.CurrentStep,
                                seenPlayers,
                                players,
                                ref nextEntityId),
                        });
                    }
                })).Execute();

            return new ReplayFramesResponse { Frames = frames };
        }

        public static MatchReplay CreateDemoReplay(object proxyScope, IMatchReplayRegistry registry)
        {
            ArgumentNullException.ThrowIfNull(proxyScope);
            ArgumentNullException.ThrowIfNull(registry);

            var rawRepository = new EnumerableGameObjectRepository();
            var noopReceiver = new DelegatingCommandReceiver(static _ => { });
            var quantum = new GameQuantumState(8);
            var demoScope = Ioc.Resolve<object>("IoC.Scope.Create", proxyScope);
            GameSnapshot initialSnapshot = null!;

            new InSeparateScopeCommand(
                demoScope,
                new DelegatingCommand(() =>
                {
                    var codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs");
                    new RegisterIoCDependencyGameQuantum(quantum).Execute();
                    new RegisterIoCDependencyTransactions(rawRepository, noopReceiver).Execute();
                    new RegisterIoCDependencyGameStep().Execute();
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Game.Actions.Registry",
                        (Func<object[], object>)(_ => new ActiveActionRegistry())).Execute();
                    new RegisterIoCDependencyGameState("demo-match", Array.Empty<string>(), false, null).Execute();

                    var parsed = Ioc.Resolve<GameRulesConfig>("Game.Rules.Parse", DemoRulesJson);
                    Ioc.Resolve<ICommand>("Game.Rules.Apply", parsed).Execute();

                    var seenPlayers = new HashSet<string>(StringComparer.Ordinal);
                    var players = new List<string>();
                    var nextEntityId = 1;
                    var seedSnapshot = new GameSnapshot
                    {
                        SchemaVersion = 2,
                        GameId = "demo-match",
                        RulesVersion = parsed.Version,
                        Rules = "demo",
                        RulesConfig = DemoRulesJson,
                        CurrentStep = 0,
                        NextEntityId = 4,
                        CommandLimit = 8,
                    };

                    initialSnapshot = BuildFrameSnapshot(
                        seedSnapshot,
                        rawRepository,
                        codecs,
                        parsed.Version,
                        DemoRulesJson,
                        0,
                        seenPlayers,
                        players,
                        ref nextEntityId);
                })).Execute();

            var recorder = new TransactionalReplayRecorder(initialSnapshot);
            var script = new (string Player, string Type, int ItemId)[]
            {
                ("alpha", "Macro.Move", 1),
                ("nova", "Macro.Move", 2),
                ("alpha", "Macro.Move", 3),
                ("alpha", "Macro.TurnAndBurn", 1),
                ("nova", "Macro.TurnAndBurn", 2),
                ("alpha", "Macro.Move", 3),
                ("alpha", "Macro.Move", 1),
                ("nova", "Macro.Move", 2),
                ("alpha", "Macro.TurnAndBurn", 3),
                ("alpha", "Macro.TurnAndBurn", 1),
                ("nova", "Macro.TurnAndBurn", 2),
                ("alpha", "Macro.Move", 3),
                ("alpha", "Macro.Move", 1),
                ("nova", "Macro.Move", 2),
                ("alpha", "Macro.Rotate", 1),
                ("nova", "Macro.TurnAndBurn", 2),
            };

            for (var i = 0; i < script.Length; i++)
            {
                recorder.Record(new CommandDescription
                {
                    Id = "demo-" + i,
                    GameId = "demo-match",
                    PlayerId = script[i].Player,
                    Type = script[i].Type,
                    GameItemId = script[i].ItemId,
                    Step = i,
                });
            }

            registry.Register("demo-match", recorder);
            return recorder.BuildReplay();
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

        private static GameSnapshot BuildFrameSnapshot(
            GameSnapshot initial,
            EnumerableGameObjectRepository rawRepository,
            SnapshotValueCodecs codecs,
            string effectiveRulesVersion,
            string effectiveRulesConfig,
            long currentStep,
            HashSet<string> seenPlayers,
            List<string> players,
            ref int nextEntityId)
        {
            var items = new Dictionary<int, Dictionary<string, Dictionary<string, JsonElement>>>();
            foreach (var currentId in rawRepository.Ids)
            {
                var item = rawRepository.Get(currentId);
                items[currentId] = WriteItem(item, codecs);
                nextEntityId = Math.Max(nextEntityId, currentId + 1);
                GameSnapshotBuilder.CollectOwner(item, seenPlayers, players);
            }

            return new GameSnapshot
            {
                SchemaVersion = 2,
                GameId = initial.GameId,
                RulesVersion = effectiveRulesVersion,
                Rules = initial.Rules,
                RulesConfig = effectiveRulesConfig,
                CurrentStep = currentStep,
                NextEntityId = nextEntityId,
                CommandLimit = initial.CommandLimit,
                Players = new List<string>(players),
                IsGameOver = initial.IsGameOver,
                WinnerPlayerId = initial.WinnerPlayerId,
                Items = items,
                ActiveActions = new List<ActiveActionDescriptor>(initial.ActiveActions),
                Commands = new List<CommandDescription>(),
            };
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
                if (rawRepository.Ids.Contains(pair.Key))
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
