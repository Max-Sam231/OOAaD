using SpaceBattle.Lib;

namespace SpaceBattle.Server.Transfer
{
    public sealed class ActiveActionRegistry : IActiveActionTracking
    {
        private readonly List<(ActiveActionDescriptor Descriptor, ICommandInjecting Injectable)> _entries =
            new List<(ActiveActionDescriptor, ICommandInjecting)>();

        public IReadOnlyList<ActiveActionDescriptor> Active
        {
            get
            {
                var result = new List<ActiveActionDescriptor>(_entries.Count);
                for (var i = 0; i < _entries.Count; i++)
                {
                    result.Add(_entries[i].Descriptor);
                }

                return result;
            }
        }

        public void Register(ActiveActionDescriptor descriptor, ICommandInjecting injectable)
        {
            ArgumentNullException.ThrowIfNull(descriptor);
            ArgumentException.ThrowIfNullOrWhiteSpace(descriptor.BridgeId);
            ArgumentException.ThrowIfNullOrWhiteSpace(descriptor.ActionType);
            ArgumentNullException.ThrowIfNull(injectable);

            _entries.RemoveAll(entry => string.Equals(entry.Descriptor.BridgeId, descriptor.BridgeId, StringComparison.Ordinal));
            _entries.Add((descriptor, injectable));
        }

        public bool Unregister(string bridgeId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(bridgeId);

            return _entries.RemoveAll(entry => string.Equals(entry.Descriptor.BridgeId, bridgeId, StringComparison.Ordinal)) > 0;
        }

        public IReadOnlyList<ICommandInjecting> Drain(int gameItemId)
        {
            var drained = new List<ICommandInjecting>();
            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                if (_entries[i].Descriptor.GameItemId == gameItemId)
                {
                    drained.Add(_entries[i].Injectable);
                    _entries.RemoveAt(i);
                }
            }

            drained.Reverse();
            return drained;
        }

        public IReadOnlyList<ICommandInjecting> Drain(int gameItemId, string propertyKey)
        {
            ArgumentNullException.ThrowIfNull(propertyKey);

            var drained = new List<ICommandInjecting>();
            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                var descriptor = _entries[i].Descriptor;
                if (descriptor.GameItemId == gameItemId
                    && string.Equals(descriptor.PropertyKey, propertyKey, StringComparison.Ordinal))
                {
                    drained.Add(_entries[i].Injectable);
                    _entries.RemoveAt(i);
                }
            }

            drained.Reverse();
            return drained;
        }

        public IReadOnlyList<ICommandInjecting> DrainAll()
        {
            var drained = new List<ICommandInjecting>(_entries.Count);
            for (var i = 0; i < _entries.Count; i++)
            {
                drained.Add(_entries[i].Injectable);
            }

            _entries.Clear();
            return drained;
        }
    }
}
