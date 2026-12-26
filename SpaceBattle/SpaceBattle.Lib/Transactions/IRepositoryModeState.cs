namespace SpaceBattle.Lib
{
    internal interface IRepositoryModeState
    {
        IEnumerable<int> Ids { get; }

        IDictionary<string, object> Get(int id);

        void Set(int id, IDictionary<string, object> gameObject);

        void Remove(int id);

        IRepositoryModeState Begin();

        IRepositoryModeState Commit();

        IRepositoryModeState Rollback();

        void AbsorbCommitted(Dictionary<int, IDictionary<string, object>?> frame);

        void CollectIds(HashSet<int> ids);

        bool ContainsId(int id);
    }
}
