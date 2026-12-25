namespace SpaceBattle.Lib
{
    internal static class GameQuantumStateFactory
    {
        internal static (
            IGameQuantumState Attached,
            IGameQuantumState Idle,
            IGameQuantumState DetachedFromAttached,
            IGameQuantumState DetachedFromIdle) Create(GameQuantumState context)
        {
            var attached = new AttachedQuantumState(context);
            var idle = new IdleQuantumState(context);
            var detachedFromAttached = new DetachedQuantumState(context, attached);
            var detachedFromIdle = new DetachedQuantumState(context, idle);

            return (attached, idle, detachedFromAttached, detachedFromIdle);
        }
    }
}
