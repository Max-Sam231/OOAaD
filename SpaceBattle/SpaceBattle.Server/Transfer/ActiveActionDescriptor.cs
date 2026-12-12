using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpaceBattle.Server.Transfer
{
    public sealed class ActiveActionDescriptor
    {
        [JsonPropertyName("bridge_id")]
        public string BridgeId { get; init; } = "";

        [JsonPropertyName("game_item_id")]
        public int GameItemId { get; init; }

        [JsonPropertyName("action_type")]
        public string ActionType { get; init; } = "";

        [JsonPropertyName("property_key")]
        public string PropertyKey { get; init; } = "";

        [JsonPropertyName("args")]
        public Dictionary<string, Dictionary<string, JsonElement>> Args { get; init; } =
            new Dictionary<string, Dictionary<string, JsonElement>>();
    }
}
