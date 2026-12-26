using System.Text.Json.Serialization;

namespace SpaceBattle.Server.Api.Auth
{
    public sealed class AuthTokenPayload
    {
        [JsonPropertyName("user_id")]
        public string UserId { get; init; } = "";

        [JsonPropertyName("username")]
        public string Username { get; init; } = "";

        [JsonPropertyName("role")]
        public string Role { get; init; } = "";

        [JsonPropertyName("exp")]
        public long ExpiresAtUnixSeconds { get; init; }
    }
}
