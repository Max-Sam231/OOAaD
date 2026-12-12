using System.Text.Json;

namespace SpaceBattle.Server.Transfer
{
    public static class GameSnapshotSerializer
    {
        public static string Serialize(GameSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);

            return JsonSerializer.Serialize(snapshot, SnapshotSerializerOptionsBuilder.Default);
        }

        public static GameSnapshot Deserialize(string json)
        {
            try
            {
                var snapshot = JsonSerializer.Deserialize<GameSnapshot>(json, SnapshotSerializerOptionsBuilder.Default);
                Validate(snapshot);
                return snapshot!;
            }
            catch (JsonException exception)
            {
                throw new InvalidOperationException("The game snapshot is not valid JSON.", exception);
            }
        }

        internal static void Validate(GameSnapshot? snapshot)
        {
            if (snapshot == null
                || snapshot.SchemaVersion != 2
                || string.IsNullOrWhiteSpace(snapshot.GameId)
                || string.IsNullOrEmpty(snapshot.RulesVersion)
                || snapshot.Rules == null
                || snapshot.RulesConfig == null
                || (snapshot.Rules.Length == 0 && snapshot.RulesConfig.Length == 0)
                || snapshot.CurrentStep < 0
                || snapshot.NextEntityId <= 0
                || snapshot.CommandLimit <= 0
                || snapshot.Players == null
                || snapshot.Players.Any(string.IsNullOrWhiteSpace)
                || snapshot.Items == null
                || snapshot.ActiveActions == null
                || snapshot.Commands == null
                || snapshot.Items.Values.Any(item => item == null || item.Values.Any(value => value == null))
                || snapshot.ActiveActions.Any(action =>
                    action == null
                    || string.IsNullOrWhiteSpace(action.BridgeId)
                    || string.IsNullOrWhiteSpace(action.ActionType)
                    || action.PropertyKey == null
                    || action.Args == null)
                || snapshot.Commands.Any(command => command == null))
            {
                throw new InvalidOperationException("The game snapshot is incomplete.");
            }
        }
    }
}
