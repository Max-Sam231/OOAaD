using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public sealed class RegisterIoCDependencyGameControlCommands : ICommand
    {
        public void Execute()
        {
            Register(
                "Game.Actions.Repeater.Create",
                args => new DelegatingCommand((Action)args[0]));
            Register(
                "Game.Actions.Track",
                args =>
                {
                    var descriptor = new ActiveActionDescriptor
                    {
                        BridgeId = (string)args[0],
                        GameItemId = (int)args[1],
                        ActionType = (string)args[2],
                        PropertyKey = (string)args[3],
                    };
                    var bridge = (ICommandInjecting)args[4];
                    return new DelegatingCommand(() =>
                        Ioc.Resolve<IActiveActionTracking>("Game.Actions.Registry").Register(descriptor, bridge));
                });
            Register(
                "Game.Actions.Untrack",
                args =>
                {
                    var bridgeId = (string)args[0];
                    return new DelegatingCommand(() =>
                        Ioc.Resolve<IActiveActionTracking>("Game.Actions.Registry").Unregister(bridgeId));
                });
            Register(
                "Game.Actions.DrainByObject",
                args => Ioc.Resolve<IActiveActionTracking>("Game.Actions.Registry").Drain((int)args[0]));
            Register(
                "Game.Actions.DrainAll",
                _ => Ioc.Resolve<IActiveActionTracking>("Game.Actions.Registry").DrainAll());
            Register(
                "Game.Events.PublishGameOver.Server",
                args =>
                {
                    var gameId = (string)args[0];
                    var winner = (string?)args[1];
                    var alive = (IReadOnlyDictionary<string, int>)args[2];
                    return new DelegatingCommand(() =>
                    {
                        var connections = Ioc.Resolve<IGameConnectionRegistry>("Server.Connections");
                        if (connections.GetConnectionCount(gameId) == 0)
                        {
                            return;
                        }

                        var step = Ioc.Resolve<long>("Game.Step.Current");
                        var payload = CommandMessageFactory.EncodeGameOver(
                            gameId,
                            step,
                            winner ?? string.Empty,
                            alive);
                        connections.Publish(gameId, payload);
                    });
                });
            Register(
                "Commands.Actions.Start",
                args =>
                {
                    var item = (IDictionary<string, object>)args[0];
                    var objectId = (int)item["ObjectId"];
                    return new StartActionCommand(objectId, item, (CommandArguments)args[1]);
                });
            Register(
                "Commands.Actions.Stop",
                args =>
                {
                    var item = (IDictionary<string, object>)args[0];
                    var objectId = (int)item["ObjectId"];
                    var commandArgs = args.Length > 1 && args[1] is CommandArguments provided
                        ? provided
                        : new CommandArguments(new Dictionary<string, object>());
                    return new StopActionCommand(objectId, commandArgs);
                });
            Register(
                "Commands.Properties.Set",
                args =>
                {
                    var item = (IDictionary<string, object>)args[0];
                    var commandArgs = (CommandArguments)args[1];
                    return new DelegatingCommand(() =>
                    {
                        foreach (var entry in commandArgs.Entries)
                        {
                            item[entry.Key] = entry.Value;
                        }
                    });
                });
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
