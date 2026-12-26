using System.Runtime.CompilerServices;

namespace SpaceBattle.Lib
{
    public static class GameTransactionsKeyFactory
    {
        public static IEqualityComparer<(IDictionary<string, object> Item, string Key)> Comparer { get; } =
            new GameItemKeyComparer();

        public static Dictionary<(IDictionary<string, object> Item, string Key), object> CreateJournal()
        {
            return new Dictionary<(IDictionary<string, object> Item, string Key), object>(Comparer);
        }

        private sealed class GameItemKeyComparer : IEqualityComparer<(IDictionary<string, object> Item, string Key)>
        {
            public bool Equals(
                (IDictionary<string, object> Item, string Key) x,
                (IDictionary<string, object> Item, string Key) y)
            {
                return ReferenceEquals(x.Item, y.Item) && StringComparer.Ordinal.Equals(x.Key, y.Key);
            }

            public int GetHashCode((IDictionary<string, object> Item, string Key) obj)
            {
                return HashCode.Combine(
                    RuntimeHelpers.GetHashCode(obj.Item),
                    StringComparer.Ordinal.GetHashCode(obj.Key));
            }
        }
    }
}
