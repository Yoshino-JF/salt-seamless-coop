using System;

namespace SaltCoop.Core.Transport
{
    public enum SendMode { Reliable, Unreliable }

    public readonly struct PeerId : IEquatable<PeerId>
    {
        public readonly ulong Value;

        public PeerId(ulong value) { Value = value; }

        public static PeerId Host => new PeerId(0);

        public bool Equals(PeerId o) => Value == o.Value;
        public override bool Equals(object o) => o is PeerId p && Equals(p);
        public override int GetHashCode() => Value.GetHashCode();
        public override string ToString() => Value.ToString();
        public static bool operator ==(PeerId a, PeerId b) => a.Value == b.Value;
        public static bool operator !=(PeerId a, PeerId b) => a.Value != b.Value;
    }

    public sealed class TransportException : Exception
    {
        public TransportException(string message, Exception inner = null) : base(message, inner) { }
    }

    public interface ITransport : IDisposable
    {
        void Send(PeerId peer, byte[] data, SendMode mode);
        bool TryReceive(out PeerId peer, out byte[] data);
        void Tick(double nowSeconds);
        void Disconnect(PeerId peer);
    }
}
