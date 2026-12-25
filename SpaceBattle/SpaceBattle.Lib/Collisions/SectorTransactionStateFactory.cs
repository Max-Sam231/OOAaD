namespace SpaceBattle.Lib
{
    public sealed class SectorTransactionStateFactory
    {
        private static readonly ISectorTransactionState DirectState = new DirectSectorTransactionState();

        public static ISectorTransactionState CreateDirect()
        {
            return DirectState;
        }

        private sealed class DirectSectorTransactionState : ISectorTransactionState
        {
            public void RecordUndo(int objectId, Action undoAction)
            {
            }

            public void RecordClear(
                IReadOnlyDictionary<int, (int Sx, int Sy)> snapshot,
                Func<int, (int Sx, int Sy), Action> restoreFactory)
            {
            }

            public void MergeFromChild(IReadOnlyDictionary<int, Action> childUndo)
            {
            }

            public ISectorTransactionState Begin()
            {
                return new ActiveSectorTransactionState(this);
            }

            public ISectorTransactionState Commit()
            {
                throw new InvalidOperationException("No transaction is open.");
            }

            public ISectorTransactionState Rollback()
            {
                throw new InvalidOperationException("No transaction is open.");
            }
        }

        private sealed class ActiveSectorTransactionState : ISectorTransactionState
        {
            private readonly ISectorTransactionState _parent;
            private readonly Dictionary<int, Action> _undoActions = new Dictionary<int, Action>();

            public ActiveSectorTransactionState(ISectorTransactionState parent)
            {
                _parent = parent;
            }

            public void RecordUndo(int objectId, Action undoAction)
            {
                _undoActions.TryAdd(objectId, undoAction);
            }

            public void RecordClear(
                IReadOnlyDictionary<int, (int Sx, int Sy)> snapshot,
                Func<int, (int Sx, int Sy), Action> restoreFactory)
            {
                foreach (var pair in snapshot)
                {
                    _undoActions.TryAdd(pair.Key, restoreFactory(pair.Key, pair.Value));
                }
            }

            public void MergeFromChild(IReadOnlyDictionary<int, Action> childUndo)
            {
                foreach (var pair in childUndo)
                {
                    _undoActions.TryAdd(pair.Key, pair.Value);
                }
            }

            public ISectorTransactionState Begin()
            {
                return new ActiveSectorTransactionState(this);
            }

            public ISectorTransactionState Commit()
            {
                _parent.MergeFromChild(_undoActions);
                return _parent;
            }

            public ISectorTransactionState Rollback()
            {
                foreach (var undo in _undoActions.Values)
                {
                    undo();
                }

                return _parent;
            }
        }
    }
}
