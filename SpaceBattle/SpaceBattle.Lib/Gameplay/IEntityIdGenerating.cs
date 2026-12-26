namespace SpaceBattle.Lib
{
    public interface IEntityIdGenerating
    {
        int NextId();
        int PeekNextId();
        void SyncMinNextId(int minNextId);
    }
}
