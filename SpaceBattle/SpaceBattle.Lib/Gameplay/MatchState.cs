using App;

namespace SpaceBattle.Lib
{
    public sealed class MatchState
    {
        private readonly HashSet<string> _players = new HashSet<string>(StringComparer.Ordinal);
        private IMatchLifecycleState _lifecycle;

        public MatchState(IMatchLifecycleState initialLifecycle)
            : this(initialLifecycle, Array.Empty<string>(), null)
        {
        }

        public MatchState(
            IMatchLifecycleState initialLifecycle,
            IEnumerable<string> players,
            string? winnerPlayerId)
        {
            ArgumentNullException.ThrowIfNull(initialLifecycle);
            ArgumentNullException.ThrowIfNull(players);

            _lifecycle = initialLifecycle;
            WinnerPlayerId = winnerPlayerId;

            foreach (var player in players)
            {
                AddPlayer(player);
            }
        }

        public IMatchLifecycleState Lifecycle => _lifecycle;

        public bool IsGameOver => _lifecycle.IsGameOver;

        public string? WinnerPlayerId { get; private set; }

        public IReadOnlyCollection<string> Players => _players;

        public string TargetObjectType => Ioc.Resolve<string>("Game.Victory.TargetType");

        public void AddPlayer(string playerId)
        {
            foreach (var validPlayer in new[] { playerId }.Where(static id => !string.IsNullOrWhiteSpace(id)))
            {
                _players.Add(validPlayer);
            }
        }

        public IReadOnlyDictionary<string, int> CountAliveTargets(
            IReadOnlyGameObjectRepository repository,
            IGameObjectIdSource idSource)
        {
            ArgumentNullException.ThrowIfNull(repository);
            ArgumentNullException.ThrowIfNull(idSource);

            var targetType = TargetObjectType;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var player in _players)
            {
                counts[player] = 0;
            }

            var aliveOwners = idSource.Ids
                .Select(repository.Get)
                .Where(item => MatchesAliveTarget(item, targetType))
                .Select(static item => (string)item["OwnerId"]);

            foreach (var ownerId in aliveOwners)
            {
                AddPlayer(ownerId);
                counts[ownerId] = counts.GetValueOrDefault(ownerId) + 1;
            }

            return counts;
        }

        public void TryComplete(Action evaluateRunning)
        {
            ArgumentNullException.ThrowIfNull(evaluateRunning);

            _lifecycle.RunWhenActive(evaluateRunning);
        }

        public void Finish(string? winnerPlayerId)
        {
            _lifecycle.RunWhenActive(() =>
            {
                WinnerPlayerId = winnerPlayerId;
                _lifecycle = _lifecycle.Next();
            });
        }

        private static bool MatchesAliveTarget(IDictionary<string, object> item, string targetType)
        {
            return item.TryGetValue("ObjectType", out var rawType)
                && string.Equals(rawType as string, targetType, StringComparison.Ordinal)
                && item.TryGetValue("IsAlive", out var rawAlive)
                && rawAlive is bool alive
                && alive
                && item.TryGetValue("OwnerId", out var rawOwner)
                && rawOwner is string ownerId
                && !string.IsNullOrWhiteSpace(ownerId);
        }
    }
}
