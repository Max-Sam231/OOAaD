using System.Diagnostics.CodeAnalysis;

namespace SpaceBattle.Lib
{
    internal sealed class DirectTransactionModeState : ITransactionModeState
    {
        private readonly object _deletedSentinel;

        public DirectTransactionModeState(object deletedSentinel)
        {
            _deletedSentinel = deletedSentinel;
        }

        public bool IsActive => false;

        public ITransactionModeState Begin() =>
            TransactionModeStateFactory.CreateActiveTransaction(this, _deletedSentinel);

        public ITransactionModeState Commit() =>
            throw new InvalidOperationException("No transaction is open.");

        public ITransactionModeState Rollback() =>
            throw new InvalidOperationException("No transaction is open.");

        public void AbsorbCommitted(Dictionary<(IDictionary<string, object> Item, string Key), object> journal)
        {
            foreach (var write in journal)
            {
                if (ReferenceEquals(write.Value, _deletedSentinel))
                {
                    write.Key.Item.Remove(write.Key.Key);
                }
                else
                {
                    write.Key.Item[write.Key.Key] = write.Value;
                }
            }
        }

        public void Write(IDictionary<string, object> item, string key, object value)
        {
            item[key] = value;
        }

        public bool Remove(IDictionary<string, object> item, string key)
        {
            return item.Remove(key);
        }

        public void Clear(IDictionary<string, object> item, Func<ICollection<string>> keysProvider)
        {
            item.Clear();
        }

        public bool TryWrite(IDictionary<string, object> item, string key, object value) => false;

        public bool TryRemove(IDictionary<string, object> item, string key) => false;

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

        public void ApplyPending(IDictionary<string, object> item, IDictionary<string, object> view)
        {
        }
    }
}
