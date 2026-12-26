namespace SpaceBattle.Lib
{
    internal sealed class ActiveRepositoryModeState : IRepositoryModeState
    {
        private readonly IRepositoryModeState _parent;
        private readonly EnumerableGameObjectRepository _inner;
        private readonly Dictionary<int, IDictionary<string, object>?> _frame =
            new Dictionary<int, IDictionary<string, object>?>();

        public ActiveRepositoryModeState(IRepositoryModeState parent, EnumerableGameObjectRepository inner)
        {
            _parent = parent;
            _inner = inner;
        }

        public IEnumerable<int> Ids
        {
            get
            {
                var ids = new HashSet<int>();
                CollectIds(ids);
                return ids;
            }
        }

        public IDictionary<string, object> Get(int id)
        {
            if (_frame.TryGetValue(id, out var staged))
            {
                if (staged == null)
                {
                    throw new KeyNotFoundException();
                }

                return staged;
            }

            return _parent.Get(id);
        }

        public void Set(int id, IDictionary<string, object> gameObject)
        {
            _frame[id] = gameObject;
        }

        public void Remove(int id)
        {
            if (!ContainsId(id))
            {
                throw new KeyNotFoundException();
            }

            _frame[id] = null;
        }

        public IRepositoryModeState Begin() =>
            TransactionModeStateFactory.CreateActiveRepository(this, _inner);

        public IRepositoryModeState Commit()
        {
            _parent.AbsorbCommitted(_frame);
            return _parent;
        }

        public IRepositoryModeState Rollback() => _parent;

        public void AbsorbCommitted(Dictionary<int, IDictionary<string, object>?> frame)
        {
            foreach (var entry in frame)
            {
                _frame[entry.Key] = entry.Value;
            }
        }

        public void CollectIds(HashSet<int> ids)
        {
            _parent.CollectIds(ids);
            foreach (var entry in _frame)
            {
                if (entry.Value == null)
                {
                    ids.Remove(entry.Key);
                }
                else
                {
                    ids.Add(entry.Key);
                }
            }
        }

        public bool ContainsId(int id)
        {
            if (_frame.TryGetValue(id, out var staged))
            {
                return staged != null;
            }

            return _parent.ContainsId(id);
        }
    }
}
