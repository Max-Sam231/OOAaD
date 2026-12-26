namespace SpaceBattle.Server
{
    public interface IMatchReplayRecording
    {
        GameSnapshot InitialSnapshot { get; }

        IReadOnlyList<CommandDescription> RecordedCommands { get; }

        void Record(CommandDescription command);

        MatchReplay BuildReplay();
    }
}
