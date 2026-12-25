using System.Diagnostics.CodeAnalysis;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public sealed class GameReceiverRegistry : IGameReceiverRegistry
    {
        private static readonly Dictionary<bool, Func<Dictionary<string, IGameCommandSending>, string, bool>> ConditionalRemoveActions =
            new Dictionary<bool, Func<Dictionary<string, IGameCommandSending>, string, bool>>
            {
                [false] = static (_, _) => false,
                [true] = static (targets, gameId) => targets.Remove(gameId),
            };

        private readonly Dictionary<string, IGameCommandSending> _targets =
            new Dictionary<string, IGameCommandSending>(StringComparer.Ordinal);

        public IReadOnlyCollection<string> GameIds => _targets.Keys;

        public void Set(string gameId, IGameCommandSending target)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
            ArgumentNullException.ThrowIfNull(target);

            _targets[gameId] = target;
        }

        public bool RemoveIfSame(string gameId, IGameCommandSending expected)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
            ArgumentNullException.ThrowIfNull(expected);

            var matches = _targets.TryGetValue(gameId, out var current) && ReferenceEquals(current, expected);
            return ConditionalRemoveActions[matches](_targets, gameId);
        }

        public bool TryGet(string gameId, [MaybeNullWhen(false)] out IGameCommandSending target)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);

            return _targets.TryGetValue(gameId, out target);
        }
    }
}
