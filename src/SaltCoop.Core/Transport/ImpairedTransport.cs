using System;
using System.Collections.Generic;

namespace SaltCoop.Core.Transport
{
    /// <summary>
    /// Adds outbound delay, jitter and loss. Wrap both ends to impair both directions: a one-way delay of 75 ms on each
    /// side is a 150 ms round trip. Reliable messages are delayed and kept in order but never dropped.
    /// </summary>
    public sealed class ImpairedTransport : ITransport
    {
        private sealed class Pending
        {
            public double Due;
            public long Order;
            public PeerId Peer;
            public byte[] Data;
            public SendMode Mode;
        }

        private readonly ITransport _inner;
        private double _delay;
        private double _jitter;
        private double _loss;
        private readonly Random _random;
        private readonly List<Pending> _queue = new List<Pending>();
        private readonly Dictionary<PeerId, double> _lastReliableDue = new Dictionary<PeerId, double>();
        private double _now;
        private long _order;

        public ImpairedTransport(ITransport inner, double delayMs, double jitterMs, double lossRate, int seed)
        {
            _inner = inner;
            Configure(delayMs, jitterMs, lossRate);
            _random = new Random(seed);
        }

        // The loopback smoke harness switches conditions without interrupting an active fight.
        public void Configure(double delayMs, double jitterMs, double lossRate)
        {
            if (!(delayMs >= 0 && jitterMs >= 0 && lossRate >= 0 && lossRate <= 1))
                throw new ArgumentOutOfRangeException();
            _delay = delayMs / 1000.0;
            _jitter = jitterMs / 1000.0;
            _loss = lossRate;
        }

        public void Send(PeerId peer, byte[] data, SendMode mode)
        {
            if (mode == SendMode.Unreliable && _random.NextDouble() < _loss) return;

            var due = _now + _delay + _random.NextDouble() * _jitter;
            if (mode == SendMode.Reliable)
            {
                if (_lastReliableDue.TryGetValue(peer, out var last) && due < last) due = last;
                _lastReliableDue[peer] = due;
            }
            Insert(new Pending { Due = due, Order = _order++, Peer = peer, Data = (byte[])data.Clone(), Mode = mode });
        }

        public bool TryReceive(out PeerId peer, out byte[] data) => _inner.TryReceive(out peer, out data);

        public void Tick(double nowSeconds)
        {
            _now = nowSeconds;
            var sent = 0;
            while (sent < _queue.Count && _queue[sent].Due <= nowSeconds)
            {
                var p = _queue[sent++];
                _inner.Send(p.Peer, p.Data, p.Mode);
            }
            if (sent > 0) _queue.RemoveRange(0, sent);
            _inner.Tick(nowSeconds);
        }

        public void Disconnect(PeerId peer) => _inner.Disconnect(peer);

        public void Dispose() => _inner.Dispose();

        private void Insert(Pending item)
        {
            var low = 0;
            var high = _queue.Count;
            while (low < high)
            {
                var mid = (low + high) / 2;
                var m = _queue[mid];
                if (m.Due < item.Due || (m.Due == item.Due && m.Order < item.Order)) low = mid + 1;
                else high = mid;
            }
            _queue.Insert(low, item);
        }
    }
}
