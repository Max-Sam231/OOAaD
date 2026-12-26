using System.Collections.Concurrent;
using App;

namespace SpaceBattle.Lib
{
    public class ServerThreadState
    {
        private readonly BlockingCollection<ICommand> _inbox;
        private readonly IGameScheduler _scheduler;
        private readonly CancellationTokenSource _hardStopCts = new CancellationTokenSource();
        private int _softStopRequested;
        private int _quiesceRequested;
        private int _activeProxies;

        public ServerThreadState(BlockingCollection<ICommand> inbox, IGameScheduler scheduler)
        {
            _inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
            _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        }

        public CancellationToken HardStopToken => _hardStopCts.Token;

        public int ActiveProxies => Volatile.Read(ref _activeProxies);

        public bool CanContinue =>
            !_hardStopCts.IsCancellationRequested
            && Volatile.Read(ref _quiesceRequested) == 0
            && !(Volatile.Read(ref _softStopRequested) != 0 && _inbox.Count == 0 && !_scheduler.HasReady && ActiveProxies == 0);

        public void RequestHardStop()
        {
            _hardStopCts.Cancel();
        }

        public void RequestSoftStop()
        {
            Volatile.Write(ref _softStopRequested, 1);
        }

        public void RequestQuiesce()
        {
            Volatile.Write(ref _quiesceRequested, 1);
        }

        public void RegisterActiveProxy()
        {
            Interlocked.Increment(ref _activeProxies);
        }

        public void UnregisterActiveProxy()
        {
            Interlocked.Decrement(ref _activeProxies);
        }
    }
}
