using System.Text.Json;

namespace SpaceBattle.Lib
{
    public static class GameSnapshotBuilder
    {
        public static GameSnapshot Build(TransferableGame game, SnapshotValueCodecs codecs)
        {
            ArgumentNullException.ThrowIfNull(game);
            ArgumentNullException.ThrowIfNull(codecs);

            if (game.Transactions.IsActive)
            {
                throw new InvalidOperationException("Cannot build a game snapshot while a transaction is active.");
            }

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
            var result = new Dictionary<string, object>(written.Count, StringComparer.Ordinal);
            foreach (var property in written)
            {
                result[property.Key] = codecs.Read(property.Value);
            }

            return result;
        }

        internal static CommandDescription EnsureId(CommandDescription description)
        {
            if (!string.IsNullOrEmpty(description.Id))
            {
                return description;
            }

            return new CommandDescription
            {
                Id = Guid.NewGuid().ToString("N"),
                GameId = description.GameId,
                PlayerId = description.PlayerId,
                Type = description.Type,
                GameItemId = description.GameItemId,
                Step = description.Step,
                Args = description.Args,
            };
        }

        internal static void CollectOwner(
            IDictionary<string, object> item,
            HashSet<string> seenPlayers,
            List<string> players)
        {
            if (item.TryGetValue("OwnerId", out var rawOwner))
            {
                var ownerId = rawOwner as string;
                if (!string.IsNullOrEmpty(ownerId) && seenPlayers.Add(ownerId))
                {
                    players.Add(ownerId);
                }
            }
        }

        private static Dictionary<string, Dictionary<string, JsonElement>> WriteItem(
            IDictionary<string, object> item,
            SnapshotValueCodecs codecs)
        {
            var written = new Dictionary<string, Dictionary<string, JsonElement>>();

            foreach (var property in item)
            {
                if (codecs.TryWrite(property.Value, out var value))
                {
                    written[property.Key] = value;
                }
            }

            return written;
        }
    }
}
