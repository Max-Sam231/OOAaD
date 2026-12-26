using System.Diagnostics.CodeAnalysis;

namespace SpaceBattle.Lib
{
    public class GameTransactions
    {
        private static readonly object DeletedSentinel = new object();

        private readonly List<Dictionary<(IDictionary<string, object> Item, string Key), object>> _journals =
            new List<Dictionary<(IDictionary<string, object> Item, string Key), object>>();

        private readonly List<ITransactionParticipant> _participants = new List<ITransactionParticipant>();

        public bool IsActive => _journals.Count > 0;

        public void RegisterParticipant(ITransactionParticipant participant)
        {
            ArgumentNullException.ThrowIfNull(participant);

            _participants.Add(participant);
        }

        public void Begin()
        {
            _journals.Add(GameTransactionsKeyFactory.CreateJournal());

            foreach (var participant in _participants)
            {
                participant.Begin();
            }
        }

        public void Commit()
        {
            var journal = Close();

            if (IsActive)
            {
                var outer = _journals[^1];

                foreach (var write in journal)
                {
                    outer[write.Key] = write.Value;
                }
            }
            else
            {
                foreach (var write in journal)
                {
                    if (ReferenceEquals(write.Value, DeletedSentinel))
                    {
                        write.Key.Item.Remove(write.Key.Key);
                    }
                    else
                    {
                        write.Key.Item[write.Key.Key] = write.Value;
                    }
                }
            }

            foreach (var participant in _participants)
            {
                participant.Commit();
            }
        }

        public void Rollback()
        {
            Close();

            for (var i = _participants.Count - 1; i >= 0; i--)
            {
                _participants[i].Rollback();
            }
        }

        public bool TryWrite(IDictionary<string, object> item, string key, object value)
        {
            if (!IsActive)
            {
                return false;
            }

            _journals[^1][(item, key)] = value;

            return true;
        }

        public bool TryRemove(IDictionary<string, object> item, string key)
        {
            if (!IsActive)
            {
                return false;
            }

            _journals[^1][(item, key)] = DeletedSentinel;

            return true;
        }

        public bool TryRead(
            IDictionary<string, object> item,
            string key,
            [MaybeNullWhen(false)] out object value,
            out bool isDeleted)
        {
            for (var i = _journals.Count - 1; i >= 0; i--)
            {
                if (_journals[i].TryGetValue((item, key), out var raw))
                {
                    if (ReferenceEquals(raw, DeletedSentinel))
                    {
                        value = null;
                        isDeleted = true;
                        return false;
                    }

                    value = raw;
                    isDeleted = false;
                    return true;
                }
            }

            value = null;
            isDeleted = false;
            return false;
        }

        internal void ApplyPending(IDictionary<string, object> item, IDictionary<string, object> view)
        {
            for (var i = 0; i < _journals.Count; i++)
            {
                foreach (var write in _journals[i])
                {
                    if (ReferenceEquals(write.Key.Item, item))
                    {
                        if (ReferenceEquals(write.Value, DeletedSentinel))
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

        private Dictionary<(IDictionary<string, object> Item, string Key), object> Close()
        {
            if (!IsActive)
            {
                throw new InvalidOperationException("No transaction is open.");
            }

            var last = _journals[^1];
            _journals.RemoveAt(_journals.Count - 1);
            return last;
        }
    }
}
