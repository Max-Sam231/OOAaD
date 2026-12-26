namespace SpaceBattle.Lib
{
    internal static class TransactionModeStateFactory
    {
        public static ITransactionModeState CreateDirectTransaction(object deletedSentinel) =>
            new DirectTransactionModeState(deletedSentinel);

        public static ITransactionModeState CreateActiveTransaction(
            ITransactionModeState parent,
            object deletedSentinel) =>
            new ActiveTransactionModeState(parent, deletedSentinel);

        public static IRepositoryModeState CreateDirectRepository(EnumerableGameObjectRepository inner) =>
            new DirectRepositoryModeState(inner);

        public static IRepositoryModeState CreateActiveRepository(
            IRepositoryModeState parent,
            EnumerableGameObjectRepository inner) =>
            new ActiveRepositoryModeState(parent, inner);

        public static ICommandReceiverModeState CreateDirectReceiver(ICommandReceiver inner) =>
            new DirectCommandReceiverModeState(inner);

        public static ICommandReceiverModeState CreateActiveReceiver(ICommandReceiverModeState parent) =>
            new ActiveCommandReceiverModeState(parent);
    }
}
