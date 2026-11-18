using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace SaltCoop.Core.Transport
{
    /// <summary>
    /// Development transport: TCP frames carry reliable messages and UDP carries unreliable ones. Everything is polled on
    /// the caller's thread. A client first sends its UDP port over TCP so the host can attribute datagrams to a peer.
    /// </summary>
    public sealed class LoopbackTransport : ITransport
    {
        private const int MaxDatagram = 1200;
        private const int MaxFrame = 4 * 1024 * 1024;
        private const int ConnectTimeoutMs = 3000;

        private sealed class Link
        {
            public PeerId Peer;
            public Socket Tcp;
            public IPEndPoint Udp;
            public readonly MemoryStream Buffer = new MemoryStream();
            public bool Registered;
        }

        private readonly Queue<KeyValuePair<PeerId, byte[]>> _inbox = new Queue<KeyValuePair<PeerId, byte[]>>();
        private readonly Dictionary<PeerId, Link> _links = new Dictionary<PeerId, Link>();
        private readonly List<Link> _pending = new List<Link>();
        private readonly Dictionary<IPEndPoint, PeerId> _byEndpoint = new Dictionary<IPEndPoint, PeerId>();
        private readonly byte[] _readBuffer = new byte[65536];
        private readonly bool _isHost;
        private Socket _listener;
        private Socket _udp;
        private ulong _nextPeer = 1;

        private LoopbackTransport(bool isHost) { _isHost = isHost; }

        public static LoopbackTransport Listen(int port)
        {
            var t = new LoopbackTransport(true);
            try
            {
                t._listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                t._listener.Bind(new IPEndPoint(IPAddress.Loopback, port));
                t._listener.Listen(16);
                t._udp = NewUdp(new IPEndPoint(IPAddress.Loopback, port));
            }
            catch (SocketException e)
            {
                t.Dispose();
                throw new TransportException("无法监听端口 " + port + "：" + e.Message, e);
            }
            return t;
        }

        public static LoopbackTransport Connect(string host, int port)
        {
            var t = new LoopbackTransport(false);
            try
            {
                var address = IPAddress.Parse(host);
                t._udp = NewUdp(new IPEndPoint(address, 0));
                var tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                var result = tcp.BeginConnect(new IPEndPoint(address, port), null, null);
                if (!result.AsyncWaitHandle.WaitOne(ConnectTimeoutMs))
                {
                    tcp.Close();
                    throw new TransportException("连接超时：" + host + ":" + port);
                }
                tcp.EndConnect(result);

                var link = new Link { Peer = PeerId.Host, Tcp = tcp, Udp = new IPEndPoint(address, port), Registered = true };
                t._links[PeerId.Host] = link;
                t._byEndpoint[link.Udp] = PeerId.Host;
                tcp.Send(BitConverter.GetBytes(((IPEndPoint)t._udp.LocalEndPoint).Port));
            }
            catch (Exception e) when (e is SocketException || e is FormatException)
            {
                t.Dispose();
                throw new TransportException("无法连接 " + host + ":" + port + "：" + e.Message, e);
            }
            return t;
        }

        public void Send(PeerId peer, byte[] data, SendMode mode)
        {
            if (mode == SendMode.Unreliable && data.Length > MaxDatagram)
                throw new ArgumentException("Datagram too large: " + data.Length);
            if (!_links.TryGetValue(peer, out var link)) return;

            try
            {
                if (mode == SendMode.Unreliable)
                {
                    _udp.SendTo(data, link.Udp);
                }
                else
                {
                    link.Tcp.Send(BitConverter.GetBytes(data.Length));
                    link.Tcp.Send(data);
                }
            }
            catch (SocketException)
            {
                if (mode == SendMode.Reliable) Drop(link);
            }
            catch (ObjectDisposedException)
            {
                Drop(link);
            }
        }

        public bool TryReceive(out PeerId peer, out byte[] data)
        {
            Poll();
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

        public void Tick(double nowSeconds) => Poll();

        public void Disconnect(PeerId peer)
        {
            if (_links.TryGetValue(peer, out var link)) Drop(link);
        }

        public void Dispose()
        {
            foreach (var link in new List<Link>(_links.Values)) Drop(link);
            foreach (var link in _pending) link.Tcp.Close();
            _pending.Clear();
            _listener?.Close();
            _udp?.Close();
        }

        private static Socket NewUdp(IPEndPoint bind)
        {
            var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            // Stop Windows reporting ICMP "port unreachable" as WSAECONNRESET on later receives (SIO_UDP_CONNRESET).
            udp.IOControl(unchecked((int)0x9800000C), new byte[] { 0, 0, 0, 0 }, null);
            udp.Bind(bind);
            return udp;
        }

        private void Poll()
        {
            AcceptNew();
            foreach (var link in new List<Link>(_pending)) ReadTcp(link);
            foreach (var link in new List<Link>(_links.Values)) ReadTcp(link);
            ReadUdp();
        }

        private void AcceptNew()
        {
            if (!_isHost || _listener == null) return;
            while (_listener.Poll(0, SelectMode.SelectRead))
            {
                var tcp = _listener.Accept();
                tcp.NoDelay = true;
                _pending.Add(new Link { Tcp = tcp });
            }
        }

        private void ReadTcp(Link link)
        {
            try
            {
                while (link.Tcp.Poll(0, SelectMode.SelectRead))
                {
                    var n = link.Tcp.Receive(_readBuffer);
                    if (n == 0)
                    {
                        Drop(link);
                        return;
                    }
                    link.Buffer.Write(_readBuffer, 0, n);
                    if (!ParseFrames(link))
                    {
                        Drop(link);
                        return;
                    }
                }
            }
            catch (SocketException) { Drop(link); }
            catch (ObjectDisposedException) { Drop(link); }
        }

        /// <summary>Returns false if the stream is corrupt.</summary>
        private bool ParseFrames(Link link)
        {
            var bytes = link.Buffer.GetBuffer();
            var length = (int)link.Buffer.Length;
            var offset = 0;

            if (!link.Registered)
            {
                if (length < 4) return true;
                var udpPort = BitConverter.ToInt32(bytes, 0);
                offset = 4;
                link.Peer = new PeerId(_nextPeer++);
                link.Udp = new IPEndPoint(((IPEndPoint)link.Tcp.RemoteEndPoint).Address, udpPort);
                link.Registered = true;
                _pending.Remove(link);
                _links[link.Peer] = link;
                _byEndpoint[link.Udp] = link.Peer;
            }

            while (length - offset >= 4)
            {
                var size = BitConverter.ToInt32(bytes, offset);
                if (size < 0 || size > MaxFrame) return false;
                if (length - offset - 4 < size) break;
                var frame = new byte[size];
                Buffer.BlockCopy(bytes, offset + 4, frame, 0, size);
                _inbox.Enqueue(new KeyValuePair<PeerId, byte[]>(link.Peer, frame));
                offset += 4 + size;
            }

            var remaining = length - offset;
            if (offset > 0)
            {
                Buffer.BlockCopy(bytes, offset, bytes, 0, remaining);
                link.Buffer.SetLength(remaining);
                link.Buffer.Position = remaining;
            }
            return true;
        }

        private void ReadUdp()
        {
            if (_udp == null) return;
            try
            {
                while (_udp.Poll(0, SelectMode.SelectRead))
                {
                    EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                    var n = _udp.ReceiveFrom(_readBuffer, ref from);
                    if (!_byEndpoint.TryGetValue((IPEndPoint)from, out var peer)) continue;
                    var data = new byte[n];
                    Buffer.BlockCopy(_readBuffer, 0, data, 0, n);
                    _inbox.Enqueue(new KeyValuePair<PeerId, byte[]>(peer, data));
                }
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        private void Drop(Link link)
        {
            _pending.Remove(link);
            if (link.Registered)
            {
                _links.Remove(link.Peer);
                if (link.Udp != null) _byEndpoint.Remove(link.Udp);
            }
            link.Tcp.Close();
        }
    }
}
