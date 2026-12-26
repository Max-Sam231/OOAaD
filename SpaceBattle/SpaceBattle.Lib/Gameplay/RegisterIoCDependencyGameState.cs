using App;

namespace SpaceBattle.Lib
{
    public sealed class RegisterIoCDependencyGameState : ICommand
    {
        private readonly string _gameId;
        private readonly IEnumerable<string> _initialPlayers;
        private readonly bool _isGameOver;
        private readonly string? _winnerPlayerId;

        public RegisterIoCDependencyGameState()
            : this(string.Empty, Array.Empty<string>(), false, null)
        {
        }

        public RegisterIoCDependencyGameState(
            string gameId,
            IEnumerable<string> initialPlayers,
            bool isGameOver,
            string? winnerPlayerId)
        {
            ArgumentNullException.ThrowIfNull(gameId);
            ArgumentNullException.ThrowIfNull(initialPlayers);

            _gameId = gameId;
            _initialPlayers = initialPlayers;
            _isGameOver = isGameOver;
            _winnerPlayerId = winnerPlayerId;
        }

        public void Execute()
        {
            var grid = new SectorGrid();
            var transactions = Ioc.Resolve<GameTransactions>("Game.Transactions");
            transactions.RegisterParticipant(grid);

            var idGenerator = new EntityIdGenerator();
            var finishedState = new FinishedMatchLifecycleState();
            IMatchLifecycleState initialLifecycle = _isGameOver
                ? finishedState
                : new RunningMatchLifecycleState(finishedState);
            var matchState = new MatchState(initialLifecycle, _initialPlayers, _winnerPlayerId);

            Register("Game.SectorGrid", _ => grid);
            Register("Game.EntityId.Generator", _ => idGenerator);
            Register("Game.Match.State", _ => matchState);
            Register("Game.Combat.SpawnOffset", _ => 3);
            Register(
                "Game.Events.PublishGameOver",
                args =>
                {
                    var winner = args.Length > 0 ? (string?)args[0] : null;
                    return new DelegatingCommand(() =>
                    {
                        var repository = Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly");
                        var alive = matchState.CountAliveTargets(repository, (IGameObjectIdSource)repository);
                        RegisterIoCDependencyCombatCommands.ResolveOrEmpty(
                            "Game.Events.PublishGameOver.Server",
                            _gameId,
                            winner!,
                            alive).Execute();
                    });
                });
            Register(
                "Game.Finish",
                _ => new DelegatingCommand(() =>
                {
                    var drained = RegisterIoCDependencyCombatCommands.ResolveOrDefault<IReadOnlyList<ICommandInjecting>>(
                        "Game.Actions.DrainAll",
                        Array.Empty<ICommandInjecting>());
                    var empty = Ioc.Resolve<ICommand>("Commands.Empty");
                    for (var i = 0; i < drained.Count; i++)
                    {
                        drained[i].Inject(empty);
                    }
                }));
            Register(
                "Game.State.Reindex",
                args =>
                {
                    var minNextId = args.Length > 0 ? (int)args[0] : 1;
                    return new DelegatingCommand(() =>
                    {
                        grid.Clear();
                        idGenerator.SyncMinNextId(minNextId);

                        var repository = Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly");
                        var entries = ((IGameObjectIdSource)repository).Ids
                            .Select(id => (Id: id, Item: repository.Get(id)))
                            .ToList();

                        foreach (var ownerId in entries
                            .Where(static entry => entry.Item.TryGetValue("OwnerId", out var rawOwner) && rawOwner is string)
                            .Select(static entry => (string)entry.Item["OwnerId"]))
                        {
                            matchState.AddPlayer(ownerId);
                        }

                        foreach (var entry in entries.Where(static entry => IsIndexable(entry.Item)))
                        {
                            grid.UpdateObject(entry.Id, (Vector)entry.Item["Position"]);
                        }
                    });
                });
        }

        private static bool IsIndexable(IDictionary<string, object> item)
        {
            var isAlive = !item.TryGetValue("IsAlive", out var rawAlive) || rawAlive is not bool alive || alive;
            return isAlive && item.TryGetValue("Position", out var rawPosition) && rawPosition is Vector;
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
