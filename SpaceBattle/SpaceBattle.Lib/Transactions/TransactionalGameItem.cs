using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace SpaceBattle.Lib
{
    public class TransactionalGameItem : IDictionary<string, object>
    {
        private readonly IDictionary<string, object> _item;
        private readonly GameTransactions _transactions;

        public TransactionalGameItem(IDictionary<string, object> item, GameTransactions transactions)
        {
            _item = item ?? throw new ArgumentNullException(nameof(item));
            _transactions = transactions ?? throw new ArgumentNullException(nameof(transactions));
        }

        public ICollection<string> Keys => View().Keys;

        public ICollection<object> Values => View().Values;

        public int Count => View().Count;

        public bool IsReadOnly => false;

        public object this[string key]
        {
            get
            {
                if (TryGetValue(key, out var value))
                {
                    return value;
                }

                throw new KeyNotFoundException($"The given key '{key}' was not present in the dictionary.");
            }
            set
            {
                if (!_transactions.TryWrite(_item, key, value))
                {
                    _item[key] = value;
                }
            }
        }

        public void Add(string key, object value)
        {
            if (ContainsKey(key))
            {
                throw new ArgumentException($"The item already has the key {key}.", nameof(key));
            }

            this[key] = value;
        }

        public void Add(KeyValuePair<string, object> item)
        {
            Add(item.Key, item.Value);
        }

        public bool ContainsKey(string key)
        {
            return TryGetValue(key, out _);
        }

        public bool TryGetValue(string key, [MaybeNullWhen(false)] out object value)
        {
            if (_transactions.TryRead(_item, key, out value, out var isDeleted))
            {
                return true;
            }

            if (isDeleted)
            {
                value = null;
                return false;
            }

            return _item.TryGetValue(key, out value);
        }

        public bool Contains(KeyValuePair<string, object> item)
        {
            return View().Contains(item);
        }

        public void CopyTo(KeyValuePair<string, object>[] array, int arrayIndex)
        {
            ((ICollection<KeyValuePair<string, object>>)View()).CopyTo(array, arrayIndex);
        }

        public IEnumerator<KeyValuePair<string, object>> GetEnumerator()
        {
            return View().GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        public bool Remove(string key)
        {
            if (!ContainsKey(key))
            {
                return false;
            }

            if (!_transactions.TryRemove(_item, key))
            {
                return _item.Remove(key);
            }

            return true;
        }

        public bool Remove(KeyValuePair<string, object> item)
        {
            if (!TryGetValue(item.Key, out var value) || !Equals(value, item.Value))
            {
                return false;
            }

            return Remove(item.Key);
        }

        public void Clear()
        {
            if (!_transactions.IsActive)
            {
                _item.Clear();
                return;
            }

            foreach (var key in Keys)
            {
                _transactions.TryRemove(_item, key);
            }
        }

        public Dictionary<string, object> View()
        {
            var view = new Dictionary<string, object>(_item);
            _transactions.ApplyPending(_item, view);
            return view;
        }
    }
}
