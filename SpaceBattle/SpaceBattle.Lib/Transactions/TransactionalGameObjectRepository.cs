namespace SpaceBattle.Lib
{
    public sealed class TransactionalGameObjectRepository
        : IReadOnlyGameObjectRepository, IWritableGameObjectRepository, IGameObjectIdSource, ITransactionParticipant
    {
        private readonly EnumerableGameObjectRepository _inner;
        private readonly List<Dictionary<int, IDictionary<string, object>?>> _frames =
            new List<Dictionary<int, IDictionary<string, object>?>>();

        public TransactionalGameObjectRepository(EnumerableGameObjectRepository inner)
        {
            ArgumentNullException.ThrowIfNull(inner);

            _inner = inner;
        }

        public IEnumerable<int> Ids
        {
            get
            {
                if (_frames.Count == 0)
                {
                    return _inner.Ids;
                }

                var ids = new HashSet<int>(_inner.Ids);
                for (var i = 0; i < _frames.Count; i++)
                {
                    foreach (var entry in _frames[i])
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

                return ids;
            }
        }

        public IDictionary<string, object> Get(int id)
        {
            for (var i = _frames.Count - 1; i >= 0; i--)
            {
                if (_frames[i].TryGetValue(id, out var staged))
                {
                    if (staged == null)
                    {
                        throw new KeyNotFoundException();
                    }

                    return staged;
                }
            }

            return _inner.Get(id);
        }

        public void Set(int id, IDictionary<string, object> gameObject)
        {
            ArgumentNullException.ThrowIfNull(gameObject);

            if (_frames.Count == 0)
            {
                _inner.Set(id, gameObject);
                return;
            }

            _frames[^1][id] = gameObject;
        }

        public void Remove(int id)
        {
            if (_frames.Count == 0)
            {
                _inner.Remove(id);
                return;
            }

            if (!ContainsId(id))
            {
                throw new KeyNotFoundException();
            }

            _frames[^1][id] = null;
        }

        public void Begin()
        {
            _frames.Add(new Dictionary<int, IDictionary<string, object>?>());
        }

        public void Commit()
        {
            var frame = _frames[^1];
            _frames.RemoveAt(_frames.Count - 1);

            if (_frames.Count > 0)
            {
                var outer = _frames[^1];
                foreach (var entry in frame)
                {
                    outer[entry.Key] = entry.Value;
                }

                return;
            }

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

        public void Rollback()
        {
            _frames.RemoveAt(_frames.Count - 1);
        }

        private bool ContainsId(int id)
        {
            for (var i = _frames.Count - 1; i >= 0; i--)
            {
                if (_frames[i].TryGetValue(id, out var staged))
                {
                    return staged != null;
                }
            }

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
