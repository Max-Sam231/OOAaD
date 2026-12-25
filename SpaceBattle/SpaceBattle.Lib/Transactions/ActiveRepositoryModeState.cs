namespace SpaceBattle.Lib
{
    internal sealed class ActiveRepositoryModeState : IRepositoryModeState
    {
        private static readonly Dictionary<bool, Action<HashSet<int>, int>> ApplyIdActions =
            new Dictionary<bool, Action<HashSet<int>, int>>
            {
                [true] = (ids, id) => ids.Remove(id),
                [false] = (ids, id) => ids.Add(id),
            };

        private readonly IRepositoryModeState _parent;
        private readonly Action<IRepositoryModeState> _setState;
        private readonly Dictionary<int, IDictionary<string, object>?> _frame =
            new Dictionary<int, IDictionary<string, object>?>();

        public ActiveRepositoryModeState(
            IRepositoryModeState parent,
            Action<IRepositoryModeState> setState)
        {
            _parent = parent;
            _setState = setState;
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

        public void CollectIds(HashSet<int> ids)
        {
            _parent.CollectIds(ids);

            foreach (var entry in _frame)
            {
                ApplyIdActions[entry.Value == null](ids, entry.Key);
            }
        }

        public IDictionary<string, object> Get(int id)
        {
            if (_frame.TryGetValue(id, out var staged))
            {
                return staged ?? throw new KeyNotFoundException();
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

        public bool ContainsId(int id)
        {
            if (_frame.TryGetValue(id, out var staged))
            {
                return staged != null;
            }

            return _parent.ContainsId(id);
        }

        public IRepositoryModeState Begin()
        {
            return TransactionModeStateFactory.CreateActiveRepositoryState(this, _setState);
        }

        public void Commit()
        {
            _setState(_parent);
            _parent.MergeFrom(_frame);
        }

        public void Rollback()
        {
            _setState(_parent);
        }

        public void MergeFrom(Dictionary<int, IDictionary<string, object>?> frame)
        {
            foreach (var entry in frame)
            {
                _frame[entry.Key] = entry.Value;
            }
        }
    }
}
