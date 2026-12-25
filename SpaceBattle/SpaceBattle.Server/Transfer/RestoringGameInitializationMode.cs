using App;
using SpaceBattle.Lib;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server
{
    public sealed class RestoringGameInitializationMode : IGameInitializationMode
    {
        private static readonly Dictionary<bool, Action<EnumerableGameObjectRepository, SnapshotValueCodecs, int, IDictionary<string, object>>> RestoreItemActions =
            new Dictionary<bool, Action<EnumerableGameObjectRepository, SnapshotValueCodecs, int, IDictionary<string, object>>>
            {
                [true] = MergeAndSetItem,
                [false] = SetNewItem,
            };

        private static readonly Dictionary<bool, Func<ActiveActionDescriptor, SnapshotValueCodecs, CommandArguments?>> DecodeArgsActions =
            new Dictionary<bool, Func<ActiveActionDescriptor, SnapshotValueCodecs, CommandArguments?>>
            {
                [false] = static (_, _) => null,
                [true] = DecodeArgs,
            };

        private static readonly Dictionary<bool, Action<EnumerableGameObjectRepository, ActiveActionDescriptor, ICommandInjecting>> BindBridgePropertyActions =
            new Dictionary<bool, Action<EnumerableGameObjectRepository, ActiveActionDescriptor, ICommandInjecting>>
            {
                [false] = static (_, _, _) => { },
                [true] = static (rawRepository, descriptor, bridge) =>
                    rawRepository.Get(descriptor.GameItemId)[descriptor.PropertyKey] = bridge,
            };

        private static readonly Dictionary<bool, Action<ActiveActionDescriptor, CommandArguments?, ActiveActionRegistry, ICommand, IReadOnlyGameObjectRepository>> RepeaterStepActions =
            new Dictionary<bool, Action<ActiveActionDescriptor, CommandArguments?, ActiveActionRegistry, ICommand, IReadOnlyGameObjectRepository>>
            {
                [false] = static (descriptor, _, activeActions, _, _) => activeActions.Unregister(descriptor.BridgeId),
                [true] = ExecuteActiveAction,
            };

        private static readonly Dictionary<bool, Func<string, IDictionary<string, object>, CommandArguments?, ICommand>> ResolveActionFactories =
            new Dictionary<bool, Func<string, IDictionary<string, object>, CommandArguments?, ICommand>>
            {
                [true] = static (actionType, targetItem, _) => Ioc.Resolve<ICommand>(actionType, targetItem),
                [false] = static (actionType, targetItem, decodedArgs) => Ioc.Resolve<ICommand>(actionType, targetItem, decodedArgs!),
            };

        public int GetInitialNextEntityId(GameSnapshot snapshot)
        {
            return snapshot.NextEntityId;
        }

        public void RestoreStep(GameStepState stepState, GameSnapshot snapshot)
        {
            stepState.Restore(snapshot.CurrentStep);
        }

        public void RestoreItems(
            EnumerableGameObjectRepository rawRepository,
            GameSnapshot snapshot,
            SnapshotValueCodecs codecs)
        {
            var toRemove = rawRepository.Ids.Where(id => !snapshot.Items.ContainsKey(id)).ToList();
            for (var i = 0; i < toRemove.Count; i++)
            {
                rawRepository.Remove(toRemove[i]);
            }

            var remainingIds = new HashSet<int>(rawRepository.Ids);
            foreach (var pair in snapshot.Items)
            {
                var restoredProps = GameSnapshotBuilder.ReadItem(pair.Value, codecs);
                RestoreItemActions[remainingIds.Contains(pair.Key)](rawRepository, codecs, pair.Key, restoredProps);
            }
        }

        public void RestoreWork(
            GameSnapshot snapshot,
            int nextEntityId,
            SnapshotValueCodecs codecs,
            EnumerableGameObjectRepository rawRepository,
            ActiveActionRegistry activeActions,
            PendingCommandJournal journal,
            Game game,
            Func<CommandDescription, CommandDescription> ensureId,
            Func<CommandDescription, PendingCommandJournal, ICommand> buildJournaledCommand)
        {
            Ioc.Resolve<ICommand>("Game.State.Reindex", nextEntityId).Execute();

            for (var i = 0; i < snapshot.ActiveActions.Count; i++)
            {
                var descriptor = snapshot.ActiveActions[i];
                var bridge = Ioc.Resolve<ICommandInjecting>("Commands.CommandInjectable");
                var bridgeCommand = (ICommand)bridge;
                var decodedArgs = DecodeArgsActions[descriptor.Args.Count > 0](descriptor, codecs);
                var repeater = GameInitializationPolicyFactory.CreateCommand(
                    () => ExecuteRepeater(descriptor, decodedArgs, activeActions, bridgeCommand));

                bridge.Inject(repeater);
                activeActions.Register(descriptor, bridge);
                BindBridgePropertyActions[descriptor.PropertyKey.Length > 0 && rawRepository.Ids.Contains(descriptor.GameItemId)](
                    rawRepository,
                    descriptor,
                    bridge);
                game.Receive(bridgeCommand);
            }

            for (var i = 0; i < snapshot.Commands.Count; i++)
            {
                var normalized = ensureId(snapshot.Commands[i]);
                journal.Add(normalized);
                game.Receive(buildJournaledCommand(normalized, journal));
            }
        }

        private static void MergeAndSetItem(
            EnumerableGameObjectRepository rawRepository,
            SnapshotValueCodecs codecs,
            int itemId,
            IDictionary<string, object> restoredProps)
        {
            var merged = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var existingProp in rawRepository.Get(itemId).Where(prop => !codecs.TryWrite(prop.Value, out _)))
            {
                merged[existingProp.Key] = existingProp.Value;
            }

            foreach (var prop in restoredProps)
            {
                merged[prop.Key] = prop.Value;
            }

            rawRepository.Set(
                itemId,
                Ioc.Resolve<IDictionary<string, object>>("Game.Item.Create", merged));
        }

        private static void SetNewItem(
            EnumerableGameObjectRepository rawRepository,
            SnapshotValueCodecs codecs,
            int itemId,
            IDictionary<string, object> restoredProps)
        {
            rawRepository.Set(
                itemId,
                Ioc.Resolve<IDictionary<string, object>>("Game.Item.Create", restoredProps));
        }

        private static CommandArguments? DecodeArgs(ActiveActionDescriptor descriptor, SnapshotValueCodecs codecs)
        {
            var argDict = new Dictionary<string, object>(descriptor.Args.Count, StringComparer.Ordinal);
            foreach (var argPair in descriptor.Args)
            {
                argDict[argPair.Key] = codecs.Read(argPair.Value);
            }

            return GameInitializationPolicyFactory.CreateArguments(argDict);
        }

        private static void ExecuteRepeater(
            ActiveActionDescriptor descriptor,
            CommandArguments? decodedArgs,
            ActiveActionRegistry activeActions,
            ICommand bridgeCommand)
        {
            var readRepo = Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly");
            var idSource = (IGameObjectIdSource)readRepo;
            RepeaterStepActions[idSource.Ids.Contains(descriptor.GameItemId)](
                descriptor,
                decodedArgs,
                activeActions,
                bridgeCommand,
                readRepo);
        }

        private static void ExecuteActiveAction(
            ActiveActionDescriptor descriptor,
            CommandArguments? decodedArgs,
            ActiveActionRegistry activeActions,
            ICommand bridgeCommand,
            IReadOnlyGameObjectRepository readRepo)
        {
            var targetItem = readRepo.Get(descriptor.GameItemId);
            try
            {
                ResolveActionFactories[decodedArgs == null](descriptor.ActionType, targetItem, decodedArgs).Execute();
            }
            catch
            {
                activeActions.Unregister(descriptor.BridgeId);
                throw;
            }

            Ioc.Resolve<ICommandReceiver>("Game.Command.Receiver").Receive(bridgeCommand);
        }
    }
}
