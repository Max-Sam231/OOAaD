using App;
using SpaceBattle.Lib;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server
{
    public class RegisterIoCDependencyTransferableGame : ICommand
    {
        private static readonly Dictionary<bool, Action<ServerRuntimeState, ServerThread, TransferableGame, int>> BindRegistryActions =
            new Dictionary<bool, Action<ServerRuntimeState, ServerThread, TransferableGame, int>>
            {
                [true] = static (runtime, thread, created, threadIndex) =>
                    GameProxyFactory.RunOnThreadAndWait(thread, () => runtime.BindRegistryOnThread(created, threadIndex)),
                [false] = static (runtime, _, created, threadIndex) =>
                    runtime.BindRegistryOnThread(created, threadIndex),
            };

        private static readonly Dictionary<bool, Action> RestoreActivationChecks =
            new Dictionary<bool, Action>
            {
                [true] = static () => { },
                [false] = static () => throw new InvalidOperationException("Target ServerThread inbox is full during Game.Restore."),
            };

        private static readonly Dictionary<bool, Action<ServerThread, ICommand>> ScheduleTurnActions =
            new Dictionary<bool, Action<ServerThread, ICommand>>
            {
                [true] = static (thread, turn) => thread.Scheduler.MakeReady(turn),
                [false] = static (_, _) => { },
            };

        private static readonly Dictionary<bool, Func<CommandDescription, CommandDescription>> EnsureIdActions =
            new Dictionary<bool, Func<CommandDescription, CommandDescription>>
            {
                [true] = static description => description,
                [false] = static description => new CommandDescription
                {
                    Id = Guid.NewGuid().ToString("N"),
                    GameId = description.GameId,
                    PlayerId = description.PlayerId,
                    Type = description.Type,
                    GameItemId = description.GameItemId,
                    Step = description.Step,
                    Args = description.Args,
                },
            };

        private static readonly Dictionary<bool, Action<CommandDescription>> JournaledDispatchActions =
            new Dictionary<bool, Action<CommandDescription>>
            {
                [true] = static description =>
                    Ioc.Resolve<ICommand>("Commands.InterpretMessage", description).Execute(),
                [false] = static description =>
                {
                    var item = Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly")
                        .Get(description.GameItemId);
                    Ioc.Resolve<ICommand>(description.Type, item).Execute();
                },
            };

        public static void RegisterQuarantineDefaults()
        {
            RegisterQuarantineDefaults(TimeSpan.FromMilliseconds(200));
        }

        public static void RegisterQuarantineDefaults(TimeSpan duration)
        {
            var delay = QuarantineDelayFactory.CreateTimer();
            Register("Game.Transfer.Quarantine.Duration", _ => duration);
            Register("Game.Transfer.Quarantine.Delay", _ => delay);
            Register("Game.Transfer.Quarantine", ResolveQuarantineCommand);
        }

        public void Execute()
        {
            var hostScopeObj = Ioc.Resolve<object>("IoC.Scope.Current");
            var hostScope = (IDictionary<string, Func<object[], object>>)hostScopeObj;
            var runtime = new ServerRuntimeState();
            var fileStore = SnapshotFileStoreFactory.CreateAtomic();
            var transport = TransferTransportFactory.CreateDefault(TimeSpan.FromSeconds(10));
            var defaultDelay = QuarantineDelayFactory.CreateTimer();
            var defaultDuration = TimeSpan.FromMilliseconds(200);

            hostScope.TryAdd("Game.Transfer.Quarantine.Duration", _ => defaultDuration);
            hostScope.TryAdd("Game.Transfer.Quarantine.Delay", _ => defaultDelay);
            hostScope.TryAdd("Game.Transfer.Quarantine", ResolveQuarantineCommand);

            Register("Server.Runtime.State", _ => runtime);
            Register("Game.Transfer.Transport", _ => transport);
            Register("Server.Snapshot.Store", _ => fileStore);

            Register("Game.Create.Transferable", args =>
            {
                var thread = (ServerThread)args[0];
                var commandLimit = (int)args[1];
                var rules = (string)args[2];
                var gameId = args.Length >= 5 ? (string)args[3] : Guid.NewGuid().ToString("N");
                var rulesConfig = args.Length >= 5 ? (string)args[4] : "";
                var snapshot = new GameSnapshot
                {
                    GameId = gameId,
                    Rules = rules,
                    RulesConfig = rulesConfig,
                    CommandLimit = commandLimit,
                };

                var router = ResolveOptionalRouter(hostScope);
                var created = CreateInternal(hostScope, runtime, router, thread, snapshot, restoring: false);
                var threadIndex = runtime.EnsureThreadTracked(thread);
                BindRegistryActions[thread.IsRunning](runtime, thread, created, threadIndex);

                runtime.PublishRoute(created, threadIndex, router);
                return created;
            });

            Register("Game.Restore.Staged", args =>
            {
                var snapshot = GameSnapshotSerializer.Deserialize((string)args[0]);
                var targetThread = (ServerThread)args[1];
                var router = ResolveOptionalRouter(hostScope);
                return CreateInternal(hostScope, runtime, router, targetThread, snapshot, restoring: true);
            });

            Register("Game.Restore", args =>
            {
                var restored = Ioc.Resolve<TransferableGame>("Game.Restore.Staged", args[0], args[1]);
                var targetThread = (ServerThread)args[1];
                var router = ResolveOptionalRouter(hostScope);

                RestoreActivationChecks[targetThread.TryReceive(new DelegatingCommand(restored.ActivateOnTargetThread))]();

                var threadIndex = runtime.EnsureThreadTracked(targetThread);
                runtime.PublishRoute(restored, threadIndex, router);

                return restored;
            });

            Register("Game.Command.Send", args =>
            {
                var game = (TransferableGame)args[0];
                var description = new CommandDescription
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Type = (string)args[1],
                    GameItemId = (int)args[2],
                };

                return new DelegatingCommand(() => game.Sending.Send(description));
            });

            Register("Game.Transfer.Step", args =>
                new TransferGameCommand((TransferableGame)args[0], (ServerThread)args[1]));

            Register("Game.Transfer", args =>
            {
                var game = (TransferableGame)args[0];
                var target = (ServerThread)args[1];

                return new DelegatingCommand(() =>
                {
                    var origin = GameProxyFactory.ResolveActiveTransferOrigin(game);
                    origin.Thread.Receive(new TransferGameCommand(origin, target));
                });
            });

            Register("Game.Transfer.Remote", args =>
                new MigrateGameToRemoteCommand(
                    (string)args[0],
                    (string)args[1],
                    runtime,
                    Ioc.Resolve<IGameRouter>("Server.Router"),
                    Ioc.Resolve<IGameTransferTransport>("Game.Transfer.Transport"),
                    hostScopeObj));

            Register("Server.Snapshot.Capture", args =>
                new CaptureServerSnapshotCommand((string)args[0], runtime));

            Register("Server.Snapshot.Restore", args =>
                new RestoreServerFromSnapshotCommand(
                    (string)args[0],
                    runtime,
                    Ioc.Resolve<IGameRouter>("Server.Router")));
        }

        private static object ResolveQuarantineCommand(object[] args)
        {
            var delay = Ioc.Resolve<IQuarantineDelay>("Game.Transfer.Quarantine.Delay");
            return args.Length == 1
                ? new QuarantineCommand(delay, Ioc.Resolve<TimeSpan>("Game.Transfer.Quarantine.Duration"), (Action)args[0])
                : new QuarantineCommand(delay, (TimeSpan)args[0], (Action)args[1]);
        }

        private static IGameRouter? ResolveOptionalRouter(IDictionary<string, Func<object[], object>> hostScope)
        {
            return hostScope.TryGetValue("Server.Router", out var routerFn)
                ? (IGameRouter)routerFn(Array.Empty<object>())
                : null;
        }

        private static TransferableGame CreateInternal(
            IDictionary<string, Func<object[], object>> hostScope,
            ServerRuntimeState runtime,
            IGameRouter? router,
            ServerThread thread,
            GameSnapshot snapshot,
            bool restoring)
        {
            var parentScope = hostScope.TryGetValue("Server.Scope.Proxy", out var proxyFn)
                ? proxyFn(Array.Empty<object>())
                : hostScope;

            var mode = GameInitializationPolicyFactory.GetInitializationMode(restoring);
            var rulesPolicy = GameInitializationPolicyFactory.GetRulesLoadingPolicy(snapshot.RulesConfig);
            var quantum = new GameQuantumState(snapshot.CommandLimit);
            var rawRepository = new EnumerableGameObjectRepository();
            var journal = new PendingCommandJournal();
            var activeActions = new ActiveActionRegistry();
            var game = new Game();
            var gameScope = Ioc.Resolve<object>("IoC.Scope.Create", parentScope);
            var turn = new GameQuantumCommand(new InSeparateScopeCommand(gameScope, game), quantum, thread.Scheduler);
            var schedulingReceiver = new SchedulingCommandReceiver(game, thread.Scheduler, turn);

            SnapshotValueCodecs codecs = null!;
            GameTransactions transactions = null!;
            GameStepState stepState = null!;
            var rulesVersion = snapshot.RulesVersion;
            var rulesConfig = snapshot.RulesConfig;
            var seenPlayers = new HashSet<string>(StringComparer.Ordinal);
            var players = new List<string>();
            var nextEntityId = mode.GetInitialNextEntityId(snapshot);

            for (var i = 0; i < snapshot.Players.Count; i++)
            {
                seenPlayers.Add(snapshot.Players[i]);
                players.Add(snapshot.Players[i]);
            }

            new InSeparateScopeCommand(
                gameScope,
                new DelegatingCommand(() =>
                {
                    codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs");
                    new RegisterIoCDependencyGameQuantum(quantum).Execute();
                    new RegisterIoCDependencyTransactions(rawRepository, schedulingReceiver).Execute();
                    transactions = Ioc.Resolve<GameTransactions>("Game.Transactions");
                    new RegisterIoCDependencyGameStep().Execute();
                    stepState = Ioc.Resolve<GameStepState>("Game.Step.State");
                    mode.RestoreStep(stepState, snapshot);

                    Register("Game.Actions.Registry", _ => activeActions);
                    new RegisterIoCDependencyGameState(
                        snapshot.GameId,
                        players,
                        snapshot.IsGameOver,
                        snapshot.WinnerPlayerId).Execute();

                    rulesVersion = rulesPolicy.Load(snapshot);

                    foreach (var seededId in rawRepository.Ids)
                    {
                        GameSnapshotBuilder.CollectOwner(rawRepository.Get(seededId), seenPlayers, players);
                    }

                    mode.RestoreItems(rawRepository, snapshot, codecs);

                    foreach (var currentId in rawRepository.Ids)
                    {
                        nextEntityId = Math.Max(nextEntityId, currentId + 1);
                        GameSnapshotBuilder.CollectOwner(rawRepository.Get(currentId), seenPlayers, players);
                    }

                    mode.RestoreWork(
                        snapshot,
                        nextEntityId,
                        codecs,
                        rawRepository,
                        activeActions,
                        journal,
                        game,
                        EnsureId,
                        BuildJournaledCommand);
                })).Execute();

            var localSending = new LocalGameCommandSending(
                schedulingReceiver,
                journal,
                desc => BuildJournaledCommand(desc, journal));

            var normalizedSending = new DelegatingGameCommandSending(desc =>
            {
                localSending.Send(EnsureId(desc));
            });

            var hasInitialWork = snapshot.ActiveActions.Count > 0 || snapshot.Commands.Count > 0;
            TransferableGame transferable = null!;

            Action activateOnThread = () =>
            {
                var idx = runtime.EnsureThreadTracked(thread);
                runtime.BindRegistryOnThread(transferable, idx);
                runtime.PublishRoute(transferable, idx, router);
                ScheduleTurnActions[hasInitialWork](thread, turn);
            };

            var externalSending = new DelegatingGameCommandSending(desc =>
            {
                var withId = EnsureId(desc);
                thread.Receive(new DelegatingCommand(() => transferable.Location.Send(withId)));
            });

            transferable = new TransferableGame(
                snapshot.GameId,
                gameScope,
                thread,
                externalSending,
                normalizedSending,
                activateOnThread,
                journal,
                rawRepository,
                snapshot.Rules,
                rulesVersion,
                rulesConfig,
                snapshot.CommandLimit,
                stepState,
                nextEntityId,
                players,
                snapshot.IsGameOver,
                snapshot.WinnerPlayerId,
                activeActions,
                transactions,
                quantum,
                turn);

            return transferable;
        }

        private static CommandDescription EnsureId(CommandDescription description)
        {
            return EnsureIdActions[!string.IsNullOrEmpty(description.Id)](description);
        }

        private static ICommand BuildJournaledCommand(CommandDescription description, PendingCommandJournal journal)
        {
            return new JournaledCommand(
                new DelegatingCommand(() => JournaledDispatchActions[!string.IsNullOrEmpty(description.GameId)](description)),
                journal,
                description.Id);
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
