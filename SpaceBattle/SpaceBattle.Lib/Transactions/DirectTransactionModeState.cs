using System.Diagnostics.CodeAnalysis;

namespace SpaceBattle.Lib
{
    internal sealed class DirectTransactionModeState : ITransactionModeState
    {
        private readonly object _deletedSentinel;
        private readonly Action<ITransactionModeState> _setState;
        private readonly Dictionary<bool, Action<KeyValuePair<(IDictionary<string, object> Item, string Key), object>>> _commitActions;

        public DirectTransactionModeState(object deletedSentinel, Action<ITransactionModeState> setState)
        {
            _deletedSentinel = deletedSentinel;
            _setState = setState;
            _commitActions = new Dictionary<bool, Action<KeyValuePair<(IDictionary<string, object> Item, string Key), object>>>
            {
                [true] = write => write.Key.Item.Remove(write.Key.Key),
                [false] = write => write.Key.Item[write.Key.Key] = write.Value,
            };
        }

        public bool IsActive => false;

        public ITransactionModeState Begin()
        {
            return TransactionModeStateFactory.CreateActiveTransactionState(this, _deletedSentinel, _setState);
        }

        public void Commit()
        {
            throw new InvalidOperationException("No transaction is open.");
        }

        public void Rollback()
        {
            throw new InvalidOperationException("No transaction is open.");
        }

        public void MergeFrom(Dictionary<(IDictionary<string, object> Item, string Key), object> journal)
        {
            foreach (var write in journal)
            {
                _commitActions[ReferenceEquals(write.Value, _deletedSentinel)](write);
            }
        }

        public bool TryWrite(IDictionary<string, object> item, string key, object value)
        {
            return false;
        }

        public void Write(IDictionary<string, object> item, string key, object value)
        {
            item[key] = value;
        }

        public bool TryRemove(IDictionary<string, object> item, string key)
        {
            return false;
        }

        public bool Remove(IDictionary<string, object> item, string key)
        {
            return item.Remove(key);
        }

        public void Clear(TransactionalGameItem wrapper, IDictionary<string, object> item)
        {
            item.Clear();
        }

        public bool TryRead(
            IDictionary<string, object> item,
            string key,
            [MaybeNullWhen(false)] out object value,
            out bool isDeleted)
        {
            value = null;
            isDeleted = false;
            return false;
        }

        public bool Read(
            IDictionary<string, object> item,
            string key,
            [MaybeNullWhen(false)] out object value)
        {
            return item.TryGetValue(key, out value);
        }

        public void ApplyPending(IDictionary<string, object> item, IDictionary<string, object> view)
        {
        }
    }
}
