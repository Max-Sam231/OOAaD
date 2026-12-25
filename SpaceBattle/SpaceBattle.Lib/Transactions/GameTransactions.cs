using System.Diagnostics.CodeAnalysis;

namespace SpaceBattle.Lib
{
    public class GameTransactions
    {
        private static readonly object DeletedSentinel = new object();

        private readonly List<ITransactionParticipant> _participants = new List<ITransactionParticipant>();
        private ITransactionModeState _state;

        public GameTransactions()
        {
            _state = TransactionModeStateFactory.CreateDirectTransactionState(DeletedSentinel, SetState);
        }

        public bool IsActive => _state.IsActive;

        public void RegisterParticipant(ITransactionParticipant participant)
        {
            ArgumentNullException.ThrowIfNull(participant);

            _participants.Add(participant);
        }

        public void Begin()
        {
            _state = _state.Begin();

            foreach (var participant in _participants)
            {
                participant.Begin();
            }
        }

        public void Commit()
        {
            _state.Commit();

            foreach (var participant in _participants)
            {
                participant.Commit();
            }
        }

        public void Rollback()
        {
            _state.Rollback();

            for (var i = _participants.Count - 1; i >= 0; i--)
            {
                _participants[i].Rollback();
            }
        }

        public bool TryWrite(IDictionary<string, object> item, string key, object value)
        {
            return _state.TryWrite(item, key, value);
        }

        public bool TryRemove(IDictionary<string, object> item, string key)
        {
            return _state.TryRemove(item, key);
        }

        public bool TryRead(
            IDictionary<string, object> item,
            string key,
            [MaybeNullWhen(false)] out object value,
            out bool isDeleted)
        {
            return _state.TryRead(item, key, out value, out isDeleted);
        }

        internal void Write(IDictionary<string, object> item, string key, object value)
        {
            _state.Write(item, key, value);
        }

        internal bool Remove(IDictionary<string, object> item, string key)
        {
            return _state.Remove(item, key);
        }

        internal void Clear(TransactionalGameItem wrapper, IDictionary<string, object> item)
        {
            _state.Clear(wrapper, item);
        }

        internal bool Read(
            IDictionary<string, object> item,
            string key,
            [MaybeNullWhen(false)] out object value)
        {
            return _state.Read(item, key, out value);
        }

        internal void ApplyPending(IDictionary<string, object> item, IDictionary<string, object> view)
        {
            _state.ApplyPending(item, view);
        }

        private void SetState(ITransactionModeState state)
        {
            _state = state;
        }
    }
}
