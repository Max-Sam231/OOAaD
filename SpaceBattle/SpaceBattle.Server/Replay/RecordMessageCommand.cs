using App;

namespace SpaceBattle.Server
{
    public sealed class RecordMessageCommand : ICommand
    {
        private readonly ICommand _inner;
        private readonly CommandDescription _description;
        private readonly IMatchReplayRecording _recorder;

        public RecordMessageCommand(
            ICommand inner,
            CommandDescription description,
            IMatchReplayRecording recorder)
        {
            ArgumentNullException.ThrowIfNull(inner);
            ArgumentNullException.ThrowIfNull(description);
            ArgumentNullException.ThrowIfNull(recorder);

            _inner = inner;
            _description = description;
            _recorder = recorder;
        }

        public void Execute()
        {
            _inner.Execute();
            _recorder.Record(_description);
        }
    }
}
