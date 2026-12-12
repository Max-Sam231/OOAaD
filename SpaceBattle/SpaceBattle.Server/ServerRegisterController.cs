using App;
using App.Scopes;
using SpaceBattle.Lib;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server
{
    public static class ServerRegisterController
    {
        public static ServerRuntimeContext Initialize(
            string[] args,
            Action<object>? configureServerScope)
        {
            new InitCommand().Execute();
            var previousScope = Ioc.Resolve<object>("IoC.Scope.Current");
            var restoreScope = Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", previousScope);

            IGameRouter router = null!;
            Func<bool> isIngressPaused = null!;
            IGameConnectionRegistry connections = null!;
            ICommandMessageDecoding decoder = null!;
            ServerOptions options = null!;
            Action<string> executeHotReload = null!;
            Action<string?> executeShutdown = null!;

            try
            {
                Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
                var rootScope = Ioc.Resolve<object>("IoC.Scope.Current");
                var serverScope = Ioc.Resolve<object>("IoC.Scope.Create", rootScope);

                var serverConnections = new GameConnectionRegistry();
                var serverExceptions = new ServerExceptionRecording();
                var serverOptions = new ServerOptions();
                var emptyCommand = new DelegatingCommand(() => { });
                Func<object[], object> emptyFactory = _ => emptyCommand;

                var endpointGameBaseInitializer = new DelegatingCommand(() =>
                {
                    new RegisterIoCDependencySnapshotCodecs().Execute();
                    new RegisterIoCDependencyMacroCommand().Execute();
                    new RegisterIoCDependencyAuthorizeCommand().Execute();
                    new RegisterIoCDependencyGameRules().Execute();
                    Register("Commands.Empty", emptyFactory);
                    new RegisterIoCDependencyEndpointGameBase(serverConnections, serverExceptions.Record).Execute();
                });

                new InSeparateScopeCommand(
                    serverScope,
                    new DelegatingCommand(() =>
                    {
                        new RegisterIoCDependencyServerThread().Execute();
                        new RegisterIoCDependencyEndpoint().Execute();
                        Register("Commands.Empty", emptyFactory);
                        Register("Server.Options", _ => serverOptions);
                        Register("Server.Exceptions", _ => serverExceptions);
                        Register(
                            "Exception.Handle",
                            exArgs => new DelegatingCommand(
                                () => serverExceptions.Record((ICommand)exArgs[0], (Exception)exArgs[1])));
                        Register("Endpoint.GameBase.Initializer", _ => endpointGameBaseInitializer);
                        new RegisterIoCDependencyScopeHierarchy(rootScope, endpointGameBaseInitializer).Execute();
                        Register(
                            "Server.Admin.HotReload",
                            hrArgs => Ioc.Resolve<ICommand>("Scopes.HotReload", (string)hrArgs[0]));
                        Register(
                            "Server.Admin.Shutdown",
                            _ => Ioc.Resolve<ICommand>("Commands.Empty"));

                        if (configureServerScope != null)
                        {
                            var dict = (IDictionary<string, Func<object[], object>>)serverScope;
                            dict["IoC.Register"] = regArgs => new DelegatingCommand(
                                () => dict[(string)regArgs[0]] = (Func<object[], object>)regArgs[1]);
                            try
                            {
                                configureServerScope(serverScope);
                            }
                            finally
                            {
                                dict.Remove("IoC.Register");
                            }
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
                        executeHotReload = dir => new InSeparateScopeCommand(
                            serverScope,
                            new DelegatingCommand(() => Ioc.Resolve<ICommand>("Server.Admin.HotReload", dir).Execute()))
                            .Execute();
                        executeShutdown = snapshotPath => new InSeparateScopeCommand(
                            serverScope,
                            new DelegatingCommand(() => Ioc.Resolve<ICommand>("Server.Admin.Shutdown", snapshotPath!).Execute()))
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
                executeHotReload,
                executeShutdown);
        }

        public static WebSocketSessionFactory CreateWebSocketSessionFactory(ServerRuntimeContext context) =>
            new WebSocketSessionFactory(context);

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
