namespace SpaceBattle.Lib
{
    public interface ISectorTransactionState
    {
        void RecordUndo(int objectId, Action undoAction);
        void RecordClear(IReadOnlyDictionary<int, (int Sx, int Sy)> snapshot, Func<int, (int Sx, int Sy), Action> restoreFactory);
        void MergeFromChild(IReadOnlyDictionary<int, Action> childUndo);
        ISectorTransactionState Begin();
        ISectorTransactionState Commit();
        ISectorTransactionState Rollback();
    }
}
