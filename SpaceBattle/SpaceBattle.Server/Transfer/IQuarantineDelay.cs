namespace SpaceBattle.Server
{
    public interface IQuarantineDelay
    {
        void Schedule(TimeSpan duration, Action onElapsed);
    }
}
