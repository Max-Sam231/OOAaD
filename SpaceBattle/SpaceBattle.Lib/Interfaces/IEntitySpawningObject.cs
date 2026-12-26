namespace SpaceBattle.Lib
{
    public interface IEntitySpawningObject
    {
        int ObjectId { get; }
        string OwnerId { get; }
        Vector Position { get; }
        Angle Angle { get; }
        int ProjectileSpeed { get; }
        string ProjectileType { get; }
    }
}
