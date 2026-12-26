using App;

namespace SpaceBattle.Lib
{
    public sealed class CollisionOutcomePolicyFactory
    {
        public static IReadOnlyDictionary<bool, ICollisionOutcomePolicy> CreateRelationTable()
        {
            return new Dictionary<bool, ICollisionOutcomePolicy>
            {
                [true] = new FriendlyFireCollisionPolicy(),
                [false] = new HostileCollisionPolicy(),
            };
        }

        private sealed class FriendlyFireCollisionPolicy : ICollisionOutcomePolicy
        {
            public ICommand Resolve(int idA, int idB)
            {
                return Ioc.Resolve<ICommand>("Commands.Empty");
            }
        }

        private sealed class HostileCollisionPolicy : ICollisionOutcomePolicy
        {
            public ICommand Resolve(int idA, int idB)
            {
                return Ioc.Resolve<ICommand>("Commands.Collision.DestroyBoth", idA, idB);
            }
        }
    }
}
