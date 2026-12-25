using App;

namespace SpaceBattle.Lib
{
    internal static class TransactionModeStateFactory
    {
        public static ITransactionModeState CreateDirectTransactionState(
            object deletedSentinel,
            Action<ITransactionModeState> setState)
        {
            return new DirectTransactionModeState(deletedSentinel, setState);
        }

        public static ITransactionModeState CreateActiveTransactionState(
            ITransactionModeState parent,
            object deletedSentinel,
            Action<ITransactionModeState> setState)
        {
            return new ActiveTransactionModeState(parent, deletedSentinel, setState);
        }

        public static IRepositoryModeState CreateDirectRepositoryState(
            EnumerableGameObjectRepository inner,
            Action<IRepositoryModeState> setState)
        {
            return new DirectRepositoryModeState(inner, setState);
        }

        public static IRepositoryModeState CreateActiveRepositoryState(
            IRepositoryModeState parent,
            Action<IRepositoryModeState> setState)
        {
            return new ActiveRepositoryModeState(parent, setState);
        }

        public static ICommandReceiverModeState CreateDirectCommandReceiverState(
            ICommandReceiver inner,
            Action<ICommandReceiverModeState> setState)
        {
            return new DirectCommandReceiverModeState(inner, setState);
        }

        public static ICommandReceiverModeState CreateActiveCommandReceiverState(
            ICommandReceiverModeState parent,
            Action<ICommandReceiverModeState> setState)
        {
            return new ActiveCommandReceiverModeState(parent, setState);
        }
    }
}
