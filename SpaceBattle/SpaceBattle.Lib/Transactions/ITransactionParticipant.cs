namespace SpaceBattle.Lib
{
    public interface ITransactionParticipant
    {
        void Begin();
        void Commit();
        void Rollback();
    }
}
