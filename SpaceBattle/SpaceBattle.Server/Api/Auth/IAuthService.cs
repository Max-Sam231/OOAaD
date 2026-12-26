using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace SpaceBattle.Server.Api.Auth
{
    public enum AuthOperationStatus
    {
        Succeeded,
        Conflict,
        InvalidInput,
        Unauthorized,
    }

    public sealed class AuthResult
    {
        public AuthOperationStatus Status { get; init; }

        public bool Created { get; init; }

        public string UserId { get; init; } = "";

        public string Username { get; init; } = "";

        public string Role { get; init; } = "";

        public string Token { get; init; } = "";

        public string Error { get; init; } = "";
    }

    public sealed class UserSummary
    {
        [JsonPropertyName("user_id")]
        public string UserId { get; init; } = "";

        [JsonPropertyName("username")]
        public string Username { get; init; } = "";

        [JsonPropertyName("role")]
        public string Role { get; init; } = "";

        [JsonPropertyName("created_at_utc")]
        public DateTime CreatedAtUtc { get; init; }
    }

    public sealed class AuthValidationResult
    {
        public bool IsAllowed { get; init; }

        public int StatusCode { get; init; }

        public string ErrorBody { get; init; } = "";

        public AuthTokenPayload? Payload { get; init; }
    }

    public interface IAuthService
    {
        AuthResult Register(string? username, string? password, string? role);

        AuthResult Login(string? username, string? password);

        bool TryValidateToken(string? token, [MaybeNullWhen(false)] out AuthTokenPayload payload);

        IReadOnlyList<UserSummary> ListUsers();

        AuthResult CreateOrPromoteAdmin(string? username, string? password);
    }
}
