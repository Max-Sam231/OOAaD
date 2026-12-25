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
                        if (RegisterIoCDependencyCombatCommands.TryResolve<ICommand>(
                            "Game.Events.PublishGameOver.Server",
                            out var serverPublish,
                            _gameId,
                            winner!,
                            alive))
                        {
                            serverPublish.Execute();
                        }
                    });
                });
            Register(
                "Game.Finish",
                _ => new DelegatingCommand(() =>
                {
                    if (RegisterIoCDependencyCombatCommands.TryResolve<IReadOnlyList<ICommandInjecting>>(
                        "Game.Actions.DrainAll",
                        out var drained))
                    {
                        var empty = Ioc.Resolve<ICommand>("Commands.Empty");
                        for (var i = 0; i < drained.Count; i++)
                        {
                            drained[i].Inject(empty);
                        }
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
                        foreach (var id in ((IGameObjectIdSource)repository).Ids)
                        {
                            var item = repository.Get(id);
                            if (item.TryGetValue("OwnerId", out var rawOwner) && rawOwner is string ownerId)
                            {
                                matchState.AddPlayer(ownerId);
                            }

                            if (item.TryGetValue("IsAlive", out var rawAlive) && rawAlive is bool isAlive && !isAlive)
                            {
                                continue;
                            }

                            if (item.TryGetValue("Position", out var rawPosition) && rawPosition is Vector position)
                            {
                                grid.UpdateObject(id, position);
                            }
                        }
                    });
                });
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
