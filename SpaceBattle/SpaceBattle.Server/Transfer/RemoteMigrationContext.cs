using SpaceBattle.Lib;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server
{
    public sealed class RemoteMigrationContext
    {
        private static readonly Action<CommandDescription> NoOp = static _ => { };

        private Action<CommandDescription> _recordBuffered;
        private Action<CommandDescription> _dispatchBuffered = NoOp;

        public RemoteMigrationContext(
            string gameId,
            string targetBaseUrl,
            ServerRuntimeState runtime,
            IGameRouter router,
            IGameTransferTransport transport,
            object serverScope,
            TransferableGame game,
            ServerThread sourceThread,
            int threadIndex)
        {
            GameId = gameId;
            TargetBaseUrl = targetBaseUrl;
            Runtime = runtime;
            Router = router;
            Transport = transport;
            ServerScope = serverScope;
            Game = game;
            SourceThread = sourceThread;
            ThreadIndex = threadIndex;
            BufferedDescriptions = new List<CommandDescription>();
            _recordBuffered = BufferedDescriptions.Add;
        }

        public string GameId { get; }

        public string TargetBaseUrl { get; }

        public ServerRuntimeState Runtime { get; }

        public IGameRouter Router { get; }

        public IGameTransferTransport Transport { get; }

        public object ServerScope { get; }

        public TransferableGame Game { get; }

        public ServerThread SourceThread { get; }

        public int ThreadIndex { get; }

        public List<CommandDescription> BufferedDescriptions { get; }

        public IGameCommandSending OriginalLocation { get; private set; } = null!;

        public GameProxyHandle ProxyHandle { get; private set; } = null!;

        public Action<Action> ScheduleQuarantine { get; private set; } = null!;

        public void AttachCutover(
            IGameCommandSending originalLocation,
            GameProxyHandle proxyHandle,
            Action<Action> scheduleQuarantine)
        {
            OriginalLocation = originalLocation;
            ProxyHandle = proxyHandle;
            ScheduleQuarantine = scheduleQuarantine;
        }

        public void RecordBuffered(CommandDescription description)
        {
            Volatile.Read(ref _recordBuffered)(description);
        }

        public void StopBuffering()
        {
            Volatile.Write(ref _recordBuffered, NoOp);
        }

        public void SetDispatcher(Action<CommandDescription> dispatcher)
        {
            Volatile.Write(ref _dispatchBuffered, dispatcher);
        }

        public void DispatchBuffered(CommandDescription description)
        {
            Volatile.Read(ref _dispatchBuffered)(description);
        }
    }
}
