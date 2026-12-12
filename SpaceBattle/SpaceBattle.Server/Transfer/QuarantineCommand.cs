using App;

namespace SpaceBattle.Server.Transfer
{
    public sealed class QuarantineCommand : ICommand
    {
        private readonly IQuarantineDelay _delay;
        private readonly TimeSpan _duration;
        private readonly Action _onElapsed;

        public QuarantineCommand(IQuarantineDelay delay, TimeSpan duration, Action onElapsed)
        {
            ArgumentNullException.ThrowIfNull(delay);
            ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
            ArgumentNullException.ThrowIfNull(onElapsed);

            _delay = delay;
            _duration = duration;
            _onElapsed = onElapsed;
        }

        public void Execute()
        {
            _delay.Schedule(_duration, _onElapsed);
        }
    }
}
