using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public sealed class JsonRulesLoadingPolicy : IRulesLoadingPolicy
    {
        public string Load(GameSnapshot snapshot)
        {
            var parsed = Ioc.Resolve<GameRulesConfig>("Game.Rules.Parse", snapshot.RulesConfig);
            Ioc.Resolve<ICommand>("Game.Rules.Apply", parsed).Execute();
            return parsed.Version;
        }
    }
}
