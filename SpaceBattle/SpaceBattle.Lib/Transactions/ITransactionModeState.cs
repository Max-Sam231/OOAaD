using System.Diagnostics.CodeAnalysis;

namespace SpaceBattle.Lib
{
    internal interface ITransactionModeState
    {
        bool IsActive { get; }

        ITransactionModeState Begin();

        void Commit();

        void Rollback();

        void MergeFrom(Dictionary<(IDictionary<string, object> Item, string Key), object> journal);

        bool TryWrite(IDictionary<string, object> item, string key, object value);

        void Write(IDictionary<string, object> item, string key, object value);

        bool TryRemove(IDictionary<string, object> item, string key);

        bool Remove(IDictionary<string, object> item, string key);

        void Clear(TransactionalGameItem wrapper, IDictionary<string, object> item);

        bool TryRead(
            IDictionary<string, object> item,
            string key,
            [MaybeNullWhen(false)] out object value,
            out bool isDeleted);

        bool Read(
            IDictionary<string, object> item,
            string key,
            [MaybeNullWhen(false)] out object value);

        void ApplyPending(IDictionary<string, object> item, IDictionary<string, object> view);
    }
}
