using System.Collections.Concurrent;
using System.Collections.Generic;

namespace SpaceBattle.Lib
{
    public class GameObjectRepository : IReadOnlyGameObjectRepository, IWritableGameObjectRepository
    {
        private static readonly Dictionary<bool, Action> ThrowWhenMissing = new()
        {
            [true] = static () => { },
            [false] = static () => throw new KeyNotFoundException(),
        };

        private readonly ConcurrentDictionary<int, IDictionary<string, object>> _repository;

        public GameObjectRepository()
        {
            _repository = new ConcurrentDictionary<int, IDictionary<string, object>>();
        }

        public IDictionary<string, object> Get(int id)
        {
            return _repository[id];
        }

        public void Set(int id, IDictionary<string, object> gameObject)
        {
            _repository[id] = gameObject;
        }

        public void Remove(int id)
        {
            ThrowWhenMissing[_repository.TryRemove(id, out _)]();
        }
    }
}
