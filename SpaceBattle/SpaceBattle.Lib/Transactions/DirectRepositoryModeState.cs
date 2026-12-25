namespace SpaceBattle.Lib
{
    internal sealed class DirectRepositoryModeState : IRepositoryModeState
    {
        private static readonly Dictionary<bool, Action<EnumerableGameObjectRepository, int>> RemoveIfPresentActions =
            new Dictionary<bool, Action<EnumerableGameObjectRepository, int>>
            {
                [true] = (inner, id) => inner.Remove(id),
                [false] = (_, _) => { },
            };

        private static readonly Dictionary<bool, Action<EnumerableGameObjectRepository, HashSet<int>, KeyValuePair<int, IDictionary<string, object>?>>> CommitEntryActions =
            new Dictionary<bool, Action<EnumerableGameObjectRepository, HashSet<int>, KeyValuePair<int, IDictionary<string, object>?>>>
            {
                [true] = (inner, existingIds, entry) => RemoveIfPresentActions[existingIds.Contains(entry.Key)](inner, entry.Key),
                [false] = (inner, _, entry) => inner.Set(entry.Key, entry.Value!),
            };

        private readonly EnumerableGameObjectRepository _inner;
        private readonly Action<IRepositoryModeState> _setState;

        public DirectRepositoryModeState(
            EnumerableGameObjectRepository inner,
            Action<IRepositoryModeState> setState)
        {
            _inner = inner;
            _setState = setState;
        }

        public IEnumerable<int> Ids => _inner.Ids;

        public void CollectIds(HashSet<int> ids)
        {
            ids.UnionWith(_inner.Ids);
        }

        public IDictionary<string, object> Get(int id)
        {
            return _inner.Get(id);
        }

        public void Set(int id, IDictionary<string, object> gameObject)
        {
            _inner.Set(id, gameObject);
        }

        public void Remove(int id)
        {
            _inner.Remove(id);
        }

        public bool ContainsId(int id)
        {
            return _inner.Ids.Contains(id);
        }

        public IRepositoryModeState Begin()
        {
            return TransactionModeStateFactory.CreateActiveRepositoryState(this, _setState);
        }

        public void Commit()
        {
            throw new InvalidOperationException("No transaction is open.");
        }

        public void Rollback()
        {
            throw new InvalidOperationException("No transaction is open.");
        }

        public void MergeFrom(Dictionary<int, IDictionary<string, object>?> frame)
        {
            var existingIds = new HashSet<int>(_inner.Ids);

            foreach (var entry in frame)
            {
                CommitEntryActions[entry.Value == null](_inner, existingIds, entry);
            }
        }
    }
}
