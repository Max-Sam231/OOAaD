using App;

namespace SpaceBattle.Lib
{
    public sealed class RegisterIoCDependencyCollisionOutcomes : ICommand
    {
        private const string MissingKeyMessage = "The root scope has no a parent scope.";

        public void Execute()
        {
            var relationPolicies = CollisionOutcomePolicyFactory.CreateRelationTable();

            Register("Game.Collision.Default", _ => Ioc.Resolve<ICommand>("Commands.Empty"));
            Register(
                "Commands.Collision.DestroyBoth",
                args => Ioc.Resolve<ICommand>(
                    "Commands.Macro",
                    new List<ICommand>
                    {
                        Ioc.Resolve<ICommand>("Commands.DestroyById", (int)args[0]),
                        Ioc.Resolve<ICommand>("Commands.DestroyById", (int)args[1]),
                        Ioc.Resolve<ICommand>("Commands.CheckGameOver"),
                    }));
            Register(
                "Commands.Collision.DestroyFirst",
                args => Ioc.Resolve<ICommand>(
                    "Commands.Macro",
                    new List<ICommand>
                    {
                        Ioc.Resolve<ICommand>("Commands.DestroyById", (int)args[0]),
                        Ioc.Resolve<ICommand>("Commands.CheckGameOver"),
                    }));
            Register(
                "Commands.Collision.DestroySecond",
                args => Ioc.Resolve<ICommand>(
                    "Commands.Macro",
                    new List<ICommand>
                    {
                        Ioc.Resolve<ICommand>("Commands.DestroyById", (int)args[1]),
                        Ioc.Resolve<ICommand>("Commands.CheckGameOver"),
                    }));
            Register(
                "Commands.Collision.DestroyIfEnemy",
                args =>
                {
                    var idA = (int)args[0];
                    var idB = (int)args[1];
                    var ownerA = ResolveOwner(idA);
                    var ownerB = ResolveOwner(idB);
                    var isFriendlyFire = ownerA.Length > 0 && string.Equals(ownerA, ownerB, StringComparison.Ordinal);
                    return relationPolicies[isFriendlyFire].Resolve(idA, idB);
                });
            Register(
                "Game.Collision.Handle.Ship.Ship",
                args => Ioc.Resolve<ICommand>("Commands.Collision.DestroyBoth", (int)args[0], (int)args[1]));
            Register(
                "Game.Collision.Handle.Ship.Torpedo",
                args => Ioc.Resolve<ICommand>("Commands.Collision.DestroyIfEnemy", (int)args[0], (int)args[1]));
            Register(
                "Game.Collision.Handle.Torpedo.Torpedo",
                args => Ioc.Resolve<ICommand>(
                    "Commands.Macro",
                    new List<ICommand>
                    {
                        Ioc.Resolve<ICommand>("Commands.DestroyById", (int)args[0]),
                        Ioc.Resolve<ICommand>("Commands.DestroyById", (int)args[1]),
                    }));
            Register(
                "Game.Collision.Event",
                args =>
                {
                    var pair = new[] { (IdentifiedCollidingObject)args[0], (IdentifiedCollidingObject)args[1] };
                    Array.Sort(pair, static (left, right) => string.CompareOrdinal(left.ObjectType, right.ObjectType));

                    var key = $"Game.Collision.Handle.{pair[0].ObjectType}.{pair[1].ObjectType}";
                    try
                    {
                        return Ioc.Resolve<ICommand>(key, pair[0].ObjectId, pair[1].ObjectId);
                    }
                    catch (Exception ex) when (string.Equals(ex.Message, MissingKeyMessage, StringComparison.Ordinal))
                    {
                        return Ioc.Resolve<ICommand>("Game.Collision.Default", pair[0].ObjectId, pair[1].ObjectId);
                    }
                });
        }

        private static string ResolveOwner(int objectId)
        {
            var repository = Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly");
            return Ioc.Resolve<string>("Game.Item.Owner", repository.Get(objectId));
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
