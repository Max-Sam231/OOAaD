using App;

namespace SpaceBattle.Lib
{
    public sealed class RegisterGameRulesCommand : ICommand
    {
        private readonly GameRulesConfig _config;

        public RegisterGameRulesCommand(GameRulesConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            _config = config;
        }

        public void Execute()
        {
            Register("Game.Rules.Version", _ => _config.Version);
            Register("Game.Rules.Config", _ => _config.RawJson);

            RuleGuards.RunWhen(
                _config.VictoryTarget != null,
                () => Register("Game.Victory.TargetType", _ => _config.VictoryTarget!));

            foreach (var action in _config.Actions)
            {
                var orderedSteps = action.OrderedSteps;
                Register("Specs." + action.Name, _ => orderedSteps);

                var strategy = new CreateMacroCommandStrategy(action.Name);
                Register("Macro." + action.Name, args => Ioc.Resolve<ICommand>("Commands.InTransaction", strategy.Resolve(args)));
            }

            RuleGuards.RunWhen(_config.Templates.Count > 0, RegisterTemplates);

            foreach (var collision in _config.Collisions)
            {
                var handlerKey = collision.Value;
                Register("Game.Collision.Handle." + collision.Key, args => Ioc.Resolve<ICommand>(handlerKey, args));
            }

            RuleGuards.RunWhen(_config.Entities.Count > 0, RegisterEntities);
        }

        private void RegisterTemplates()
        {
            foreach (var template in _config.Templates)
            {
                var properties = template.Value;
                Register(
                    "Game.Entity.Template." + template.Key,
                    _ => Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs").ReadItem(properties));
            }

            Register(
                "Game.Entity.Template.Resolve",
                args =>
                {
                    var entityType = (string)args[0];
                    return _config.Templates.TryGetValue(entityType, out var properties)
                        ? Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs").ReadItem(properties)
                        : new Dictionary<string, object>();
                });
        }

        private void RegisterEntities()
        {
            var repository = Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable");
            var codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs");
            var maxId = int.MinValue;

            foreach (var entity in _config.Entities)
            {
                var raw = codecs.ReadItem(entity.Properties);
                var item = Ioc.Resolve<IDictionary<string, object>>("Game.Item.Create", raw);
                repository.Set(entity.Id, item);
                maxId = Math.Max(maxId, entity.Id);
            }

            Ioc.Resolve<ICommand>("Game.State.Reindex", maxId + 1).Execute();
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
