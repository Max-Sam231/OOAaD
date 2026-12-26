using System.Diagnostics.CodeAnalysis;

namespace SpaceBattle.Lib
{
    public class GameTransactions
    {
        private static readonly object DeletedSentinel = new object();

        private readonly List<ITransactionParticipant> _participants = new List<ITransactionParticipant>();
        private ITransactionModeState _mode = TransactionModeStateFactory.CreateDirectTransaction(DeletedSentinel);

        public bool IsActive => _mode.IsActive;

        public void RegisterParticipant(ITransactionParticipant participant)
        {
            ArgumentNullException.ThrowIfNull(participant);

            _participants.Add(participant);
        }

        public void Begin()
        {
            _mode = _mode.Begin();

            foreach (var participant in _participants)
            {
                participant.Begin();
            }
        }

        public void Commit()
        {
            _mode = _mode.Commit();

            foreach (var participant in _participants)
            {
                participant.Commit();
            }
        }

        public void Rollback()
        {
            _mode = _mode.Rollback();

            for (var i = _participants.Count - 1; i >= 0; i--)
            {
                _participants[i].Rollback();
            }
        }

        public bool TryWrite(IDictionary<string, object> item, string key, object value) =>
            _mode.TryWrite(item, key, value);

        public bool TryRemove(IDictionary<string, object> item, string key) =>
            _mode.TryRemove(item, key);

        public bool TryRead(
            IDictionary<string, object> item,
            string key,
            [MaybeNullWhen(false)] out object value,
            out bool isDeleted) =>
            _mode.TryRead(item, key, out value, out isDeleted);

        internal void Write(IDictionary<string, object> item, string key, object value)
        {
            _mode.Write(item, key, value);
        }

        internal bool Remove(IDictionary<string, object> item, string key) =>
            _mode.Remove(item, key);

        internal void Clear(IDictionary<string, object> item, Func<ICollection<string>> keysProvider)
        {
            _mode.Clear(item, keysProvider);
        }

        internal void ApplyPending(IDictionary<string, object> item, IDictionary<string, object> view)
        {
            _mode.ApplyPending(item, view);
        }
    }
}
