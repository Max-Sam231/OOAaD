namespace SpaceBattle.Lib
{
    internal interface IRepositoryModeState
    {
        IEnumerable<int> Ids { get; }

        void CollectIds(HashSet<int> ids);

        IDictionary<string, object> Get(int id);

        void Set(int id, IDictionary<string, object> gameObject);

        void Remove(int id);

        bool ContainsId(int id);

        IRepositoryModeState Begin();

        void Commit();

        void Rollback();

        void MergeFrom(Dictionary<int, IDictionary<string, object>?> frame);
    }
}
