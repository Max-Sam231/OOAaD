namespace SpaceBattle.Server.Transfer
{
    public static class QuarantineDelayFactory
    {
        public static IQuarantineDelay CreateTimer()
        {
            return new TimerQuarantineDelay();
        }

        private sealed class TimerQuarantineDelay : IQuarantineDelay
        {
            public void Schedule(TimeSpan duration, Action onElapsed)
            {
                ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
                ArgumentNullException.ThrowIfNull(onElapsed);

                var holder = new TimerHolder();
                var timer = new Timer(
                    static state => ((TimerHolder)state!).DisposeAndRun(),
                    holder,
                    Timeout.InfiniteTimeSpan,
                    Timeout.InfiniteTimeSpan);
                holder.Initialize(timer, onElapsed);
                timer.Change(duration, Timeout.InfiniteTimeSpan);
            }
        }

        private sealed class TimerHolder
        {
            private Timer _timer = null!;
            private Action _onElapsed = null!;

            public void Initialize(Timer timer, Action onElapsed)
            {
                _timer = timer;
                _onElapsed = onElapsed;
            }

            public void DisposeAndRun()
            {
                _timer.Dispose();
                _onElapsed();
            }
        }
    }
}
