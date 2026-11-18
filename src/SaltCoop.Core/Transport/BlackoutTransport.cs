using System;

namespace SaltCoop.Core.Transport
{
    /// <summary>
    /// Test only: a link that can go dead for a while. Until the given time nothing is sent and everything that arrives
    /// is thrown away, in both directions, as with the cable pulled.
    /// </summary>
    public sealed class BlackoutTransport : ITransport
    {
        private readonly ITransport _inner;
        private double _now;

        public BlackoutTransport(ITransport inner) { _inner = inner; }

        /// <summary>The link is dead until this time (seconds, the clock Tick is given).</summary>
        public double DeadUntil { get; set; } = double.MinValue;

        private bool Dead => _now < DeadUntil;

        public void Send(PeerId peer, byte[] data, SendMode mode)
        {
            if (!Dead) _inner.Send(peer, data, mode);
        }

        public bool TryReceive(out PeerId peer, out byte[] data)
        {
            while (_inner.TryReceive(out peer, out data))
            {
                if (!Dead) return true;
            }
            peer = default(PeerId);
            data = null;
            return false;
        }

        public void Tick(double nowSeconds)
        {
            _now = nowSeconds;
            _inner.Tick(nowSeconds);
        }

        public void Disconnect(PeerId peer) => _inner.Disconnect(peer);

        public void Dispose() => _inner.Dispose();
    }
}
