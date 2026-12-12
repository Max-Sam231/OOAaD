using System.Text.Json.Serialization;

namespace SpaceBattle.Server.Transfer
{
    public sealed class TransferResponse
    {
        public bool IsSuccess { get; init; }
        public int StatusCode { get; init; }
        public string Error { get; init; } = "";
    }

    public sealed class MigrateStartRequest
    {
        [JsonPropertyName("game_id")]
        public string GameId { get; init; } = "";

        [JsonPropertyName("target_url")]
        public string TargetUrl { get; init; } = "";
    }

    public sealed class MigrateImportRequest
    {
        [JsonPropertyName("game_id")]
        public string GameId { get; init; } = "";

        [JsonPropertyName("snapshot_json")]
        public string SnapshotJson { get; init; } = "";
    }

    public sealed class RemoteMigrationFailedException : InvalidOperationException
    {
        public RemoteMigrationFailedException(int statusCode, string message)
            : base(message)
        {
            StatusCode = statusCode;
        }

        public int StatusCode { get; }
    }
}
