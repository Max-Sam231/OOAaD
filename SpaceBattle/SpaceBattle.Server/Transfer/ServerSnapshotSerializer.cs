using System.Text.Json;

namespace SpaceBattle.Server.Transfer
{
    public static class ServerSnapshotSerializer
    {
        public static string Serialize(ServerSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);

            return JsonSerializer.Serialize(snapshot, SnapshotSerializerOptionsBuilder.Default);
        }

        public static ServerSnapshot Deserialize(string json)
        {
            try
            {
                var snapshot = JsonSerializer.Deserialize<ServerSnapshot>(json, SnapshotSerializerOptionsBuilder.Default);

                if (snapshot == null
                    || snapshot.SchemaVersion != 1
                    || string.IsNullOrEmpty(snapshot.RulesVersion)
                    || snapshot.ThreadCount <= 0
                    || snapshot.GameToThreadMap == null
                    || snapshot.Games == null
                    || snapshot.Games.Count != snapshot.GameToThreadMap.Count)
                {
                    throw new InvalidOperationException("The server snapshot is incomplete.");
                }

                for (var i = 0; i < snapshot.Games.Count; i++)
                {
                    var entry = snapshot.Games[i];
                    if (entry == null)
                    {
                        throw new InvalidOperationException("The server snapshot contains a null game entry.");
                    }

                    GameSnapshotSerializer.Validate(entry.Snapshot);

                    if ((uint)entry.ThreadIndex >= (uint)snapshot.ThreadCount
                        || !snapshot.GameToThreadMap.TryGetValue(entry.Snapshot.GameId, out var mappedIndex)
                        || mappedIndex != entry.ThreadIndex)
                    {
                        throw new InvalidOperationException("The server snapshot thread mapping is inconsistent.");
                    }
                }

                return snapshot;
            }
            catch (JsonException exception)
            {
                throw new InvalidOperationException("The server snapshot is not valid JSON.", exception);
            }
        }
    }
}
