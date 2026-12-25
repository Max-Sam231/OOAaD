namespace SpaceBattle.Server
{
    public interface IRulesLoadingPolicy
    {
        string Load(GameSnapshot snapshot);
    }
}
