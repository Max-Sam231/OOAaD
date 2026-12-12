using System.Text.Json;

namespace SpaceBattle.Server
{
    public static class SnapshotSerializerOptionsBuilder
    {
        public static JsonSerializerOptions Default { get; } = new JsonSerializerOptions();
    }
}
