using App;

namespace SpaceBattle.Lib
{
    public sealed class CheckGameOverCommand : ICommand
    {
        private static readonly Action<MatchState, IReadOnlyList<string>>[] Outcomes =
        [
            static (state, _) => CompleteMatch(state, null),
            static (state, alive) => CompleteMatch(state, alive[0]),
            static (_, _) => { },
        ];

        private readonly MatchState _state;

        public CheckGameOverCommand(MatchState state)
        {
            ArgumentNullException.ThrowIfNull(state);

            _state = state;
        }

        public void Execute()
        {
            _state.TryComplete(() =>
            {
                var repository = Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly");
                var aliveByPlayer = _state.CountAliveTargets(repository, (IGameObjectIdSource)repository);
                var alivePlayers = aliveByPlayer
                    .Where(static pair => pair.Value > 0)
                    .Select(static pair => pair.Key)
                    .ToList();

                Outcomes[Math.Min(alivePlayers.Count, 2)](_state, alivePlayers);
            });
        }

        private static void CompleteMatch(MatchState state, string? winner)
        {
            state.Finish(winner);
            Ioc.Resolve<ICommand>("Game.Events.PublishGameOver", winner!).Execute();
            Ioc.Resolve<ICommand>("Game.Finish").Execute();
        }
    }
}
