using App;
using App.Scopes;
using SpaceBattle.Lib;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server
{
    public static class ServerRegisterController
    {
        private static readonly Dictionary<int, Action> InitActions = new()
        {
            [0] = static () => new InitCommand().Execute(),
            [1] = static () => { },
        };

        private static readonly Dictionary<bool, Func<string?, ICommand>> ShutdownStrategies = new()
        {
            [false] = static _ => Ioc.Resolve<ICommand>("Server.Admin.Shutdown.Immediate"),
            [true] = static path => Ioc.Resolve<ICommand>("Server.Admin.Shutdown.Snapshot", path!),
        };

        private static readonly Dictionary<bool, Action<string?>> PluginLoadActions = new()
        {
            [false] = static _ => { },
            [true] = static dir => Ioc.Resolve<ICommand>("Server.Admin.HotReload", dir!).Execute(),
        };

        private static int _iocInitialized;

        public static ServerRuntimeContext Initialize(
            string[] args,
            Action<object>? configureServerScope)
        {
            InitActions[Interlocked.Exchange(ref _iocInitialized, 1)]();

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

            try
            {
                Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
                var rootScope = Ioc.Resolve<object>("IoC.Scope.Current");
                var serverScope = Ioc.Resolve<object>("IoC.Scope.Create", rootScope);
                serverScopeRef = serverScope;

                var serverConnections = new GameConnectionRegistry();
                var serverExceptions = new ServerExceptionRecording();
                var serverOptions = new ServerOptions();
                var emptyCommand = new DelegatingCommand(() => { });
                Func<object[], object> emptyFactory = _ => emptyCommand;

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
                    new RegisterIoCDependencyEndpointGameBase(serverConnections, serverExceptions.Record).Execute();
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
                        Register("Server.Exceptions", _ => serverExceptions);
                        Register(
                            "Exception.Handle",
                            exArgs => new DelegatingCommand(
                                () => serverExceptions.Record((ICommand)exArgs[0], (Exception)exArgs[1])));
                        Register("Endpoint.GameBase.Initializer", _ => endpointGameBaseInitializer);
                        new RegisterIoCDependencyScopeHierarchy(rootScope, endpointGameBaseInitializer).Execute();
                        new RegisterIoCDependencyTransferableGame().Execute();

                        var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                        for (var w = 0; w < serverOptions.WorkerThreadCount; w++)
                        {
                            var worker = Ioc.Resolve<ServerThread>("Server.Thread.Create");
                            runtime.EnsureThreadTracked(worker);
                            worker.Start();
                        }

                        Register(
                            "Server.Admin.HotReload",
                            hrArgs => Ioc.Resolve<ICommand>("Scopes.HotReload", (string)hrArgs[0]));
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
                                ShutdownStrategies[path is not null](path).Execute();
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
                        PluginLoadActions[!string.IsNullOrWhiteSpace(pluginsDir)](pluginsDir);

                        router = Ioc.Resolve<IGameRouter>("Server.Router");
                        isIngressPaused = Ioc.Resolve<Func<bool>>("Server.Ingress.Paused");
                        connections = serverConnections;
                        decoder = Ioc.Resolve<ICommandMessageDecoding>("Endpoint.Message.Decoder");
                        options = Ioc.Resolve<ServerOptions>("Server.Options");
                        serverRuntime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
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
                            new DelegatingCommand(() => Ioc.Resolve<ICommand>("Game.Transfer.Remote", gameId, targetUrl).Execute()))
                            .Execute();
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
                executeMigrateStart);
        }

        public static WebSocketSessionFactory CreateWebSocketSessionFactory(ServerRuntimeContext context) =>
            new WebSocketSessionFactory(context);

        private static string? FindOptionValue(string[] args, string optionName) =>
            Enumerable.Range(0, Math.Max(0, args.Length - 1))
                .Where(i => string.Equals(args[i], optionName, StringComparison.Ordinal))
                .Select(i => (string?)args[i + 1])
                .FirstOrDefault();

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
