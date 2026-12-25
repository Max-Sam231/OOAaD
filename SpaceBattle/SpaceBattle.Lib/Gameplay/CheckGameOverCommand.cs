using App;

namespace SpaceBattle.Lib
{
    public sealed class CheckGameOverCommand : ICommand
    {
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

                var alivePlayersCount = 0;
                string? soleSurvivor = null;
                foreach (var pair in aliveByPlayer)
                {
                    if (pair.Value > 0)
                    {
                        alivePlayersCount++;
                        soleSurvivor = pair.Key;
                    }
                }

                if (alivePlayersCount > 1)
                {
                    return;
                }

                var winner = alivePlayersCount == 1 ? soleSurvivor : null;
                _state.Finish(winner);
                Ioc.Resolve<ICommand>("Game.Events.PublishGameOver", winner!).Execute();
                Ioc.Resolve<ICommand>("Game.Finish").Execute();
            });
        }
    }
}
