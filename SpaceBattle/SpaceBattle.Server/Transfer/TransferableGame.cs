using App;
using SpaceBattle.Lib;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server.Transfer
{
    public class TransferableGame
    {
        private readonly Action _activateOnTargetThread;
        private IGameCommandSending _currentLocation;

        public TransferableGame(
            string gameId,
            object scope,
            ServerThread thread,
            IGameCommandSending sending,
            IGameCommandSending initialLocation,
            Action activateOnTargetThread,
            PendingCommandJournal journal,
            EnumerableGameObjectRepository repository,
            string rules,
            string rulesVersion,
            string rulesConfig,
            int commandLimit,
            GameStepState stepState,
            int nextEntityId,
            IEnumerable<string> players,
            bool isGameOver,
            string? winnerPlayerId,
            IActiveActionTracking activeActions,
            GameTransactions transactions,
            GameQuantumState quantumState,
            ICommand turn)
        {
            GameId = gameId;
            Scope = scope;
            Thread = thread;
            Sending = sending;
            _currentLocation = initialLocation;
            _activateOnTargetThread = activateOnTargetThread;
            Journal = journal;
            Repository = repository;
            Rules = rules;
            RulesVersion = rulesVersion;
            RulesConfig = rulesConfig;
            CommandLimit = commandLimit;
            StepState = stepState;
            NextEntityId = nextEntityId;
            Players = new List<string>(players);
            IsGameOver = isGameOver;
            WinnerPlayerId = winnerPlayerId;
            ActiveActions = activeActions;
            Transactions = transactions;
            QuantumState = quantumState;
            Turn = turn;
        }

        public string GameId { get; }

        public object Scope { get; }

        public ServerThread Thread { get; }

        public IGameCommandSending Sending { get; }

        public IGameCommandSending Location => Volatile.Read(ref _currentLocation);

        public PendingCommandJournal Journal { get; }

        public EnumerableGameObjectRepository Repository { get; }

        public string Rules { get; }

        public string RulesVersion { get; }

        public string RulesConfig { get; }

        public int CommandLimit { get; }

        public GameStepState StepState { get; }

        public long CurrentStep => StepState.CurrentStep;

        public int NextEntityId { get; set; }

        public List<string> Players { get; }

        public bool IsGameOver { get; set; }

        public string? WinnerPlayerId { get; set; }

        public IActiveActionTracking ActiveActions { get; }

        public GameTransactions Transactions { get; }

        public GameQuantumState QuantumState { get; }

        public ICommand Turn { get; }

        public TransferableGame? Successor { get; set; }

        public GameProxy? ForwardProxy { get; set; }

        public ICommandReceiver? ForwardProxyReceiver { get; set; }

        public void RedirectLocation(IGameCommandSending nextLocation)
        {
            ArgumentNullException.ThrowIfNull(nextLocation);

            Volatile.Write(ref _currentLocation, nextLocation);
        }

        public void ActivateOnTargetThread()
        {
            _activateOnTargetThread();
        }

        public void Detach()
        {
            QuantumState.Detach();
        }

        public void Reattach()
        {
            QuantumState.Reattach();
        }
    }
}
