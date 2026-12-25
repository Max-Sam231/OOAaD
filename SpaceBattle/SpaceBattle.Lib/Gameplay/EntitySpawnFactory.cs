using App;

namespace SpaceBattle.Lib
{
    public sealed class EntitySpawnFactory
    {
        public static int Create(
            string entityType,
            string ownerId,
            Vector position,
            Angle angle,
            int speed)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(entityType);
            ArgumentNullException.ThrowIfNull(ownerId);
            ArgumentNullException.ThrowIfNull(position);

            var idGenerator = Ioc.Resolve<IEntityIdGenerating>("Game.EntityId.Generator");
            var id = idGenerator.NextId();
            var template = Ioc.Resolve<IDictionary<string, object>>("Game.Entity.Template.Resolve", entityType);
            var raw = new Dictionary<string, object>(template, StringComparer.Ordinal)
            {
                ["ObjectId"] = id,
                ["ObjectType"] = entityType,
                ["OwnerId"] = ownerId,
                ["Position"] = position,
                ["Angle"] = angle,
            };

            if (!raw.ContainsKey("Speed"))
            {
                raw["Speed"] = speed;
            }

            if (!raw.ContainsKey("IsAlive"))
            {
                raw["IsAlive"] = true;
            }

            var item = Ioc.Resolve<IDictionary<string, object>>("Game.Item.Create", raw);
            Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable").Set(id, item);
            return id;
        }

        public static ICommand CreateLaunchCommand(int entityId)
        {
            var receiver = Ioc.Resolve<ICommandReceiver>("Game.Command.Receiver");
            var firstTickCommand = new DelegatingCommand(() => ExecuteFirstTick(entityId));
            var shootOrder = new Dictionary<string, object>
            {
                ["ProjectileCommand"] = firstTickCommand,
                ["Receiver"] = receiver,
            };

            return Ioc.Resolve<ICommand>("Commands.Shoot", shootOrder);
        }

        private static void ExecuteFirstTick(int entityId)
        {
            var repository = Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly");
            var grid = Ioc.Resolve<ISectorGrid>("Game.SectorGrid");
            var item = repository.Get(entityId);

            var spawnCheck = Ioc.Resolve<ICommand>(
                "Commands.InTransaction",
                Ioc.Resolve<ICommand>(
                    "Commands.Macro",
                    new List<ICommand>
                    {
                        Ioc.Resolve<ICommand>("Commands.UpdateSector", item),
                        Ioc.Resolve<ICommand>("Commands.CheckSectorCollisions", item),
                    }));
            spawnCheck.Execute();

            if (!grid.Contains(entityId))
            {
                return;
            }

            var survivingItem = repository.Get(entityId);
            var tickAction = survivingItem.TryGetValue("TickAction", out var rawTick)
                ? (string)rawTick
                : "Macro.ProjectileTick";

            if (string.Equals(tickAction, "Commands.Empty", StringComparison.Ordinal))
            {
                return;
            }

            var bridge = Ioc.Resolve<ICommandInjecting>("Commands.CommandInjectable");
            var bridgeCommand = (ICommand)bridge;
            var bridgeId = Guid.NewGuid().ToString("N");

            var repeater = new DelegatingCommand(() =>
            {
                var currentGrid = Ioc.Resolve<ISectorGrid>("Game.SectorGrid");
                if (!currentGrid.Contains(entityId))
                {
                    UntrackBridge(bridgeId);
                    return;
                }

                var currentItem = Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly").Get(entityId);
                try
                {
                    Ioc.Resolve<ICommand>(tickAction, currentItem).Execute();
                }
                catch
                {
                    UntrackBridge(bridgeId);
                    throw;
                }

                if (!currentGrid.Contains(entityId))
                {
                    UntrackBridge(bridgeId);
                    return;
                }

                Ioc.Resolve<ICommandReceiver>("Game.Command.Receiver").Receive(bridgeCommand);
            });

            bridge.Inject(repeater);
            TrackBridge(bridgeId, entityId, tickAction, bridge);
            Ioc.Resolve<ICommandReceiver>("Game.Command.Receiver").Receive(bridgeCommand);
        }

        private static void TrackBridge(string bridgeId, int entityId, string tickAction, ICommandInjecting bridge)
        {
            if (RegisterIoCDependencyCombatCommands.TryResolve<ICommand>(
                "Game.Actions.Track",
                out var trackCommand,
                bridgeId,
                entityId,
                tickAction,
                string.Empty,
                bridge))
            {
                trackCommand.Execute();
            }
        }

        private static void UntrackBridge(string bridgeId)
        {
            if (RegisterIoCDependencyCombatCommands.TryResolve<ICommand>(
                "Game.Actions.Untrack",
                out var untrackCommand,
                bridgeId))
            {
                untrackCommand.Execute();
            }
        }
    }
}
