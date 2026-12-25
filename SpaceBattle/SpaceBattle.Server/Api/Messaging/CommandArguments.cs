namespace SpaceBattle.Server.Api
{
    public sealed class CommandArguments
    {
        private static readonly Dictionary<bool, Func<string, object?, object>> ValueResolvers =
            new Dictionary<bool, Func<string, object?, object>>
            {
                [false] = static (key, _) => throw new KeyNotFoundException($"Command argument '{key}' was not found."),
                [true] = static (_, value) => value!,
            };

        private readonly IReadOnlyDictionary<string, object> _values;

        public CommandArguments(IReadOnlyDictionary<string, object> values)
        {
            ArgumentNullException.ThrowIfNull(values);

            _values = values;
        }

        public int Count => _values.Count;

        public IEnumerable<KeyValuePair<string, object>> Entries => _values;

        public bool Contains(string key)
        {
            ArgumentNullException.ThrowIfNull(key);

            return _values.ContainsKey(key);
        }

        public T Get<T>(string key)
        {
            ArgumentNullException.ThrowIfNull(key);

            var found = _values.TryGetValue(key, out var value);
            return (T)ValueResolvers[found](key, value);
        }
    }
}
