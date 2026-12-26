using System.Diagnostics.CodeAnalysis;

namespace SpaceBattle.Server
{
    public interface IMatchReplayRegistry
    {
        void Register(string gameId, IMatchReplayRecording recorder);

        bool TryGet(string gameId, [MaybeNullWhen(false)] out IMatchReplayRecording recorder);

        bool Unregister(string gameId);
    }
}
