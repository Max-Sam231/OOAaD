using App;
using SpaceBattle.Lib;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server
{
    public static class GameInitializationPolicyFactory
    {
        private static readonly Dictionary<bool, IGameInitializationMode> Modes =
            new Dictionary<bool, IGameInitializationMode>
            {
                [false] = new FreshGameInitializationMode(),
                [true] = new RestoringGameInitializationMode(),
            };

        private static readonly Dictionary<bool, IRulesLoadingPolicy> RulesPolicies =
            new Dictionary<bool, IRulesLoadingPolicy>
            {
                [true] = new JsonRulesLoadingPolicy(),
                [false] = new NamedRulesLoadingPolicy(),
            };

        public static IGameInitializationMode GetInitializationMode(bool restoring)
        {
            return Modes[restoring];
        }

        public static IRulesLoadingPolicy GetRulesLoadingPolicy(string rulesConfig)
        {
            return RulesPolicies[!string.IsNullOrEmpty(rulesConfig)];
        }

        public static ICommand CreateCommand(Action action)
        {
            return new DelegatingCommand(action);
        }

        public static CommandArguments CreateArguments(IReadOnlyDictionary<string, object> args)
        {
            return new CommandArguments(args);
        }
    }
}
