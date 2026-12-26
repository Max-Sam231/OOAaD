using System.Text.Json;
using System.Text.Json.Serialization;
using SpaceBattle.Server.Api.Auth;

namespace SpaceBattle.Server.Api.Controllers
{
    public sealed class RegisterUserRequest
    {
        [JsonPropertyName("username")]
        public string Username { get; init; } = "";

        [JsonPropertyName("password")]
        public string Password { get; init; } = "";

        [JsonPropertyName("role")]
        public string Role { get; init; } = UserRole.Player;
    }

    public sealed class LoginRequest
    {
        [JsonPropertyName("username")]
        public string Username { get; init; } = "";

        [JsonPropertyName("password")]
        public string Password { get; init; } = "";
    }

    public sealed class AdminUpsertRequest
    {
        [JsonPropertyName("username")]
        public string Username { get; init; } = "";

        [JsonPropertyName("password")]
        public string Password { get; init; } = "";
    }

    public sealed class CreateGameRequest
    {
        [JsonPropertyName("game_id")]
        public string? GameId { get; init; }

        [JsonPropertyName("rules_json")]
        public string RulesJson { get; init; } = "";

        [JsonPropertyName("thread_index")]
        public int ThreadIndex { get; init; }

        [JsonPropertyName("command_limit")]
        public int CommandLimit { get; init; } = 100;
    }

    public sealed class GameSummaryDto
    {
        [JsonPropertyName("game_id")]
        public string GameId { get; init; } = "";

        [JsonPropertyName("thread_index")]
        public int ThreadIndex { get; init; }

        [JsonPropertyName("rules_version")]
        public string RulesVersion { get; init; } = "";

        [JsonPropertyName("current_step")]
        public long CurrentStep { get; init; }

        [JsonPropertyName("connections_count")]
        public int ConnectionsCount { get; init; }

        [JsonPropertyName("status")]
        public string Status { get; init; } = "running";
    }

    public sealed class MigrateThreadRequest
    {
        [JsonPropertyName("game_id")]
        public string GameId { get; init; } = "";

        [JsonPropertyName("target_thread_index")]
        public int TargetThreadIndex { get; init; }
    }

    public sealed class ClusterThreadStateDto
    {
        [JsonPropertyName("index")]
        public int Index { get; init; }

        [JsonPropertyName("queue_depth")]
        public int QueueDepth { get; init; }

        [JsonPropertyName("active_proxies")]
        public int ActiveProxies { get; init; }

        [JsonPropertyName("games")]
        public IReadOnlyList<string> Games { get; init; } = Array.Empty<string>();
    }

    public sealed class ClusterStateDto
    {
        [JsonPropertyName("node_name")]
        public string NodeName { get; init; } = "";

        [JsonPropertyName("scope_version")]
        public int ScopeVersion { get; init; }

        [JsonPropertyName("ingress_paused")]
        public bool IngressPaused { get; init; }

        [JsonPropertyName("threads")]
        public IReadOnlyList<ClusterThreadStateDto> Threads { get; init; } = Array.Empty<ClusterThreadStateDto>();

        [JsonPropertyName("recent_exceptions")]
        public IReadOnlyList<string> RecentExceptions { get; init; } = Array.Empty<string>();
    }

    public static class ControlApiRequestBuilder
    {
        private static readonly Dictionary<AuthOperationStatus, Func<AuthResult, (int StatusCode, string Body)>> AuthResponses =
            new Dictionary<AuthOperationStatus, Func<AuthResult, (int StatusCode, string Body)>>
            {
                [AuthOperationStatus.Succeeded] = static result =>
                    (result.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK, SerializeAuthSuccess(result)),
                [AuthOperationStatus.Conflict] = static result =>
                    (StatusCodes.Status409Conflict, SerializeError(result.Error)),
                [AuthOperationStatus.InvalidInput] = static result =>
                    (StatusCodes.Status400BadRequest, SerializeError(result.Error)),
                [AuthOperationStatus.Unauthorized] = static result =>
                    (StatusCodes.Status401Unauthorized, SerializeError(result.Error)),
            };

        public static (int StatusCode, string Body) ExecuteAuthRegister(string rawBody, IAuthService authService)
        {
            if (!TryDeserialize<RegisterUserRequest>(rawBody, out var request))
            {
                return (StatusCodes.Status400BadRequest, "{\"error\":\"invalid_json\"}");
            }

            var result = authService.Register(request.Username, request.Password, request.Role);
            return AuthResponses[result.Status](result);
        }

        public static (int StatusCode, string Body) ExecuteAuthLogin(string rawBody, IAuthService authService)
        {
            if (!TryDeserialize<LoginRequest>(rawBody, out var request))
            {
                return (StatusCodes.Status400BadRequest, "{\"error\":\"invalid_json\"}");
            }

            var result = authService.Login(request.Username, request.Password);
            return AuthResponses[result.Status](result);
        }

        public static (int StatusCode, string Body) ExecuteAuthAdmins(string rawBody, IAuthService authService)
        {
            if (!TryDeserialize<AdminUpsertRequest>(rawBody, out var request))
            {
                return (StatusCodes.Status400BadRequest, "{\"error\":\"invalid_json\"}");
            }

            var result = authService.CreateOrPromoteAdmin(request.Username, request.Password);
            return AuthResponses[result.Status](result);
        }

        public static (int StatusCode, string Body) ExecuteCreateGame(
            string rawBody,
            Func<string?, string, int, int, (int StatusCode, string Body)> createGame)
        {
            if (!TryDeserialize<CreateGameRequest>(rawBody, out var request))
            {
                return (StatusCodes.Status400BadRequest, "{\"error\":\"invalid_json\"}");
            }

            return createGame(request.GameId, request.RulesJson, request.ThreadIndex, request.CommandLimit);
        }

        public static (int StatusCode, string Body) ExecuteMigrateThread(
            string rawBody,
            Func<string, int, (int StatusCode, string Body)> migrateThread)
        {
            if (!TryDeserialize<MigrateThreadRequest>(rawBody, out var request))
            {
                return (StatusCodes.Status400BadRequest, "{\"error\":\"invalid_json\"}");
            }

            if (string.IsNullOrWhiteSpace(request.GameId))
            {
                return (StatusCodes.Status400BadRequest, "{\"error\":\"invalid_request\"}");
            }

            return migrateThread(request.GameId, request.TargetThreadIndex);
        }

        public static string SerializeJson<T>(T value)
        {
            return JsonSerializer.Serialize(value, SnapshotSerializerOptionsBuilder.Default);
        }

        public static string SerializeError(string error)
        {
            return JsonSerializer.Serialize(
                new Dictionary<string, string>(StringComparer.Ordinal) { ["error"] = error },
                SnapshotSerializerOptionsBuilder.Default);
        }

        private static string SerializeAuthSuccess(AuthResult result)
        {
            return JsonSerializer.Serialize(
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["user_id"] = result.UserId,
                    ["username"] = result.Username,
                    ["role"] = result.Role,
                    ["token"] = result.Token,
                },
                SnapshotSerializerOptionsBuilder.Default);
        }

        private static bool TryDeserialize<T>(string rawBody, out T value) where T : class
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<T>(rawBody, SnapshotSerializerOptionsBuilder.Default);
                if (parsed == null)
                {
                    value = null!;
                    return false;
                }

                value = parsed;
                return true;
            }
            catch (JsonException)
            {
                value = null!;
                return false;
            }
        }
    }
}
