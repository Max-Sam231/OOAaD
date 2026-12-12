using App;

namespace SpaceBattle.Lib
{
    public sealed class TransactionalCommandReceiver : ICommandReceiver, ITransactionParticipant
    {
        private readonly ICommandReceiver _inner;
        private readonly List<List<ICommand>> _frames = new List<List<ICommand>>();

        public TransactionalCommandReceiver(ICommandReceiver inner)
        {
            ArgumentNullException.ThrowIfNull(inner);

            _inner = inner;
        }

        public void Receive(ICommand command)
        {
            ArgumentNullException.ThrowIfNull(command);

            if (_frames.Count == 0)
            {
                _inner.Receive(command);
                return;
            }

            _frames[^1].Add(command);
        }

        public void Begin()
        {
            _frames.Add(new List<ICommand>());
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

            foreach (var command in frame)
            {
                _inner.Receive(command);
            }
        }

        public void Rollback()
        {
            _frames.RemoveAt(_frames.Count - 1);
        }
    }
}
