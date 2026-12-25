using System.Text.Json;
using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public static class GameSnapshotBuilder
    {
        private static readonly Dictionary<bool, Action<string, List<string>>> OwnerCollectors =
            new Dictionary<bool, Action<string, List<string>>>
            {
                [false] = static (_, _) => { },
                [true] = static (ownerId, players) => players.Add(ownerId),
            };

        private static readonly Dictionary<bool, Action<Dictionary<string, Dictionary<string, JsonElement>>, string, Dictionary<string, JsonElement>>> PropertyWriters =
            new Dictionary<bool, Action<Dictionary<string, Dictionary<string, JsonElement>>, string, Dictionary<string, JsonElement>>>
            {
                [false] = static (_, _, _) => { },
                [true] = static (written, key, value) => written[key] = value,
            };

        public static GameSnapshot Build(TransferableGame game, SnapshotValueCodecs codecs)
        {
            ArgumentNullException.ThrowIfNull(game);
            ArgumentNullException.ThrowIfNull(codecs);

            SnapshotValidationPolicy.Ensure(
                !game.Transactions.IsActive,
                "Cannot build a game snapshot while a transaction is active.");

            var items = new Dictionary<int, Dictionary<string, Dictionary<string, JsonElement>>>();
            var nextEntityId = Math.Max(1, game.NextEntityId);
            var seenPlayers = new HashSet<string>(StringComparer.Ordinal);
            var players = new List<string>();

            for (var i = 0; i < game.Players.Count; i++)
            {
                seenPlayers.Add(game.Players[i]);
                players.Add(game.Players[i]);
            }

            foreach (var id in game.Repository.Ids)
            {
                var item = game.Repository.Get(id);
                items[id] = WriteItem(item, codecs);
                nextEntityId = Math.Max(nextEntityId, id + 1);
                CollectOwner(item, seenPlayers, players);
            }

            return new GameSnapshot
            {
                SchemaVersion = 2,
                GameId = game.GameId,
                RulesVersion = game.RulesVersion,
                Rules = game.Rules,
                RulesConfig = game.RulesConfig,
                CurrentStep = game.CurrentStep,
                NextEntityId = nextEntityId,
                CommandLimit = game.CommandLimit,
                Players = players,
                IsGameOver = game.IsGameOver,
                WinnerPlayerId = game.WinnerPlayerId,
                Items = items,
                ActiveActions = new List<ActiveActionDescriptor>(game.ActiveActions.Active),
                Commands = new List<CommandDescription>(game.Journal.Pending),
            };
        }

        public static IDictionary<string, object> ReadItem(
            IReadOnlyDictionary<string, Dictionary<string, JsonElement>> written,
            SnapshotValueCodecs codecs)
        {
            return codecs.ReadItem(written);
        }

        internal static void CollectOwner(
            IDictionary<string, object> item,
            HashSet<string> seenPlayers,
            List<string> players)
        {
            var ownerId = item.TryGetValue("OwnerId", out var rawOwner) ? rawOwner as string : null;
            var shouldAdd = !string.IsNullOrEmpty(ownerId) && seenPlayers.Add(ownerId);
            OwnerCollectors[shouldAdd](ownerId!, players);
        }

        private static Dictionary<string, Dictionary<string, JsonElement>> WriteItem(
            IDictionary<string, object> item,
            SnapshotValueCodecs codecs)
        {
            var written = new Dictionary<string, Dictionary<string, JsonElement>>();

            foreach (var property in item)
            {
                var canWrite = codecs.TryWrite(property.Value, out var value);
                PropertyWriters[canWrite](written, property.Key, value!);
            }

            return written;
        }
    }
}
