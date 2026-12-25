using App;
using SpaceBattle.Lib;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server
{
    public sealed class FreshGameInitializationMode : IGameInitializationMode
    {
        public int GetInitialNextEntityId(GameSnapshot snapshot)
        {
            return 1;
        }

        public void RestoreStep(GameStepState stepState, GameSnapshot snapshot)
        {
        }

        public void RestoreItems(
            EnumerableGameObjectRepository rawRepository,
            GameSnapshot snapshot,
            SnapshotValueCodecs codecs)
        {
        }

        public void RestoreWork(
            GameSnapshot snapshot,
            int nextEntityId,
            SnapshotValueCodecs codecs,
            EnumerableGameObjectRepository rawRepository,
            ActiveActionRegistry activeActions,
            PendingCommandJournal journal,
            Game game,
            Func<CommandDescription, CommandDescription> ensureId,
            Func<CommandDescription, PendingCommandJournal, ICommand> buildJournaledCommand)
        {
        }
    }
}
