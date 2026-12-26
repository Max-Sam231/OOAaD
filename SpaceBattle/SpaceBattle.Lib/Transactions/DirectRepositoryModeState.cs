namespace SpaceBattle.Lib
{
    internal sealed class DirectRepositoryModeState : IRepositoryModeState
    {
        private readonly EnumerableGameObjectRepository _inner;

        public DirectRepositoryModeState(EnumerableGameObjectRepository inner)
        {
            _inner = inner;
        }

        public IEnumerable<int> Ids => _inner.Ids;

        public IDictionary<string, object> Get(int id) => _inner.Get(id);

        public void Set(int id, IDictionary<string, object> gameObject)
        {
            _inner.Set(id, gameObject);
        }

        public void Remove(int id)
        {
            _inner.Remove(id);
        }

        public IRepositoryModeState Begin() =>
            TransactionModeStateFactory.CreateActiveRepository(this, _inner);

        public IRepositoryModeState Commit() =>
            throw new InvalidOperationException("No repository transaction is open.");

        public IRepositoryModeState Rollback() =>
            throw new InvalidOperationException("No repository transaction is open.");

        public void AbsorbCommitted(Dictionary<int, IDictionary<string, object>?> frame)
        {
            var existingIds = new HashSet<int>(_inner.Ids);
            foreach (var entry in frame)
            {
                if (entry.Value == null)
                {
                    if (existingIds.Contains(entry.Key))
                    {
                        _inner.Remove(entry.Key);
                    }
                }
                else
                {
                    _inner.Set(entry.Key, entry.Value);
                }
            }
        }

        public void CollectIds(HashSet<int> ids)
        {
            foreach (var id in _inner.Ids)
            {
                ids.Add(id);
            }
        }

        public bool ContainsId(int id)
        {
            foreach (var existingId in _inner.Ids)
            {
                if (existingId == id)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
