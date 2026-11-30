using System.Text.Json;

namespace SpaceBattle.Lib
{
    public static class SnapshotSerializerOptionsBuilder
    {
        public static JsonSerializerOptions Default { get; } = new JsonSerializerOptions();
    }
}
