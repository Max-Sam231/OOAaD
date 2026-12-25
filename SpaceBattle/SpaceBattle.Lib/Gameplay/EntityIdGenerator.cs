namespace SpaceBattle.Lib
{
    public sealed class EntityIdGenerator : IEntityIdGenerating
    {
        private int _nextId;

        public EntityIdGenerator(int initialNextId = 1)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(initialNextId, 1);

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
            _nextId = Math.Max(_nextId, minNextId);
        }
    }
}
