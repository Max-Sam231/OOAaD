using System.Text.Json.Serialization;

namespace SpaceBattle.Server.Transfer
{
    public sealed class ServerSnapshot
    {
        [JsonPropertyName("schema_version")]
        public int SchemaVersion { get; init; } = 1;

        [JsonPropertyName("rules_version")]
        public string RulesVersion { get; init; } = "1.0.0";

        [JsonPropertyName("thread_count")]
        public int ThreadCount { get; init; }

        [JsonPropertyName("game_to_thread_map")]
        public Dictionary<string, int> GameToThreadMap { get; init; } = new Dictionary<string, int>();

        [JsonPropertyName("games")]
        public List<ServerGameSnapshotEntry> Games { get; init; } = new List<ServerGameSnapshotEntry>();
    }

    public sealed class ServerGameSnapshotEntry
    {
        [JsonPropertyName("thread_index")]
        public int ThreadIndex { get; init; }

        [JsonPropertyName("snapshot")]
        public GameSnapshot Snapshot { get; init; } = null!;
    }
}
