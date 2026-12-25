namespace SpaceBattle.Lib
{
    public sealed class EntityIdGenerator : IEntityIdGenerating
    {
        private int _nextId;

        public EntityIdGenerator(int initialNextId = 1)
        {
            if (initialNextId < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(initialNextId));
            }

            _nextId = initialNextId;
        }

        public int NextId()
        {
            var id = _nextId;
            _nextId++;
            return id;
        }

        public int PeekNextId()
        {
            return _nextId;
        }

        public void SyncMinNextId(int minNextId)
        {
            if (minNextId > _nextId)
            {
                _nextId = minNextId;
            }
        }
    }
}
