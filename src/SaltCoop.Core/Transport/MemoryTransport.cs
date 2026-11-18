using System.Collections.Generic;

namespace SaltCoop.Core.Transport
{
    /// <summary>In-process routing for tests. The first endpoint created is the host (peer 0).</summary>
    public sealed class MemoryHub
    {
        private readonly List<MemoryTransport> _endpoints = new List<MemoryTransport>();

        public MemoryTransport CreateEndpoint()
        {
            var endpoint = new MemoryTransport(this, new PeerId((ulong)_endpoints.Count));
            _endpoints.Add(endpoint);
            return endpoint;
        }

        internal void Route(PeerId from, PeerId to, byte[] data)
        {
            if (to.Value < (ulong)_endpoints.Count) _endpoints[(int)to.Value].Enqueue(from, data);
        }
    }

    public sealed class MemoryTransport : ITransport
    {
        private readonly MemoryHub _hub;
        private readonly PeerId _self;
        private readonly Queue<KeyValuePair<PeerId, byte[]>> _inbox = new Queue<KeyValuePair<PeerId, byte[]>>();
        private readonly HashSet<PeerId> _blocked = new HashSet<PeerId>();

        internal MemoryTransport(MemoryHub hub, PeerId self)
        {
            _hub = hub;
            _self = self;
        }

        public static (MemoryTransport a, MemoryTransport b) CreatePair()
        {
            var hub = new MemoryHub();
            return (hub.CreateEndpoint(), hub.CreateEndpoint());
        }

        public void Send(PeerId peer, byte[] data, SendMode mode)
        {
            if (!_blocked.Contains(peer)) _hub.Route(_self, peer, (byte[])data.Clone());
        }

        public bool TryReceive(out PeerId peer, out byte[] data)
        {
            if (_inbox.Count > 0)
            {
                var item = _inbox.Dequeue();
                peer = item.Key;
                data = item.Value;
                return true;
            }
            peer = default(PeerId);
            data = null;
            return false;
        }

        public void Tick(double nowSeconds) { }

        public void Disconnect(PeerId peer) => _blocked.Add(peer);

        public void Dispose() { }

        internal void Enqueue(PeerId from, byte[] data)
        {
            if (!_blocked.Contains(from)) _inbox.Enqueue(new KeyValuePair<PeerId, byte[]>(from, data));
        }
    }
}
