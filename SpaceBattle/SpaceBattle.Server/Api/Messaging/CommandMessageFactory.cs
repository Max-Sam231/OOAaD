using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public sealed class CommandMessageFactory : ICommandMessageDecoding
    {
        private delegate bool DecodeResultResolver(
            CommandDescription? parsed,
            [MaybeNullWhen(false)] out CommandDescription message,
            out string errorCode);

        private static readonly Dictionary<bool, DecodeResultResolver> DecodeResults =
            new Dictionary<bool, DecodeResultResolver>
            {
                [false] = ResolveInvalidMessage,
                [true] = ResolveValidMessage,
            };

        private static readonly Dictionary<bool, Func<CommandDescription, SnapshotValueCodecs, CommandArguments?>> ArgumentDecoders =
            new Dictionary<bool, Func<CommandDescription, SnapshotValueCodecs, CommandArguments?>>
            {
                [false] = static (_, _) => null,
                [true] = DecodeNonEmptyArguments,
            };

        private static readonly Dictionary<bool, Action<Utf8JsonWriter, string?>> WinnerWriters =
            new Dictionary<bool, Action<Utf8JsonWriter, string?>>
            {
                [false] = static (writer, _) => writer.WriteNull("winner"),
                [true] = static (writer, winner) => writer.WriteString("winner", winner),
            };

        private static readonly Dictionary<bool, Action<Utf8JsonWriter, string, Dictionary<string, JsonElement>>> PropertyWriters =
            new Dictionary<bool, Action<Utf8JsonWriter, string, Dictionary<string, JsonElement>>>
            {
                [false] = static (_, _, _) => { },
                [true] = WriteEncodedProperty,
            };

        public bool TryDecode(
            ReadOnlySpan<byte> utf8Json,
            [MaybeNullWhen(false)] out CommandDescription message,
            out string errorCode)
        {
            CommandDescription? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<CommandDescription>(utf8Json);
            }
            catch (JsonException)
            {
                message = null;
                errorCode = "invalid_json";
                return false;
            }

            var isValid = parsed != null
                && !string.IsNullOrWhiteSpace(parsed.GameId)
                && !string.IsNullOrWhiteSpace(parsed.Type);
            return DecodeResults[isValid](parsed, out message, out errorCode);
        }

        public ReadOnlyMemory<byte> EncodeError(string code, string gameId, string message)
        {
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("kind", "error");
                writer.WriteString("code", code);
                writer.WriteString("game_id", gameId);
                writer.WriteString("message", message);
                writer.WriteEndObject();
            }

            return buffer.WrittenMemory;
        }

        public static CommandArguments? DecodeArguments(
            CommandDescription description,
            SnapshotValueCodecs codecs)
        {
            ArgumentNullException.ThrowIfNull(description);
            ArgumentNullException.ThrowIfNull(codecs);

            return ArgumentDecoders[description.Args is { Count: > 0 }](description, codecs);
        }

        private static bool ResolveInvalidMessage(
            CommandDescription? parsed,
            [MaybeNullWhen(false)] out CommandDescription message,
            out string errorCode)
        {
            message = null;
            errorCode = "invalid_message";
            return false;
        }

        private static bool ResolveValidMessage(
            CommandDescription? parsed,
            [MaybeNullWhen(false)] out CommandDescription message,
            out string errorCode)
        {
            message = parsed!;
            errorCode = string.Empty;
            return true;
        }

        private static CommandArguments DecodeNonEmptyArguments(
            CommandDescription description,
            SnapshotValueCodecs codecs)
        {
            var decoded = new Dictionary<string, object>(description.Args!.Count, StringComparer.Ordinal);
            foreach (var pair in description.Args)
            {
                decoded[pair.Key] = codecs.Read(pair.Value);
            }

            return new CommandArguments(decoded);
        }

        private static void WriteEncodedProperty(
            Utf8JsonWriter writer,
            string key,
            Dictionary<string, JsonElement> encoded)
        {
            writer.WriteStartObject(key);
            writer.WritePropertyName("type");
            encoded["type"].WriteTo(writer);
            writer.WritePropertyName("value");
            encoded["value"].WriteTo(writer);
            writer.WriteEndObject();
        }

        public static ReadOnlyMemory<byte> EncodeTickState(
            string gameId,
            long step,
            string status,
            string? winner,
            IReadOnlyGameObjectRepository repository,
            IGameObjectIdSource idSource,
            SnapshotValueCodecs codecs)
        {
            ArgumentNullException.ThrowIfNull(repository);
            ArgumentNullException.ThrowIfNull(idSource);
            ArgumentNullException.ThrowIfNull(codecs);

            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("kind", "state");
                writer.WriteString("game_id", gameId);
                writer.WriteNumber("step", step);
                writer.WriteString("status", status);
                WinnerWriters[winner != null](writer, winner);

                writer.WriteStartObject("objects");
                foreach (var id in idSource.Ids)
                {
                    var item = repository.Get(id);
                    writer.WriteStartObject(id.ToString(CultureInfo.InvariantCulture));
                    foreach (var property in item)
                    {
                        PropertyWriters[codecs.TryWrite(property.Value, out var encoded)](writer, property.Key, encoded!);
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            return buffer.WrittenMemory;
        }

        public static ReadOnlyMemory<byte> EncodeGameOver(
            string gameId,
            long step,
            string winner,
            IReadOnlyDictionary<string, int> aliveShips)
        {
            ArgumentNullException.ThrowIfNull(aliveShips);

            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("kind", "game_over");
                writer.WriteString("game_id", gameId);
                writer.WriteNumber("step", step);
                writer.WriteString("status", "finished");
                writer.WriteString("winner", winner);
                writer.WriteStartObject("alive_ships");
                foreach (var pair in aliveShips)
                {
                    writer.WriteNumber(pair.Key, pair.Value);
                }

                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            return buffer.WrittenMemory;
        }
    }
}
