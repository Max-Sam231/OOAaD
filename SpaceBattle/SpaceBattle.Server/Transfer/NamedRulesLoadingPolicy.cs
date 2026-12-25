using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public sealed class NamedRulesLoadingPolicy : IRulesLoadingPolicy
    {
        public string Load(GameSnapshot snapshot)
        {
            Ioc.Resolve<ICommand>("Game.Rules." + snapshot.Rules).Execute();
            return snapshot.RulesVersion;
        }
    }
}
