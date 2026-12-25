namespace SpaceBattle.Lib
{
    public sealed class CollisionMatrix : ICollisionMatrix
    {
        private readonly HashSet<(int Dx, int Dy, int Ddx, int Ddy)> _entries;

        public CollisionMatrix(HashSet<(int Dx, int Dy, int Ddx, int Ddy)> entries)
        {
            ArgumentNullException.ThrowIfNull(entries);

            _entries = entries;
        }

        public int Count => _entries.Count;

        public bool IsCollision(int dx, int dy, int ddx, int ddy)
        {
            return _entries.Contains((dx, dy, ddx, ddy));
        }
    }
}
