using System.Diagnostics.CodeAnalysis;

namespace SpaceBattle.Lib
{
    public interface IMatchReplayRegistry
    {
        void Register(string gameId, IMatchReplayRecording recorder);

        bool TryGet(string gameId, [MaybeNullWhen(false)] out IMatchReplayRecording recorder);

        bool Unregister(string gameId);
    }
}
