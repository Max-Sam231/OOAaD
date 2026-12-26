using System.Text.Json;
using App;

namespace SpaceBattle.Lib
{
    public sealed class RegisterIoCDependencyCombatCommands : ICommand
    {
        private const string MissingKeyMessage = "The root scope has no a parent scope.";
        private static readonly ICommand NoopCommand = new DelegatingCommand(static () => { });

        public void Execute()
        {
            var codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs");
            codecs.Add(
                typeof(bool),
                value => JsonSerializer.SerializeToElement((bool)value),
                element => element.GetBoolean());

            new RegisterIoCDependencyAdapter(typeof(IAmmoConsumingObject)).Execute();
            new RegisterIoCDependencyAdapter(typeof(IEntitySpawningObject)).Execute();
            new RegisterIoCDependencyAdapter(typeof(IDestroyingObject)).Execute();
            new RegisterIoCDependencyAdapter(typeof(IShootingObject)).Execute();
            new RegisterIoCDependencyShootCommand().Execute();

            var destructionStates = new Dictionary<bool, IObjectDestructionState>
            {
                [true] = new AliveObjectDestructionState(),
                [false] = new DeadObjectDestructionState(),
            };

            Register("Game.Object.DestructionState", args => destructionStates[(bool)args[0]]);
            Register(
                "Commands.CheckAmmo",
                args => new CheckAmmoCommand(Ioc.Resolve<IAmmoConsumingObject>("Adapters.IAmmoConsumingObject", args)));
            Register(
                "Commands.ConsumeAmmo",
                args => new ConsumeAmmoCommand(Ioc.Resolve<IAmmoConsumingObject>("Adapters.IAmmoConsumingObject", args)));
            Register(
                "Commands.SpawnEntity",
                args => new SpawnEntityCommand(Ioc.Resolve<IEntitySpawningObject>("Adapters.IEntitySpawningObject", args)));
            Register(
                "Commands.Destroy",
                args => new DestroyObjectCommand(Ioc.Resolve<IDestroyingObject>("Adapters.IDestroyingObject", args)));
            Register(
                "Commands.DestroyById",
                args =>
                {
                    var id = (int)args[0];
                    var repository = Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly");
                    return Ioc.Resolve<ICommand>("Commands.Destroy", repository.Get(id));
                });
            Register(
                "Commands.CheckGameOver",
                _ => new CheckGameOverCommand(Ioc.Resolve<MatchState>("Game.Match.State")));
            Register(
                "Macro.ProjectileTick",
                args =>
                {
                    var item = args[0];
                    var macro = Ioc.Resolve<ICommand>(
                        "Commands.Macro",
                        new List<ICommand>
                        {
                            Ioc.Resolve<ICommand>("Commands.Move", item),
                            Ioc.Resolve<ICommand>("Commands.UpdateSector", item),
                            Ioc.Resolve<ICommand>("Commands.CheckSectorCollisions", item),
                        });
                    return Ioc.Resolve<ICommand>("Commands.InTransaction", macro);
                });
            Register(
                "Game.Entity.Create",
                args => EntitySpawnFactory.Create(
                    (string)args[0],
                    (string)args[1],
                    (Vector)args[2],
                    (Angle)args[3],
                    (int)args[4]));
            Register(
                "Game.Entity.Launch",
                args => EntitySpawnFactory.CreateLaunchCommand((int)args[0]));
            Register(
                "Game.Actions.StopByObject",
                args =>
                {
                    var objectId = (int)args[0];
                    return new DelegatingCommand(() =>
                    {
                        var drained = ResolveOrDefault<IReadOnlyList<ICommandInjecting>>(
                            "Game.Actions.DrainByObject",
                            Array.Empty<ICommandInjecting>(),
                            objectId);
                        var empty = Ioc.Resolve<ICommand>("Commands.Empty");
                        for (var i = 0; i < drained.Count; i++)
                        {
                            drained[i].Inject(empty);
                        }
                    });
                });
        }

        internal static T ResolveOrDefault<T>(string dependency, T fallback, params object[] args)
        {
            try
            {
                return Ioc.Resolve<T>(dependency, args);
            }
            catch (Exception ex) when (string.Equals(ex.Message, MissingKeyMessage, StringComparison.Ordinal))
            {
                return fallback;
            }
        }

        internal static ICommand ResolveOrEmpty(string dependency, params object[] args)
        {
            return ResolveOrDefault<ICommand>(dependency, NoopCommand, args);
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
