using App;
using SpaceBattle.Lib;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server
{
    public interface IGameInitializationMode
    {
        int GetInitialNextEntityId(GameSnapshot snapshot);

        void RestoreStep(GameStepState stepState, GameSnapshot snapshot);

        void RestoreItems(
            EnumerableGameObjectRepository rawRepository,
            GameSnapshot snapshot,
            SnapshotValueCodecs codecs);

        void RestoreWork(
            GameSnapshot snapshot,
            int nextEntityId,
            SnapshotValueCodecs codecs,
            EnumerableGameObjectRepository rawRepository,
            ActiveActionRegistry activeActions,
            PendingCommandJournal journal,
            Game game,
            Func<CommandDescription, CommandDescription> ensureId,
            Func<CommandDescription, PendingCommandJournal, ICommand> buildJournaledCommand);
    }
}
