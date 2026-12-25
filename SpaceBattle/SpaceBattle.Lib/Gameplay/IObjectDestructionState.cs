namespace SpaceBattle.Lib
{
    public interface IObjectDestructionState
    {
        void Destroy(IDestroyingObject target);
    }
}
