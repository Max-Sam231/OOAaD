using App;

namespace SpaceBattle.Lib
{
    public sealed class MatchState
    {
        private readonly List<string> _players = new List<string>();
        private readonly HashSet<string> _seenPlayers = new HashSet<string>(StringComparer.Ordinal);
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
            if (!string.IsNullOrWhiteSpace(playerId) && _seenPlayers.Add(playerId))
            {
                _players.Add(playerId);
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
            for (var i = 0; i < _players.Count; i++)
            {
                counts[_players[i]] = 0;
            }

            foreach (var id in idSource.Ids)
            {
                var item = repository.Get(id);
                if (!item.TryGetValue("ObjectType", out var rawType)
                    || !string.Equals(rawType as string, targetType, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!item.TryGetValue("IsAlive", out var rawAlive) || rawAlive is not bool alive || !alive)
                {
                    continue;
                }

                if (!item.TryGetValue("OwnerId", out var rawOwner)
                    || rawOwner is not string ownerId
                    || string.IsNullOrWhiteSpace(ownerId))
                {
                    continue;
                }

                AddPlayer(ownerId);
                if (counts.TryGetValue(ownerId, out var currentCount))
                {
                    counts[ownerId] = currentCount + 1;
                }
                else
                {
                    counts[ownerId] = 1;
                }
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
    }
}
