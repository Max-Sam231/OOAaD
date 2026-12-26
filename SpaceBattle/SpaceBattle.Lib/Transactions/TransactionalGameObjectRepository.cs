namespace SpaceBattle.Lib
{
    public sealed class TransactionalGameObjectRepository
        : IReadOnlyGameObjectRepository, IWritableGameObjectRepository, IGameObjectIdSource, ITransactionParticipant
    {
        private IRepositoryModeState _mode;

        public TransactionalGameObjectRepository(EnumerableGameObjectRepository inner)
        {
            ArgumentNullException.ThrowIfNull(inner);

            _mode = TransactionModeStateFactory.CreateDirectRepository(inner);
        }

        public IEnumerable<int> Ids => _mode.Ids;

        public IDictionary<string, object> Get(int id) => _mode.Get(id);

        public void Set(int id, IDictionary<string, object> gameObject)
        {
            ArgumentNullException.ThrowIfNull(gameObject);

            _mode.Set(id, gameObject);
        }

        public void Remove(int id)
        {
            _mode.Remove(id);
        }

        public void Begin()
        {
            _mode = _mode.Begin();
        }

        public void Commit()
        {
            _mode = _mode.Commit();
        }

        public void Rollback()
        {
            _mode = _mode.Rollback();
        }
    }
}
