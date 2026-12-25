using System.Collections.Concurrent;
using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public static class GameProxyStateFactory
    {
        private static readonly Dictionary<bool, Func<ConcurrentQueue<ICommand>, GameQuantumState, ITryCommandReceiver?, Action, Action, IGameProxyState>> InitialStateFactories =
            new Dictionary<bool, Func<ConcurrentQueue<ICommand>, GameQuantumState, ITryCommandReceiver?, Action, Action, IGameProxyState>>
            {
                [true] = static (queue, quantumState, _, onQueueEmpty, onRetired) =>
                    CreateBuffering(queue, quantumState, onQueueEmpty, onRetired),
                [false] = static (queue, quantumState, target, onQueueEmpty, onRetired) =>
                    CreateDraining(queue, quantumState, target!, onQueueEmpty, onRetired),
            };

        public static IGameProxyState CreateInitial(
            ConcurrentQueue<ICommand> queue,
            GameQuantumState quantumState,
            ITryCommandReceiver? initialTarget,
            Action onQueueEmpty,
            Action onRetired)
        {
            return InitialStateFactories[initialTarget == null](
                queue,
                quantumState,
                initialTarget,
                onQueueEmpty,
                onRetired);
        }

        public static IGameProxyState CreateBuffering(
            ConcurrentQueue<ICommand> queue,
            GameQuantumState quantumState,
            Action onQueueEmpty,
            Action onRetired)
        {
            return new BufferingProxyState(queue, quantumState, onQueueEmpty, onRetired);
        }

        public static IGameProxyState CreateDraining(
            ConcurrentQueue<ICommand> queue,
            GameQuantumState quantumState,
            ITryCommandReceiver target,
            Action onQueueEmpty,
            Action onRetired)
        {
            return new DrainingProxyState(queue, quantumState, target, onQueueEmpty, onRetired);
        }

        public static IGameProxyState CreateRetired(IGameProxyState delegateState)
        {
            return new RetiredProxyState(delegateState);
        }
    }
}
