using System.Diagnostics.CodeAnalysis;
using App;

namespace SpaceBattle.Lib
{
    public class RoundRobinGameScheduler : IGameScheduler
    {
        private static readonly Dictionary<bool, Action<Queue<ICommand>, ICommand>> EnqueueStrategies =
            new Dictionary<bool, Action<Queue<ICommand>, ICommand>>
            {
                [true] = (order, game) => order.Enqueue(game),
                [false] = (_, _) => { },
            };

        private static readonly Dictionary<bool, Action<HashSet<ICommand>, ICommand?>> RemoveStrategies =
            new Dictionary<bool, Action<HashSet<ICommand>, ICommand?>>
            {
                [true] = (ready, game) => ready.Remove(game!),
                [false] = (_, _) => { },
            };

        private readonly Queue<ICommand> _order = new Queue<ICommand>();
        private readonly HashSet<ICommand> _ready = new HashSet<ICommand>();

        public bool HasReady => _order.Count > 0;

        public void MakeReady(ICommand game)
        {
            EnqueueStrategies[_ready.Add(game)](_order, game);
        }

        public bool TryTakeReady([MaybeNullWhen(false)] out ICommand game)
        {
            var dequeued = _order.TryDequeue(out game);
            RemoveStrategies[dequeued](_ready, game);

            return dequeued;
        }
    }
}
