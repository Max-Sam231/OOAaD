namespace SpaceBattle.Lib
{
    public interface ISectorTrackingObject
    {
        int ObjectId { get; }
        Vector Position { get; }
        Vector Velocity { get; }
        string ObjectType { get; }
    }
}
