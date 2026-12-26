namespace SpaceBattle.Lib
{
    public sealed class IdentifiedCollidingObject : ICollidingObject
    {
        private readonly ICollidingObject _inner;

        public IdentifiedCollidingObject(int objectId, string objectType, ICollidingObject inner)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(objectType);
            ArgumentNullException.ThrowIfNull(inner);

            ObjectId = objectId;
            ObjectType = objectType;
            _inner = inner;
        }

        public int ObjectId { get; }

        public string ObjectType { get; }

        public Vector Position => _inner.Position;

        public Vector Velocity => _inner.Velocity;
    }
}
