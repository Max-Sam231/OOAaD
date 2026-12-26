namespace SpaceBattle.Lib
{
    public interface ISectorGrid
    {
        void UpdateObject(int objectId, Vector position);
        void RemoveObject(int objectId);
        void Clear();
        bool Contains(int objectId);
        IReadOnlyList<int> GetNeighborIds(int objectId);
    }
}
