using System.Diagnostics.CodeAnalysis;

namespace SpaceBattle.Lib
{
    internal sealed class ActiveTransactionModeState : ITransactionModeState
    {
        private readonly ITransactionModeState _parent;
        private readonly object _deletedSentinel;
        private readonly Dictionary<(IDictionary<string, object> Item, string Key), object> _journal;

        public ActiveTransactionModeState(ITransactionModeState parent, object deletedSentinel)
        {
            _parent = parent;
            _deletedSentinel = deletedSentinel;
            _journal = GameTransactionsKeyFactory.CreateJournal();
        }

        public bool IsActive => true;

        public ITransactionModeState Begin() =>
            TransactionModeStateFactory.CreateActiveTransaction(this, _deletedSentinel);

        public ITransactionModeState Commit()
        {
            _parent.AbsorbCommitted(_journal);
            return _parent;
        }

        public ITransactionModeState Rollback() => _parent;

        public void AbsorbCommitted(Dictionary<(IDictionary<string, object> Item, string Key), object> journal)
        {
            foreach (var write in journal)
            {
                _journal[write.Key] = write.Value;
            }
        }

        public void Write(IDictionary<string, object> item, string key, object value)
        {
            _journal[(item, key)] = value;
        }

        public bool Remove(IDictionary<string, object> item, string key)
        {
            _journal[(item, key)] = _deletedSentinel;
            return true;
        }

        public void Clear(IDictionary<string, object> item, Func<ICollection<string>> keysProvider)
        {
            foreach (var key in keysProvider())
            {
                _journal[(item, key)] = _deletedSentinel;
            }
        }

        public bool TryWrite(IDictionary<string, object> item, string key, object value)
        {
            _journal[(item, key)] = value;
            return true;
        }

        public bool TryRemove(IDictionary<string, object> item, string key)
        {
            _journal[(item, key)] = _deletedSentinel;
            return true;
        }

        public bool TryRead(
            IDictionary<string, object> item,
            string key,
            [MaybeNullWhen(false)] out object value,
            out bool isDeleted)
        {
            if (_journal.TryGetValue((item, key), out var raw))
            {
                if (ReferenceEquals(raw, _deletedSentinel))
                {
                    value = null;
                    isDeleted = true;
                    return false;
                }

                value = raw;
                isDeleted = false;
                return true;
            }

            return _parent.TryRead(item, key, out value, out isDeleted);
        }

        public void ApplyPending(IDictionary<string, object> item, IDictionary<string, object> view)
        {
            _parent.ApplyPending(item, view);

            foreach (var write in _journal)
            {
                if (ReferenceEquals(write.Key.Item, item))
                {
                    if (ReferenceEquals(write.Value, _deletedSentinel))
                    {
                        view.Remove(write.Key.Key);
                    }
                    else
                    {
                        view[write.Key.Key] = write.Value;
                    }
                }
            }
        }
    }
}
