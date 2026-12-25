using System.Text.Json;

namespace SpaceBattle.Lib
{
    internal static class JsonRuleValidators
    {
        public static void RequireKind(
            JsonElement element,
            JsonValueKind expected,
            Func<string> messageFactory,
            string? paramName = null)
        {
            RuleGuards.ThrowWhen(
                element.ValueKind != expected,
                () => new ArgumentException(messageFactory(), paramName));
        }

        public static JsonElement RequireProperty(
            JsonElement obj,
            string propertyName,
            Func<string> messageFactory)
        {
            var found = obj.TryGetProperty(propertyName, out var element);
            RuleGuards.ThrowWhen(!found, () => new ArgumentException(messageFactory()));
            return element;
        }

        public static JsonElement RequirePropertyOfKind(
            JsonElement obj,
            string propertyName,
            JsonValueKind expected,
            Func<string> messageFactory)
        {
            var element = RequireProperty(obj, propertyName, messageFactory);
            RequireKind(element, expected, messageFactory);
            return element;
        }

        public static string RequireNonEmptyString(
            JsonElement element,
            Func<string> messageFactory)
        {
            RuleGuards.ThrowWhen(
                element.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(element.GetString()),
                () => new ArgumentException(messageFactory()));
            return element.GetString()!;
        }

        public static int RequireInt32(
            JsonElement element,
            Func<string> messageFactory)
        {
            var value = 0;
            RuleGuards.ThrowWhen(
                element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out value),
                () => new ArgumentException(messageFactory()));
            return value;
        }

        public static List<string> RequireStringArray(
            JsonElement arrayElement,
            Func<string> itemMessageFactory)
        {
            var items = new List<string>();
            foreach (var item in arrayElement.EnumerateArray())
            {
                items.Add(RequireNonEmptyString(item, itemMessageFactory));
            }

            return items;
        }

        public static T ReadOptional<T>(
            JsonElement obj,
            string propertyName,
            Func<T> defaultFactory,
            Func<JsonElement, T> reader)
        {
            return obj.TryGetProperty(propertyName, out var element)
                ? reader(element)
                : defaultFactory();
        }
    }
}
