using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public sealed class TransactionalReplayRecorder : IMatchReplayRecording, ITransactionParticipant
    {
        private readonly object _sync = new object();
        private readonly List<CommandDescription> _committed = new List<CommandDescription>();
        private readonly List<List<CommandDescription>> _frames = new List<List<CommandDescription>>();

        public TransactionalReplayRecorder(GameSnapshot initialSnapshot)
        {
            ArgumentNullException.ThrowIfNull(initialSnapshot);

            InitialSnapshot = initialSnapshot;
        }

        public GameSnapshot InitialSnapshot { get; }

        public IReadOnlyList<CommandDescription> RecordedCommands
        {
            get
            {
                lock (_sync)
                {
                    return new List<CommandDescription>(_committed);
                }
            }
        }

        public void Record(CommandDescription command)
        {
            ArgumentNullException.ThrowIfNull(command);

            if (_frames.Count == 0)
            {
                lock (_sync)
                {
                    _committed.Add(command);
                }

                return;
            }

            _frames[^1].Add(command);
        }

        public void Begin()
        {
            _frames.Add(new List<CommandDescription>());
        }

        public void Commit()
        {
            var frame = _frames[^1];
            _frames.RemoveAt(_frames.Count - 1);

            if (_frames.Count > 0)
            {
                _frames[^1].AddRange(frame);
                return;
            }

            lock (_sync)
            {
                _committed.AddRange(frame);
            }
        }

        public void Rollback()
        {
            _frames.RemoveAt(_frames.Count - 1);
        }

        public MatchReplay BuildReplay()
        {
            lock (_sync)
            {
                return MatchReplayBuilder.Build(InitialSnapshot, _committed);
            }
        }
    }
}
