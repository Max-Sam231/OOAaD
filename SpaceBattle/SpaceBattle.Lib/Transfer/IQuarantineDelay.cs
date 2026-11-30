namespace SpaceBattle.Lib
{
    public interface IQuarantineDelay
    {
        void Schedule(TimeSpan duration, Action onElapsed);
    }
}
