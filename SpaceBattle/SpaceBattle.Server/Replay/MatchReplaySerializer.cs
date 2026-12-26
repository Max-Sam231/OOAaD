using System.Text.Json;

namespace SpaceBattle.Server
{
    public static class MatchReplaySerializer
    {
        public static string Serialize(MatchReplay replay)
        {
            ArgumentNullException.ThrowIfNull(replay);

            return JsonSerializer.Serialize(replay, SnapshotSerializerOptionsBuilder.Default);
        }

        public static string SerializeFrames(ReplayFramesResponse response)
        {
            ArgumentNullException.ThrowIfNull(response);

            return JsonSerializer.Serialize(response, SnapshotSerializerOptionsBuilder.Default);
        }

        public static MatchReplay Deserialize(string json)
        {
            try
            {
                var replay = JsonSerializer.Deserialize<MatchReplay>(json, SnapshotSerializerOptionsBuilder.Default);
                if (replay == null
                    || replay.SchemaVersion != 1
                    || replay.Commands == null
                    || replay.Commands.Any(command => command == null || string.IsNullOrWhiteSpace(command.Type)))
                {
                    throw new InvalidOperationException("The match replay is incomplete.");
                }

                GameSnapshotSerializer.Validate(replay.InitialSnapshot);
                return replay;
            }
            catch (JsonException exception)
            {
                throw new InvalidOperationException("The match replay is not valid JSON.", exception);
            }
        }
    }
}
