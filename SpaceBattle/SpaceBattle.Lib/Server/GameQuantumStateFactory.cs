namespace SpaceBattle.Lib
{
    public static class GameQuantumStateFactory
    {
        public static readonly IGameQuantumState Attached = new AttachedQuantumState();
        public static readonly IGameQuantumState Idle = new IdleQuantumState();
        public static readonly IGameQuantumState Detached = new DetachedQuantumState();
    }
}
