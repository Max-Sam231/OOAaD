using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpaceBattle.Server.Transfer
{
    public class GameSnapshot
    {
        [JsonPropertyName("schema_version")]
        public int SchemaVersion { get; init; } = 2;

        [JsonPropertyName("game_id")]
        public string GameId { get; init; } = "";

        [JsonPropertyName("rules_version")]
        public string RulesVersion { get; init; } = "1.0.0";

        [JsonPropertyName("rules")]
        public string Rules { get; init; } = "";

        [JsonPropertyName("rules_config")]
        public string RulesConfig { get; init; } = "";

        [JsonPropertyName("current_step")]
        public long CurrentStep { get; init; }

        [JsonPropertyName("next_entity_id")]
        public int NextEntityId { get; init; } = 1;

        [JsonPropertyName("command_limit")]
        public int CommandLimit { get; init; }

        [JsonPropertyName("players")]
        public List<string> Players { get; init; } = new List<string>();

        [JsonPropertyName("is_game_over")]
        public bool IsGameOver { get; init; }

        [JsonPropertyName("winner_player_id")]
        public string? WinnerPlayerId { get; init; }

        [JsonPropertyName("items")]
        public Dictionary<int, Dictionary<string, Dictionary<string, JsonElement>>> Items { get; init; } =
            new Dictionary<int, Dictionary<string, Dictionary<string, JsonElement>>>();

        [JsonPropertyName("active_actions")]
        public List<ActiveActionDescriptor> ActiveActions { get; init; } = new List<ActiveActionDescriptor>();

        [JsonPropertyName("commands")]
        public List<CommandDescription> Commands { get; init; } = new List<CommandDescription>();
    }
}
