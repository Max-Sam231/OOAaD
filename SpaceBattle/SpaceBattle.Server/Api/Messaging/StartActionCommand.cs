using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public sealed class StartActionCommand : ICommand
    {
        private readonly int _objectId;
        private readonly object _targetItem;
        private readonly CommandArguments _args;

        public StartActionCommand(int objectId, object targetItem, CommandArguments args)
        {
            ArgumentNullException.ThrowIfNull(targetItem);
            ArgumentNullException.ThrowIfNull(args);

            _objectId = objectId;
            _targetItem = targetItem;
            _args = args;
        }

        public void Execute()
        {
            var action = _args.Get<string>("action");
            var propertyKey = _args.Contains("property_key")
                ? _args.Get<string>("property_key")
                : string.Empty;

            var bridge = Ioc.Resolve<ICommandInjecting>("Commands.CommandInjectable");
            var bridgeCommand = (ICommand)bridge;
            var bridgeId = Guid.NewGuid().ToString("N");

            var repeater = Ioc.Resolve<ICommand>(
                "Game.Actions.Repeater.Create",
                (Action)(() =>
                {
                    try
                    {
                        Ioc.Resolve<ICommand>(action, _targetItem).Execute();
                    }
                    catch
                    {
                        Ioc.Resolve<ICommand>("Game.Actions.Untrack", bridgeId).Execute();
                        throw;
                    }

                    Ioc.Resolve<ICommandReceiver>("Game.Command.Receiver").Receive(bridgeCommand);
                }));

            bridge.Inject(repeater);
            Ioc.Resolve<ICommand>("Game.Actions.Track", bridgeId, _objectId, action, propertyKey, bridge).Execute();
            Ioc.Resolve<ICommandReceiver>("Game.Command.Receiver").Receive(bridgeCommand);
        }
    }
}
