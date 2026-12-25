using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace SpaceBattle.Lib
{
    public class SnapshotValueCodecs
    {
        private static readonly Func<JsonElement, object> UnreadableValueReader =
            _ => throw new InvalidOperationException("The snapshot contains a value that cannot be read.");

        private static readonly Dictionary<bool, Func<string, object?, Func<object, JsonElement>?, Dictionary<string, JsonElement>?>> WriteDispatch =
            new Dictionary<bool, Func<string, object?, Func<object, JsonElement>?, Dictionary<string, JsonElement>?>>
            {
                [false] = (_, _, _) => null,
                [true] = (typeName, value, write) => new Dictionary<string, JsonElement>
                {
                    ["type"] = JsonSerializer.SerializeToElement(typeName),
                    ["value"] = write!(value!),
                },
            };

        private readonly Dictionary<string, Func<object, JsonElement>> _writers = new Dictionary<string, Func<object, JsonElement>>();
        private readonly Dictionary<string, Func<JsonElement, object>> _readers = new Dictionary<string, Func<JsonElement, object>>();

        public void Add(Type type, Func<object, JsonElement> write, Func<JsonElement, object> read)
        {
            _writers[type.FullName!] = write;
            _readers[type.FullName!] = read;
        }

        public bool TryWrite(object? value, [MaybeNullWhen(false)] out Dictionary<string, JsonElement> written)
        {
            var typeName = value?.GetType().FullName ?? "";
            var found = _writers.TryGetValue(typeName, out var write);
            written = WriteDispatch[found](typeName, value, write)!;

            return found;
        }

        public object Read(IReadOnlyDictionary<string, JsonElement> written)
        {
            var hasType = written.TryGetValue("type", out var type);
            var hasValue = written.TryGetValue("value", out var value);
            var reader = hasType && hasValue
                ? _readers.GetValueOrDefault(type.ToString(), UnreadableValueReader)
                : UnreadableValueReader;

            return reader(value);
        }

        public IDictionary<string, object> ReadItem(IReadOnlyDictionary<string, Dictionary<string, JsonElement>> written)
        {
            var result = new Dictionary<string, object>(written.Count, StringComparer.Ordinal);
            foreach (var property in written)
            {
                result[property.Key] = Read(property.Value);
            }

            return result;
        }
    }
}
