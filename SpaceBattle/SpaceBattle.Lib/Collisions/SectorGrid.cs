namespace SpaceBattle.Lib
{
    public sealed class SectorGrid : ISectorGrid, ITransactionParticipant
    {
        private readonly int _sectorSize;
        private readonly Dictionary<int, (int Sx, int Sy)> _objectSectors = new Dictionary<int, (int Sx, int Sy)>();
        private readonly Dictionary<(int Sx, int Sy), HashSet<int>> _buckets = new Dictionary<(int Sx, int Sy), HashSet<int>>();
        private readonly List<Dictionary<int, (int Sx, int Sy)?>> _undoFrames = new List<Dictionary<int, (int Sx, int Sy)?>>();

        public SectorGrid(int sectorSize = 20)
        {
            if (sectorSize <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sectorSize));
            }

            _sectorSize = sectorSize;
        }

        public void UpdateObject(int objectId, Vector position)
        {
            ArgumentNullException.ThrowIfNull(position);

            var sector = ToSector(position);
            var hadPrevious = _objectSectors.TryGetValue(objectId, out var previous);
            if (hadPrevious && previous == sector)
            {
                return;
            }

            RecordUndo(objectId, hadPrevious ? previous : null);
            ApplySector(objectId, sector);
        }

        public void RemoveObject(int objectId)
        {
            if (!_objectSectors.TryGetValue(objectId, out var previous))
            {
                return;
            }

            RecordUndo(objectId, previous);
            ApplyRemove(objectId, previous);
        }

        public void Clear()
        {
            if (_undoFrames.Count > 0)
            {
                var frame = _undoFrames[^1];
                foreach (var pair in _objectSectors)
                {
                    frame.TryAdd(pair.Key, pair.Value);
                }
            }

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
                    if (_buckets.TryGetValue((center.Sx + dx, center.Sy + dy), out var bucket))
                    {
                        foreach (var id in bucket)
                        {
                            if (id != objectId)
                            {
                                neighbors.Add(id);
                            }
                        }
                    }
                }
            }

            return neighbors;
        }

        public void Begin()
        {
            _undoFrames.Add(new Dictionary<int, (int Sx, int Sy)?>());
        }

        public void Commit()
        {
            var frame = _undoFrames[^1];
            _undoFrames.RemoveAt(_undoFrames.Count - 1);

            if (_undoFrames.Count > 0)
            {
                var outer = _undoFrames[^1];
                foreach (var entry in frame)
                {
                    outer.TryAdd(entry.Key, entry.Value);
                }
            }
        }

        public void Rollback()
        {
            var frame = _undoFrames[^1];
            _undoFrames.RemoveAt(_undoFrames.Count - 1);

            foreach (var entry in frame)
            {
                if (entry.Value.HasValue)
                {
                    ApplySector(entry.Key, entry.Value.Value);
                }
                else if (_objectSectors.TryGetValue(entry.Key, out var current))
                {
                    ApplyRemove(entry.Key, current);
                }
            }
        }

        private (int Sx, int Sy) ToSector(Vector position)
        {
            return (
                (int)Math.Floor((double)position[0] / _sectorSize),
                (int)Math.Floor((double)position[1] / _sectorSize));
        }

        private void RecordUndo(int objectId, (int Sx, int Sy)? previous)
        {
            if (_undoFrames.Count > 0)
            {
                _undoFrames[^1].TryAdd(objectId, previous);
            }
        }

        private void ApplySector(int objectId, (int Sx, int Sy) sector)
        {
            if (_objectSectors.TryGetValue(objectId, out var current))
            {
                RemoveFromBucket(current, objectId);
            }

            _objectSectors[objectId] = sector;
            if (!_buckets.TryGetValue(sector, out var bucket))
            {
                bucket = new HashSet<int>();
                _buckets[sector] = bucket;
            }

            bucket.Add(objectId);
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
