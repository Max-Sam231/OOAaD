using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace SpaceBattle.Server
{
    public sealed class MatchReplayRegistry : IMatchReplayRegistry
    {
        private readonly ConcurrentDictionary<string, IMatchReplayRecording> _recorders =
            new ConcurrentDictionary<string, IMatchReplayRecording>(StringComparer.Ordinal);

        public void Register(string gameId, IMatchReplayRecording recorder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
            ArgumentNullException.ThrowIfNull(recorder);

            _recorders[gameId] = recorder;
        }

        public bool TryGet(string gameId, [MaybeNullWhen(false)] out IMatchReplayRecording recorder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);

            return _recorders.TryGetValue(gameId, out recorder);
        }

        public bool Unregister(string gameId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameId);

            return _recorders.TryRemove(gameId, out _);
        }
    }
}
