namespace SpaceBattle.Lib
{
    public interface ICollisionMatrix
    {
        bool IsCollision(int dx, int dy, int ddx, int ddy);
        int Count { get; }
    }
}
