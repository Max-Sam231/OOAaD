namespace SpaceBattle.Lib
{
    public sealed class TransactionalGameObjectRepository
        : IReadOnlyGameObjectRepository, IWritableGameObjectRepository, IGameObjectIdSource, ITransactionParticipant
    {
        private IRepositoryModeState _state;

        public TransactionalGameObjectRepository(EnumerableGameObjectRepository inner)
        {
            ArgumentNullException.ThrowIfNull(inner);

            _state = TransactionModeStateFactory.CreateDirectRepositoryState(inner, SetState);
        }

        public IEnumerable<int> Ids => _state.Ids;

        public IDictionary<string, object> Get(int id)
        {
            return _state.Get(id);
        }

        public void Set(int id, IDictionary<string, object> gameObject)
        {
            ArgumentNullException.ThrowIfNull(gameObject);

            _state.Set(id, gameObject);
        }

        public void Remove(int id)
        {
            _state.Remove(id);
        }

        public void Begin()
        {
            _state = _state.Begin();
        }

        public void Commit()
        {
            _state.Commit();
        }

        public void Rollback()
        {
            _state.Rollback();
        }

        private void SetState(IRepositoryModeState state)
        {
            _state = state;
        }
    }
}
