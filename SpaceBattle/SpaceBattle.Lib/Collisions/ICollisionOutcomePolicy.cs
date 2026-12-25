using App;

namespace SpaceBattle.Lib
{
    public interface ICollisionOutcomePolicy
    {
        ICommand Resolve(int idA, int idB);
    }
}
