namespace SpaceBattle.Server.Transfer
{
    public interface IQuarantineDelay
    {
        void Schedule(TimeSpan duration, Action onElapsed);
    }
}
