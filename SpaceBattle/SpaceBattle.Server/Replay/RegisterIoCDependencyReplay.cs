using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public sealed class RegisterIoCDependencyReplay : ICommand
    {
        public void Execute()
        {
            var hostScopeObj = Ioc.Resolve<object>("IoC.Scope.Current");
            var hostScope = (IDictionary<string, Func<object[], object>>)hostScopeObj;
            var registry = new MatchReplayRegistry();

            Register("Server.Replays", _ => registry);

            Register(
                "Replay.Start",
                args => new DelegatingCommand(
                    () => MatchReplayBuilder.AttachToGame((TransferableGame)args[0], registry)));

            Register(
                "Replay.Seek",
                args =>
                {
                    var replay = (MatchReplay)args[0];
                    var toStep = args.Length > 1 ? (long?)args[1] : null;
                    var rulesOverride = args.Length > 2 ? (string?)args[2] : null;
                    return MatchReplayBuilder.ReplayToSnapshot(
                        replay,
                        toStep,
                        rulesOverride,
                        ResolveProxyScope(hostScope, hostScopeObj));
                });

            Register(
                "Replay.Branch",
                args =>
                {
                    var replay = (MatchReplay)args[0];
                    var newGameId = (string)args[1];
                    var toStep = args.Length > 2 ? (long?)args[2] : null;
                    var rulesOverride = args.Length > 3 ? (string?)args[3] : null;
                    return MatchReplayBuilder.BranchToLiveGame(replay, toStep, newGameId, rulesOverride, hostScopeObj);
                });

            Register(
                "Replay.Frames",
                args =>
                {
                    var replay = (MatchReplay)args[0];
                    var toStep = args.Length > 1 ? (long?)args[1] : null;
                    var rulesOverride = args.Length > 2 ? (string?)args[2] : null;
                    return MatchReplayBuilder.ReplayToFrames(
                        replay,
                        toStep,
                        rulesOverride,
                        ResolveProxyScope(hostScope, hostScopeObj));
                });

            Register(
                "Replay.Demo",
                _ => MatchReplayBuilder.CreateDemoReplay(ResolveProxyScope(hostScope, hostScopeObj), registry));
        }

        private static object ResolveProxyScope(
            IDictionary<string, Func<object[], object>> hostScope,
            object hostScopeObj)
        {
            return hostScope.TryGetValue("Server.Scope.Proxy", out var proxyFn)
                ? proxyFn(Array.Empty<object>())
                : hostScopeObj;
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
