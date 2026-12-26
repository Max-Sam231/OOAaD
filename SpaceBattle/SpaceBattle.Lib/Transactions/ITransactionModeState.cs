using System.Diagnostics.CodeAnalysis;

namespace SpaceBattle.Lib
{
    internal interface ITransactionModeState
    {
        bool IsActive { get; }

        ITransactionModeState Begin();

        ITransactionModeState Commit();

        ITransactionModeState Rollback();

        void AbsorbCommitted(Dictionary<(IDictionary<string, object> Item, string Key), object> journal);

        void Write(IDictionary<string, object> item, string key, object value);

        bool Remove(IDictionary<string, object> item, string key);

        void Clear(IDictionary<string, object> item, Func<ICollection<string>> keysProvider);

        bool TryWrite(IDictionary<string, object> item, string key, object value);

        bool TryRemove(IDictionary<string, object> item, string key);

        bool TryRead(
            IDictionary<string, object> item,
            string key,
            [MaybeNullWhen(false)] out object value,
            out bool isDeleted);

        void ApplyPending(IDictionary<string, object> item, IDictionary<string, object> view);
    }
}
