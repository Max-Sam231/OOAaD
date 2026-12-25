namespace SpaceBattle.Lib
{
    public sealed class SectorGrid : ISectorGrid, ITransactionParticipant
    {
        private static readonly HashSet<int> EmptyBucket = new HashSet<int>();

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
            if (!_objectSectors.TryGetValue(objectId, out var previous))
            {
                return;
            }

            _txState.RecordUndo(objectId, () => ApplySector(objectId, previous));
            ApplyRemove(objectId, previous);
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
            if (!_objectSectors.TryGetValue(objectId, out var center))
            {
                return Array.Empty<int>();
            }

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
            if (!_buckets.TryGetValue(sector, out var bucket))
            {
                bucket = new HashSet<int>();
                _buckets[sector] = bucket;
            }

            bucket.Add(objectId);
        }

        private void RemoveIfPresent(int objectId)
        {
            if (_objectSectors.TryGetValue(objectId, out var current))
            {
                ApplyRemove(objectId, current);
            }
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
            if (bucket.Count == 0)
            {
                _buckets.Remove(sector);
            }
        }
    }
}
