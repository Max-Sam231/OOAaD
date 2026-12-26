using App;
using App.Scopes;
using SpaceBattle.Lib;
using SpaceBattle.Server.Api;
using SpaceBattle.Server.Api.Auth;
using SpaceBattle.Server.Api.Controllers;
using SpaceBattle.Server.Api.Metrics;

namespace SpaceBattle.Server
{
    public static class ServerRegisterController
    {
        private static int _iocInitialized;

        public static ServerRuntimeContext Initialize(
            string[] args,
            Action<object>? configureServerScope)
        {
            if (Interlocked.Exchange(ref _iocInitialized, 1) == 0)
            {
                new InitCommand().Execute();
            }

            var previousScope = Ioc.Resolve<object>("IoC.Scope.Current");
            var restoreScope = Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", previousScope);

            IGameRouter router = null!;
            Func<bool> isIngressPaused = null!;
            IGameConnectionRegistry connections = null!;
            ICommandMessageDecoding decoder = null!;
            ServerOptions options = null!;
            ServerRuntimeState serverRuntime = null!;
            object serverScopeRef = null!;
            Action<string> executeHotReload = null!;
            Action<string?> executeShutdown = null!;
            Action<string, string> executeMigrateStart = null!;
            IAuthService authService = null!;
            AuthRequestValidator authValidator = null!;
            ServerMetrics serverMetrics = null!;
            Action<string, IClientMessageSending> enqueueInitialSnapshot = null!;
            Func<IReadOnlyList<GameSummaryDto>> listGames = null!;
            Func<string, GameSummaryDto?> tryGetGame = null!;
            Func<string?, string, int, int, (int StatusCode, string Body)> createGame = null!;
            Func<string?, string, (int StatusCode, string Body)> createGameFromText = null!;
            Func<string, int, (int StatusCode, string Body)> executeMigrateThread = null!;
            Func<ClusterStateDto> getClusterState = null!;

            try
            {
                Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
                var rootScope = Ioc.Resolve<object>("IoC.Scope.Current");
                var serverScope = Ioc.Resolve<object>("IoC.Scope.Create", rootScope);
                serverScopeRef = serverScope;

                var serverConnections = new GameConnectionRegistry();
                var serverExceptions = new ServerExceptionRecording();
                serverMetrics = new ServerMetrics();
                var serverOptions = new ServerOptions
                {
                    RequireAuth = HasFlag(args, "--require-auth"),
                    UsersFilePath = FindOptionValue(args, "--users-file"),
                    AdminUser = FindOptionValue(args, "--admin-user"),
                    AdminPassword = FindOptionValue(args, "--admin-password"),
                };
                var authSecretArg = FindOptionValue(args, "--auth-secret");
                if (!string.IsNullOrWhiteSpace(authSecretArg))
                {
                    serverOptions.AuthSecret = authSecretArg;
                }

                var nodeNameArg = FindOptionValue(args, "--node-name");
                if (!string.IsNullOrWhiteSpace(nodeNameArg))
                {
                    serverOptions.NodeName = nodeNameArg;
                }

                var corsOriginsArg = FindOptionValue(args, "--cors-origins");
                if (!string.IsNullOrWhiteSpace(corsOriginsArg))
                {
                    serverOptions.CorsOrigins = corsOriginsArg
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                }

                var emptyCommand = new DelegatingCommand(() => { });
                Func<object[], object> emptyFactory = _ => emptyCommand;
                Action<ICommand, Exception> recordException = (cmd, ex) =>
                {
                    serverMetrics.IncrementErrors();
                    serverExceptions.Record(cmd, ex);
                };

                var endpointGameBaseInitializer = new DelegatingCommand(() =>
                {
                    new RegisterIoCDependencySnapshotCodecs().Execute();
                    new RegisterIoCDependencyAdapter(typeof(IMovingObject)).Execute();
                    new RegisterIoCDependencyAdapter(typeof(IRotatingObject)).Execute();
                    new RegisterIoCDependencyMoveCommand().Execute();
                    new RegisterIoCDependencyRotateCommand().Execute();
                    new RegisterIoCDependencyCommandInjectable().Execute();
                    new RegisterIoCDependencyMacroCommand().Execute();
                    new RegisterIoCDependencyAuthorizeCommand().Execute();
                    new RegisterIoCDependencyGameRules().Execute();
                    RegisterIoCDependencyTransferableGame.RegisterQuarantineDefaults();
                    Register("Commands.Empty", emptyFactory);
                    new RegisterIoCDependencyEndpointGameBase(serverConnections, recordException).Execute();
                    new RegisterIoCDependencyCollisionMatrix().Execute();
                    new RegisterIoCDependencySectorCollisions().Execute();
                    new RegisterIoCDependencyCollisionOutcomes().Execute();
                    new RegisterIoCDependencyFuelCommands().Execute();
                    new RegisterIoCDependencyCombatCommands().Execute();
                    new RegisterIoCDependencyGameControlCommands().Execute();
                });

                new InSeparateScopeCommand(
                    serverScope,
                    new DelegatingCommand(() =>
                    {
                        new RegisterIoCDependencyEndpoint().Execute();
                        new RegisterIoCDependencyServerThread().Execute();
                        Register("Commands.Empty", emptyFactory);
                        Register("Server.Options", _ => serverOptions);
                        Register("Server.Metrics", _ => serverMetrics);
                        Register("Server.Exceptions", _ => serverExceptions);
                        Register(
                            "Exception.Handle",
                            exArgs => new DelegatingCommand(
                                () => recordException((ICommand)exArgs[0], (Exception)exArgs[1])));
                        Register("Endpoint.GameBase.Initializer", _ => endpointGameBaseInitializer);
                        new RegisterIoCDependencyScopeHierarchy(rootScope, endpointGameBaseInitializer).Execute();
                        new RegisterIoCDependencyTransferableGame().Execute();
                        new RegisterIoCDependencyReplay().Execute();

                        var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                        runtime.Connections = serverConnections;
                        for (var w = 0; w < serverOptions.WorkerThreadCount; w++)
                        {
                            var worker = Ioc.Resolve<ServerThread>("Server.Thread.Create");
                            runtime.EnsureThreadTracked(worker);
                            worker.Start();
                        }

                        Register(
                            "Server.Admin.HotReload",
                            hrArgs => new DelegatingCommand(() =>
                            {
                                Ioc.Resolve<ICommand>("Scopes.HotReload", (string)hrArgs[0]).Execute();
                                serverMetrics.IncrementHotReloads();
                            }));
                        Register(
                            "Server.Admin.Shutdown.Immediate",
                            _ => new DelegatingCommand(() => runtime.StopAllThreads(hard: false)));
                        Register(
                            "Server.Admin.Shutdown.Snapshot",
                            sdArgs => Ioc.Resolve<ICommand>("Server.Snapshot.Capture", (string)sdArgs[0]));
                        Register(
                            "Server.Admin.Shutdown",
                            sdArgs => new DelegatingCommand(() =>
                            {
                                var path = (string?)sdArgs[0];
                                var shutdownCommand = path is null
                                    ? Ioc.Resolve<ICommand>("Server.Admin.Shutdown.Immediate")
                                    : Ioc.Resolve<ICommand>("Server.Admin.Shutdown.Snapshot", path);
                                shutdownCommand.Execute();
                            }));

                        var scopeConfigurator = configureServerScope ?? (static _ => { });
                        var dict = (IDictionary<string, Func<object[], object>>)serverScope;
                        dict["IoC.Register"] = regArgs => new DelegatingCommand(
                            () => dict[(string)regArgs[0]] = (Func<object[], object>)regArgs[1]);
                        try
                        {
                            scopeConfigurator(serverScope);
                        }
                        finally
                        {
                            dict.Remove("IoC.Register");
                        }

                        var pluginsDir = FindOptionValue(args, "--plugins-dir");
                        if (!string.IsNullOrWhiteSpace(pluginsDir))
                        {
                            Ioc.Resolve<ICommand>("Server.Admin.HotReload", pluginsDir).Execute();
                        }

                        router = Ioc.Resolve<IGameRouter>("Server.Router");
                        isIngressPaused = Ioc.Resolve<Func<bool>>("Server.Ingress.Paused");
                        connections = serverConnections;
                        decoder = Ioc.Resolve<ICommandMessageDecoding>("Endpoint.Message.Decoder");
                        options = Ioc.Resolve<ServerOptions>("Server.Options");
                        serverRuntime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                        var scopeHolder = Ioc.Resolve<ScopeParentHolder>("Server.Scope.Holder");

                        var tokenFactory = new HmacTokenFactory(options.AuthSecret, options.TokenLifetime);
                        authService = HmacTokenFactory.CreateStore(
                            tokenFactory,
                            options.UsersFilePath,
                            options.AdminUser,
                            options.AdminPassword);
                        authValidator = HmacTokenFactory.CreateValidator(authService, options.RequireAuth);

                        executeHotReload = dir => new InSeparateScopeCommand(
                            serverScope,
                            new DelegatingCommand(() => Ioc.Resolve<ICommand>("Server.Admin.HotReload", dir).Execute()))
                            .Execute();
                        executeShutdown = snapshotPath => new InSeparateScopeCommand(
                            serverScope,
                            new DelegatingCommand(() => Ioc.Resolve<ICommand>("Server.Admin.Shutdown", snapshotPath!).Execute()))
                            .Execute();
                        executeMigrateStart = (gameId, targetUrl) => new InSeparateScopeCommand(
                            serverScope,
                            new DelegatingCommand(() =>
                            {
                                Ioc.Resolve<ICommand>("Game.Transfer.Remote", gameId, targetUrl).Execute();
                                serverMetrics.IncrementMigrations();
                            }))
                            .Execute();
                        enqueueInitialSnapshot = (gameId, sender) =>
                        {
                            if (!serverRuntime.Games.TryGetValue(gameId, out var entry))
                            {
                                return;
                            }

                            var game = entry.Game;
                            game.Thread.TryReceive(new DelegatingCommand(() =>
                                new InSeparateScopeCommand(
                                    game.Scope,
                                    new DelegatingCommand(() =>
                                    {
                                        var step = Ioc.Resolve<long>("Game.Step.Current");
                                        var payload = Ioc.Resolve<ReadOnlyMemory<byte>>("Game.State.Serialize", gameId, step);
                                        sender.TrySend(payload);
                                    })).Execute()));
                        };
                        listGames = () => serverRuntime.Games.Values
                            .OrderBy(item => item.Game.GameId, StringComparer.Ordinal)
                            .Select(item => BuildGameSummary(item.Game, item.ThreadIndex, serverConnections))
                            .ToList();
                        tryGetGame = gameId => serverRuntime.Games.TryGetValue(gameId, out var item)
                            ? BuildGameSummary(item.Game, item.ThreadIndex, serverConnections)
                            : null;
                        createGame = (gameId, rulesJson, threadIndex, commandLimit) =>
                        {
                            var threads = serverRuntime.GetThreadsSnapshot();
                            if (string.IsNullOrWhiteSpace(rulesJson))
                            {
                                return (StatusCodes.Status400BadRequest, ControlApiRequestBuilder.SerializeError("invalid_rules"));
                            }

                            if (commandLimit <= 0)
                            {
                                return (StatusCodes.Status400BadRequest, ControlApiRequestBuilder.SerializeError("invalid_command_limit"));
                            }

                            if (threadIndex < 0 || threadIndex >= threads.Length)
                            {
                                return (StatusCodes.Status400BadRequest, ControlApiRequestBuilder.SerializeError("invalid_thread_index"));
                            }

                            var normalizedGameId = string.IsNullOrWhiteSpace(gameId)
                                ? Guid.NewGuid().ToString("N")
                                : gameId.Trim();
                            if (serverRuntime.Games.ContainsKey(normalizedGameId))
                            {
                                return (StatusCodes.Status409Conflict, ControlApiRequestBuilder.SerializeError("game_exists"));
                            }

                            var result = (StatusCodes.Status201Created, "");
                            new InSeparateScopeCommand(
                                serverScope,
                                new DelegatingCommand(() =>
                                {
                                    try
                                    {
                                        new InSeparateScopeCommand(
                                            scopeHolder.Current,
                                            new DelegatingCommand(() => Ioc.Resolve<GameRulesConfig>("Game.Rules.Parse", rulesJson)))
                                            .Execute();
                                    }
                                    catch (Exception)
                                    {
                                        result = (StatusCodes.Status400BadRequest, ControlApiRequestBuilder.SerializeError("invalid_rules"));
                                        return;
                                    }

                                    var createdGame = Ioc.Resolve<TransferableGame>(
                                        "Game.Create.Transferable",
                                        threads[threadIndex],
                                        commandLimit,
                                        "Custom",
                                        normalizedGameId,
                                        rulesJson);
                                    Ioc.Resolve<ICommand>("Replay.Start", createdGame).Execute();

                                    result = (
                                        StatusCodes.Status201Created,
                                        ControlApiRequestBuilder.SerializeJson(new Dictionary<string, object>(StringComparer.Ordinal)
                                        {
                                            ["game_id"] = normalizedGameId,
                                            ["thread_index"] = threadIndex,
                                        }));
                                })).Execute();

                            return result;
                        };
                        createGameFromText = (gameId, rulesText) =>
                        {
                            if (string.IsNullOrWhiteSpace(rulesText))
                            {
                                return (StatusCodes.Status400BadRequest, ControlApiRequestBuilder.SerializeError("invalid_rules"));
                            }

                            string rulesJson = "";
                            var translated = true;
                            new InSeparateScopeCommand(
                                scopeHolder.Current,
                                new DelegatingCommand(() =>
                                {
                                    try
                                    {
                                        rulesJson = Ioc.Resolve<string>("Game.Rules.TextToJson", rulesText);
                                    }
                                    catch (Exception)
                                    {
                                        translated = false;
                                    }
                                })).Execute();

                            if (!translated)
                            {
                                return (StatusCodes.Status400BadRequest, ControlApiRequestBuilder.SerializeError("invalid_rules"));
                            }

                            var created = createGame(gameId, rulesJson, 0, 100);
                            if (created.StatusCode != StatusCodes.Status201Created)
                            {
                                return created;
                            }

                            var createdId = string.IsNullOrWhiteSpace(gameId)
                                ? System.Text.Json.JsonDocument.Parse(created.Body).RootElement.GetProperty("game_id").GetString()!
                                : gameId.Trim();
                            return (
                                StatusCodes.Status201Created,
                                ControlApiRequestBuilder.SerializeJson(new Dictionary<string, object>(StringComparer.Ordinal)
                                {
                                    ["game_id"] = createdId,
                                    ["rules_json"] = rulesJson,
                                    ["thread_index"] = 0,
                                }));
                        };
                        executeMigrateThread = (gameId, targetThreadIndex) =>
                        {
                            if (!serverRuntime.Games.TryGetValue(gameId, out var entry))
                            {
                                return (StatusCodes.Status404NotFound, ControlApiRequestBuilder.SerializeError("game_not_found"));
                            }

                            var threads = serverRuntime.GetThreadsSnapshot();
                            if (targetThreadIndex < 0 || targetThreadIndex >= threads.Length)
                            {
                                return (StatusCodes.Status400BadRequest, ControlApiRequestBuilder.SerializeError("invalid_thread_index"));
                            }

                            var origin = GameProxyFactory.ResolveActiveTransferOrigin(entry.Game);
                            var targetThread = threads[targetThreadIndex];
                            new InSeparateScopeCommand(
                                serverScope,
                                new DelegatingCommand(() =>
                                    GameProxyFactory.RunOnThreadAndWait(
                                        origin.Thread,
                                        () => Ioc.Resolve<ICommand>("Game.Transfer.Step", origin, targetThread).Execute())))
                                .Execute();
                            serverMetrics.IncrementMigrations();

                            return (
                                StatusCodes.Status200OK,
                                ControlApiRequestBuilder.SerializeJson(new Dictionary<string, object>(StringComparer.Ordinal)
                                {
                                    ["status"] = "transferred",
                                    ["game_id"] = gameId,
                                    ["target_thread_index"] = targetThreadIndex,
                                }));
                        };
                        getClusterState = () =>
                        {
                            var threads = serverRuntime.GetThreadsSnapshot();
                            var gamesByThread = new Dictionary<int, List<string>>();
                            for (var i = 0; i < threads.Length; i++)
                            {
                                gamesByThread[i] = new List<string>();
                            }

                            foreach (var pair in serverRuntime.Games.Values)
                            {
                                gamesByThread[pair.ThreadIndex].Add(pair.Game.GameId);
                            }

                            var threadDtos = new List<ClusterThreadStateDto>(threads.Length);
                            for (var i = 0; i < threads.Length; i++)
                            {
                                var threadGames = gamesByThread[i];
                                threadGames.Sort(StringComparer.Ordinal);
                                threadDtos.Add(new ClusterThreadStateDto
                                {
                                    Index = i,
                                    QueueDepth = threads[i].QueueDepth,
                                    ActiveProxies = threads[i].State.ActiveProxies,
                                    Games = threadGames,
                                });
                            }

                            return new ClusterStateDto
                            {
                                NodeName = options.NodeName,
                                ScopeVersion = scopeHolder.Version,
                                IngressPaused = isIngressPaused(),
                                Threads = threadDtos,
                                RecentExceptions = serverExceptions.Snapshot().Select(ex => ex.Message).ToList(),
                            };
                        };
                    })).Execute();
            }
            finally
            {
                restoreScope.Execute();
            }

            return new ServerRuntimeContext(
                router,
                isIngressPaused,
                connections,
                decoder,
                options,
                serverRuntime,
                serverScopeRef,
                executeHotReload,
                executeShutdown,
                executeMigrateStart,
                authService,
                authValidator,
                serverMetrics,
                enqueueInitialSnapshot,
                listGames,
                tryGetGame,
                createGame,
                createGameFromText,
                executeMigrateThread,
                getClusterState);
        }

        public static WebSocketSessionFactory CreateWebSocketSessionFactory(ServerRuntimeContext context) =>
            new WebSocketSessionFactory(context);

        private static GameSummaryDto BuildGameSummary(
            TransferableGame game,
            int threadIndex,
            IGameConnectionRegistry connections)
        {
            return new GameSummaryDto
            {
                GameId = game.GameId,
                ThreadIndex = threadIndex,
                RulesVersion = game.RulesVersion,
                CurrentStep = game.CurrentStep,
                ConnectionsCount = connections.GetConnectionCount(game.GameId),
                Status = game.IsGameOver ? "finished" : "running",
            };
        }

        private static bool HasFlag(string[] args, string flagName)
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flagName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string? FindOptionValue(string[] args, string optionName)
        {
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], optionName, StringComparison.Ordinal))
                {
                    return args[i + 1];
                }
            }

            return null;
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
