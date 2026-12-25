namespace SpaceBattle.Lib
{
    public sealed class SectorGrid : ISectorGrid, ITransactionParticipant
    {
        private static readonly HashSet<int> EmptyBucket = new HashSet<int>();

        private static readonly Dictionary<bool, Action<SectorGrid, int, (int Sx, int Sy)>> RemoveExistingActions =
            new Dictionary<bool, Action<SectorGrid, int, (int Sx, int Sy)>>
            {
                [false] = static (_, _, _) => { },
                [true] = static (grid, objectId, previous) =>
                {
                    grid._txState.RecordUndo(objectId, () => grid.ApplySector(objectId, previous));
                    grid.ApplyRemove(objectId, previous);
                },
            };

        private static readonly Dictionary<bool, Func<SectorGrid, int, (int Sx, int Sy), IReadOnlyList<int>>> NeighborResolvers =
            new Dictionary<bool, Func<SectorGrid, int, (int Sx, int Sy), IReadOnlyList<int>>>
            {
                [false] = static (_, _, _) => Array.Empty<int>(),
                [true] = static (grid, objectId, center) => grid.CollectNeighbors(objectId, center),
            };

        private static readonly Dictionary<bool, Func<Dictionary<(int Sx, int Sy), HashSet<int>>, (int Sx, int Sy), HashSet<int>?, HashSet<int>>> BucketResolvers =
            new Dictionary<bool, Func<Dictionary<(int Sx, int Sy), HashSet<int>>, (int Sx, int Sy), HashSet<int>?, HashSet<int>>>
            {
                [false] = static (buckets, sector, _) =>
                {
                    var created = new HashSet<int>();
                    buckets[sector] = created;
                    return created;
                },
                [true] = static (_, _, existing) => existing!,
            };

        private static readonly Dictionary<bool, Action<SectorGrid, int, (int Sx, int Sy)>> RemoveIfPresentActions =
            new Dictionary<bool, Action<SectorGrid, int, (int Sx, int Sy)>>
            {
                [false] = static (_, _, _) => { },
                [true] = static (grid, objectId, current) => grid.ApplyRemove(objectId, current),
            };

        private static readonly Dictionary<bool, Action<Dictionary<(int Sx, int Sy), HashSet<int>>, (int Sx, int Sy)>> EmptyBucketCleanupActions =
            new Dictionary<bool, Action<Dictionary<(int Sx, int Sy), HashSet<int>>, (int Sx, int Sy)>>
            {
                [false] = static (_, _) => { },
                [true] = static (buckets, sector) => buckets.Remove(sector),
            };

        private readonly int _sectorSize;
        private readonly Dictionary<int, (int Sx, int Sy)> _objectSectors = new Dictionary<int, (int Sx, int Sy)>();
        private readonly Dictionary<(int Sx, int Sy), HashSet<int>> _buckets = new Dictionary<(int Sx, int Sy), HashSet<int>>();
        private ISectorTransactionState _txState = SectorTransactionStateFactory.CreateDirect();

        public SectorGrid(int sectorSize = 20)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sectorSize);

            _sectorSize = sectorSize;
        }

        public void UpdateObject(int objectId, Vector position)
        {
            ArgumentNullException.ThrowIfNull(position);

            var sector = ToSector(position);
            var hadPrevious = _objectSectors.TryGetValue(objectId, out var previous);
            Action undo = hadPrevious
                ? () => ApplySector(objectId, previous)
                : () => RemoveIfPresent(objectId);

            _txState.RecordUndo(objectId, undo);
            ApplySector(objectId, sector);
        }

        public void RemoveObject(int objectId)
        {
            var found = _objectSectors.TryGetValue(objectId, out var previous);
            RemoveExistingActions[found](this, objectId, previous);
        }

        public void Clear()
        {
            _txState.RecordClear(_objectSectors, (id, sector) => () => ApplySector(id, sector));
            _objectSectors.Clear();
            _buckets.Clear();
        }

        public bool Contains(int objectId)
        {
            return _objectSectors.ContainsKey(objectId);
        }

        public IReadOnlyList<int> GetNeighborIds(int objectId)
        {
            var found = _objectSectors.TryGetValue(objectId, out var center);
            return NeighborResolvers[found](this, objectId, center);
        }

        private List<int> CollectNeighbors(int objectId, (int Sx, int Sy) center)
        {
            var neighbors = new List<int>();
            for (var dx = -1; dx <= 1; dx++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    var bucket = _buckets.GetValueOrDefault((center.Sx + dx, center.Sy + dy), EmptyBucket);
                    foreach (var id in bucket.Where(id => id != objectId))
                    {
                        neighbors.Add(id);
                    }
                }
            }

            return neighbors;
        }

        public void Begin()
        {
            _txState = _txState.Begin();
        }

        public void Commit()
        {
            _txState = _txState.Commit();
        }

        public void Rollback()
        {
            _txState = _txState.Rollback();
        }

        private (int Sx, int Sy) ToSector(Vector position)
        {
            return (
                (int)Math.Floor((double)position[0] / _sectorSize),
                (int)Math.Floor((double)position[1] / _sectorSize));
        }

        private void ApplySector(int objectId, (int Sx, int Sy) sector)
        {
            RemoveIfPresent(objectId);
            _objectSectors[objectId] = sector;
            var found = _buckets.TryGetValue(sector, out var existing);
            var bucket = BucketResolvers[found](_buckets, sector, existing);
            bucket.Add(objectId);
        }

        private void RemoveIfPresent(int objectId)
        {
            var found = _objectSectors.TryGetValue(objectId, out var current);
            RemoveIfPresentActions[found](this, objectId, current);
        }

        private void ApplyRemove(int objectId, (int Sx, int Sy) sector)
        {
            _objectSectors.Remove(objectId);
            RemoveFromBucket(sector, objectId);
        }

        private void RemoveFromBucket((int Sx, int Sy) sector, int objectId)
        {
            var bucket = _buckets[sector];
            bucket.Remove(objectId);
            EmptyBucketCleanupActions[bucket.Count == 0](_buckets, sector);
        }
    }
}
