using System.Text.Json.Serialization;

namespace SpaceBattle.Server
{
    public sealed class MatchReplay
    {
        [JsonPropertyName("schema_version")]
        public int SchemaVersion { get; init; } = 1;

        [JsonPropertyName("initial_snapshot")]
        public GameSnapshot InitialSnapshot { get; init; } = null!;

        [JsonPropertyName("commands")]
        public List<CommandDescription> Commands { get; init; } = new List<CommandDescription>();
    }

    public sealed class ReplaySeekRequest
    {
        [JsonPropertyName("replay_json")]
        public string ReplayJson { get; init; } = "";

        [JsonPropertyName("to_step")]
        public long? ToStep { get; init; }

        [JsonPropertyName("rules_config_override")]
        public string? RulesConfigOverride { get; init; }
    }

    public sealed class ReplayBranchRequest
    {
        [JsonPropertyName("replay_json")]
        public string ReplayJson { get; init; } = "";

        [JsonPropertyName("to_step")]
        public long? ToStep { get; init; }

        [JsonPropertyName("new_game_id")]
        public string NewGameId { get; init; } = "";

        [JsonPropertyName("rules_config_override")]
        public string? RulesConfigOverride { get; init; }
    }

    public sealed class ReplayFrame
    {
        [JsonPropertyName("step")]
        public long Step { get; init; }

        [JsonPropertyName("command")]
        public CommandDescription? Command { get; init; }

        [JsonPropertyName("snapshot")]
        public GameSnapshot Snapshot { get; init; } = null!;
    }

    public sealed class ReplayFramesResponse
    {
        [JsonPropertyName("frames")]
        public List<ReplayFrame> Frames { get; init; } = new List<ReplayFrame>();
    }
}
