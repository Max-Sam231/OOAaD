namespace SpaceBattle.Lib
{
    public interface IDestroyingObject
    {
        int ObjectId { get; }
        string ObjectType { get; }
        string OwnerId { get; }
        bool IsAlive { get; set; }
    }
}
