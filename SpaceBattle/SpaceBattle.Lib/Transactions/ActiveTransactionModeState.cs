using System.Diagnostics.CodeAnalysis;

namespace SpaceBattle.Lib
{
    internal sealed class ActiveTransactionModeState : ITransactionModeState
    {
        private delegate bool JournalTryReadHandler(
            object raw,
            [MaybeNullWhen(false)] out object value,
            out bool isDeleted);

        private delegate bool JournalReadHandler(
            object raw,
            [MaybeNullWhen(false)] out object value);

        private static readonly Dictionary<bool, JournalTryReadHandler> TryReadHandlers =
            new Dictionary<bool, JournalTryReadHandler>
            {
                [true] = HandleTryReadDeleted,
                [false] = HandleTryReadPresent,
            };

        private static readonly Dictionary<bool, JournalReadHandler> ReadHandlers =
            new Dictionary<bool, JournalReadHandler>
            {
                [true] = HandleReadDeleted,
                [false] = HandleReadPresent,
            };

        private static readonly Dictionary<bool, Action<IDictionary<string, object>, string, object>> ApplyViewActions =
            new Dictionary<bool, Action<IDictionary<string, object>, string, object>>
            {
                [true] = (view, key, _) => view.Remove(key),
                [false] = (view, key, value) => view[key] = value,
            };

        private readonly ITransactionModeState _parent;
        private readonly object _deletedSentinel;
        private readonly Action<ITransactionModeState> _setState;
        private readonly Dictionary<(IDictionary<string, object> Item, string Key), object> _journal =
            GameTransactionsKeyFactory.CreateJournal();

        public ActiveTransactionModeState(
            ITransactionModeState parent,
            object deletedSentinel,
            Action<ITransactionModeState> setState)
        {
            _parent = parent;
            _deletedSentinel = deletedSentinel;
            _setState = setState;
        }

        public bool IsActive => true;

        public ITransactionModeState Begin()
        {
            return TransactionModeStateFactory.CreateActiveTransactionState(this, _deletedSentinel, _setState);
        }

        public void Commit()
        {
            _setState(_parent);
            _parent.MergeFrom(_journal);
        }

        public void Rollback()
        {
            _setState(_parent);
        }

        public void MergeFrom(Dictionary<(IDictionary<string, object> Item, string Key), object> journal)
        {
            foreach (var write in journal)
            {
                _journal[write.Key] = write.Value;
            }
        }

        public bool TryWrite(IDictionary<string, object> item, string key, object value)
        {
            _journal[(item, key)] = value;
            return true;
        }

        public void Write(IDictionary<string, object> item, string key, object value)
        {
            _journal[(item, key)] = value;
        }

        public bool TryRemove(IDictionary<string, object> item, string key)
        {
            _journal[(item, key)] = _deletedSentinel;
            return true;
        }

        public bool Remove(IDictionary<string, object> item, string key)
        {
            if (!Read(item, key, out _))
            {
                return false;
            }

            _journal[(item, key)] = _deletedSentinel;
            return true;
        }

        public void Clear(TransactionalGameItem wrapper, IDictionary<string, object> item)
        {
            foreach (var key in wrapper.Keys)
            {
                _journal[(item, key)] = _deletedSentinel;
            }
        }

        public bool TryRead(
            IDictionary<string, object> item,
            string key,
            [MaybeNullWhen(false)] out object value,
            out bool isDeleted)
        {
            if (_journal.TryGetValue((item, key), out var raw))
            {
                return TryReadHandlers[ReferenceEquals(raw, _deletedSentinel)](raw, out value, out isDeleted);
            }

            return _parent.TryRead(item, key, out value, out isDeleted);
        }

        public bool Read(
            IDictionary<string, object> item,
            string key,
            [MaybeNullWhen(false)] out object value)
        {
            if (_journal.TryGetValue((item, key), out var raw))
            {
                return ReadHandlers[ReferenceEquals(raw, _deletedSentinel)](raw, out value);
            }

            return _parent.Read(item, key, out value);
        }

        public void ApplyPending(IDictionary<string, object> item, IDictionary<string, object> view)
        {
            _parent.ApplyPending(item, view);

            foreach (var write in _journal.Where(entry => ReferenceEquals(entry.Key.Item, item)))
            {
                ApplyViewActions[ReferenceEquals(write.Value, _deletedSentinel)](view, write.Key.Key, write.Value);
            }
        }

        private static bool HandleTryReadDeleted(
            object raw,
            [MaybeNullWhen(false)] out object value,
            out bool isDeleted)
        {
            value = null;
            isDeleted = true;
            return false;
        }

        private static bool HandleTryReadPresent(
            object raw,
            [MaybeNullWhen(false)] out object value,
            out bool isDeleted)
        {
            value = raw;
            isDeleted = false;
            return true;
        }

        private static bool HandleReadDeleted(
            object raw,
            [MaybeNullWhen(false)] out object value)
        {
            value = null;
            return false;
        }

        private static bool HandleReadPresent(
            object raw,
            [MaybeNullWhen(false)] out object value)
        {
            value = raw;
            return true;
        }
    }
}
