using App;

namespace SpaceBattle.Lib
{
    public sealed class EntitySpawnFactory
    {
        private static readonly Action Noop = static () => { };

        private static readonly Dictionary<bool, Action<Action, Action>> PresenceDispatch =
            new Dictionary<bool, Action<Action, Action>>
            {
                [true] = static (onPresent, _) => onPresent(),
                [false] = static (_, onAbsent) => onAbsent(),
            };

        private static readonly Dictionary<string, Action<int, string>> TickLaunchers =
            new Dictionary<string, Action<int, string>>(StringComparer.Ordinal)
            {
                ["Commands.Empty"] = static (_, _) => { },
            };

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

            raw.TryAdd("Speed", speed);
            raw.TryAdd("IsAlive", true);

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

            PresenceDispatch[grid.Contains(entityId)](
                () =>
                {
                    var survivingItem = repository.Get(entityId);
                    var tickAction = survivingItem.TryGetValue("TickAction", out var rawTick)
                        ? (string)rawTick
                        : "Macro.ProjectileTick";

                    TickLaunchers.GetValueOrDefault(tickAction, LaunchRepeatingBridge)(entityId, tickAction);
                },
                Noop);
        }

        private static void LaunchRepeatingBridge(int entityId, string tickAction)
        {
            var bridge = Ioc.Resolve<ICommandInjecting>("Commands.CommandInjectable");
            var bridgeCommand = (ICommand)bridge;
            var bridgeId = Guid.NewGuid().ToString("N");

            var repeater = new DelegatingCommand(() =>
            {
                var currentGrid = Ioc.Resolve<ISectorGrid>("Game.SectorGrid");
                PresenceDispatch[currentGrid.Contains(entityId)](
                    () =>
                    {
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

                        PresenceDispatch[currentGrid.Contains(entityId)](
                            () => Ioc.Resolve<ICommandReceiver>("Game.Command.Receiver").Receive(bridgeCommand),
                            () => UntrackBridge(bridgeId));
                    },
                    () => UntrackBridge(bridgeId));
            });

            bridge.Inject(repeater);
            TrackBridge(bridgeId, entityId, tickAction, bridge);
            Ioc.Resolve<ICommandReceiver>("Game.Command.Receiver").Receive(bridgeCommand);
        }

        private static void TrackBridge(string bridgeId, int entityId, string tickAction, ICommandInjecting bridge)
        {
            RegisterIoCDependencyCombatCommands.ResolveOrEmpty(
                "Game.Actions.Track",
                bridgeId,
                entityId,
                tickAction,
                string.Empty,
                bridge).Execute();
        }

        private static void UntrackBridge(string bridgeId)
        {
            RegisterIoCDependencyCombatCommands.ResolveOrEmpty("Game.Actions.Untrack", bridgeId).Execute();
        }
    }
}
