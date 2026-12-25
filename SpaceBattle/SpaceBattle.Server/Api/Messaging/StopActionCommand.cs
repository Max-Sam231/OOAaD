using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public sealed class StopActionCommand : ICommand
    {
        private readonly int _objectId;
        private readonly CommandArguments _args;

        public StopActionCommand(int objectId, CommandArguments args)
        {
            ArgumentNullException.ThrowIfNull(args);

            _objectId = objectId;
            _args = args;
        }

        public void Execute()
        {
            var registry = Ioc.Resolve<IActiveActionTracking>("Game.Actions.Registry");
            var drained = _args.Contains("property_key")
                ? registry.Drain(_objectId, _args.Get<string>("property_key"))
                : registry.Drain(_objectId);

            var empty = Ioc.Resolve<ICommand>("Commands.Empty");
            for (var i = 0; i < drained.Count; i++)
            {
                drained[i].Inject(empty);
            }
        }
    }
}
