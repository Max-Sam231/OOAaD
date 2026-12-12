using System.Text.Json;

namespace SpaceBattle.Server.Transfer
{
    public static class SnapshotSerializerOptionsBuilder
    {
        public static JsonSerializerOptions Default { get; } = new JsonSerializerOptions();
    }
}
