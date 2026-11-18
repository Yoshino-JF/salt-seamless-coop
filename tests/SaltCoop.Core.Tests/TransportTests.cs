using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using SaltCoop.Core.Transport;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class TransportTests
    {
        private static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            var port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        private static bool Wait(ITransport t, out PeerId peer, out byte[] data, int timeoutMs = 2000)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                t.Tick(sw.Elapsed.TotalSeconds);
                if (t.TryReceive(out peer, out data)) return true;
                System.Threading.Thread.Sleep(1);
            }
            peer = default(PeerId);
            data = null;
            return false;
        }

        private static List<byte[]> Drain(ITransport t)
        {
            var got = new List<byte[]>();
            while (t.TryReceive(out _, out var d)) got.Add(d);
            return got;
        }

        [Fact]
        public void Memory_DeliversAndCopiesBytes()
        {
            var (a, b) = MemoryTransport.CreatePair();
            var payload = new byte[] { 1, 2, 3 };
            a.Send(new PeerId(1), payload, SendMode.Reliable);
            payload[0] = 9;
            Assert.True(b.TryReceive(out var from, out var data));
            Assert.Equal(PeerId.Host, from);
            Assert.Equal(new byte[] { 1, 2, 3 }, data);
        }

        [Fact]
        public void Memory_Hub_RoutesBetweenEndpoints()
        {
            var hub = new MemoryHub();
            var host = hub.CreateEndpoint();
            var c1 = hub.CreateEndpoint();
            var c2 = hub.CreateEndpoint();
            c1.Send(PeerId.Host, new byte[] { 1 }, SendMode.Unreliable);
            c2.Send(PeerId.Host, new byte[] { 2 }, SendMode.Unreliable);
            Assert.True(host.TryReceive(out var p1, out _));
            Assert.Equal(new PeerId(1), p1);
            Assert.True(host.TryReceive(out var p2, out _));
            Assert.Equal(new PeerId(2), p2);
        }

        [Fact]
        public void Impaired_DelaysDelivery()
        {
            var (a, b) = MemoryTransport.CreatePair();
            var t = new ImpairedTransport(a, 100, 0, 0, 1);
            t.Tick(0);
            t.Send(new PeerId(1), new byte[] { 1 }, SendMode.Unreliable);
            t.Tick(0.05);
            Assert.Empty(Drain(b));
            t.Tick(0.11);
            Assert.Single(Drain(b));
        }

        [Fact]
        public void Impaired_DropsUnreliableAtConfiguredRate()
        {
            var (a, b) = MemoryTransport.CreatePair();
            var t = new ImpairedTransport(a, 0, 0, 0.5, 1);
            t.Tick(0);
            for (var i = 0; i < 10000; i++) t.Send(new PeerId(1), new byte[] { 1 }, SendMode.Unreliable);
            t.Tick(1);
            Assert.InRange(Drain(b).Count, 4800, 5200);
        }

        [Fact]
        public void Impaired_NeverDropsReliable_AndKeepsOrderUnderJitter()
        {
            var (a, b) = MemoryTransport.CreatePair();
            var t = new ImpairedTransport(a, 20, 50, 1.0, 1);
            t.Tick(0);
            for (byte i = 0; i < 100; i++) t.Send(new PeerId(1), new[] { i }, SendMode.Reliable);
            t.Tick(10);
            var got = Drain(b);
            Assert.Equal(100, got.Count);
            for (var i = 0; i < 100; i++) Assert.Equal(i, got[i][0]);
        }

        [Fact]
        public void Impaired_PassesInboundThrough()
        {
            var (a, b) = MemoryTransport.CreatePair();
            var t = new ImpairedTransport(a, 100, 0, 0, 1);
            b.Send(PeerId.Host, new byte[] { 5 }, SendMode.Reliable);
            Assert.True(t.TryReceive(out _, out var d));
            Assert.Equal(5, d[0]);
        }

        [Fact]
        public void Loopback_BothModes_RoundTrip()
        {
            var port = FreePort();
            using (var host = LoopbackTransport.Listen(port))
            using (var client = LoopbackTransport.Connect("127.0.0.1", port))
            {
                client.Send(PeerId.Host, new byte[] { 1 }, SendMode.Reliable);
                Assert.True(Wait(host, out var peer, out var d1));
                Assert.Equal(1, d1[0]);
                Assert.NotEqual(PeerId.Host, peer);

                client.Send(PeerId.Host, new byte[] { 2 }, SendMode.Unreliable);
                Assert.True(Wait(host, out var peer2, out var d2));
                Assert.Equal(2, d2[0]);
                Assert.Equal(peer, peer2);

                host.Send(peer, new byte[] { 3 }, SendMode.Reliable);
                Assert.True(Wait(client, out var from3, out var d3));
                Assert.Equal(PeerId.Host, from3);
                Assert.Equal(3, d3[0]);

                host.Send(peer, new byte[] { 4 }, SendMode.Unreliable);
                Assert.True(Wait(client, out _, out var d4));
                Assert.Equal(4, d4[0]);
            }
        }

        [Fact]
        public void Loopback_TwoClients_HaveDistinctPeerIds()
        {
            var port = FreePort();
            using (var host = LoopbackTransport.Listen(port))
            using (var c1 = LoopbackTransport.Connect("127.0.0.1", port))
            using (var c2 = LoopbackTransport.Connect("127.0.0.1", port))
            {
                c1.Send(PeerId.Host, new byte[] { 1 }, SendMode.Reliable);
                c2.Send(PeerId.Host, new byte[] { 2 }, SendMode.Reliable);
                Assert.True(Wait(host, out var p1, out _));
                Assert.True(Wait(host, out var p2, out _));
                Assert.NotEqual(p1, p2);
            }
        }

        [Fact]
        public void Loopback_ReliableLargeMessage_SurvivesFraming()
        {
            var port = FreePort();
            using (var host = LoopbackTransport.Listen(port))
            using (var client = LoopbackTransport.Connect("127.0.0.1", port))
            {
                var big = new byte[100000];
                big[99999] = 7;
                client.Send(PeerId.Host, big, SendMode.Reliable);
                Assert.True(Wait(host, out _, out var got));
                Assert.Equal(100000, got.Length);
                Assert.Equal(7, got[99999]);
            }
        }

        [Fact]
        public void Loopback_OversizedDatagram_Throws()
        {
            var port = FreePort();
            using (var host = LoopbackTransport.Listen(port))
            using (var client = LoopbackTransport.Connect("127.0.0.1", port))
            {
                Assert.Throws<ArgumentException>(() => client.Send(PeerId.Host, new byte[1201], SendMode.Unreliable));
            }
        }

        [Fact]
        public void Loopback_SendAfterHostClosed_DoesNotThrow()
        {
            var port = FreePort();
            var host = LoopbackTransport.Listen(port);
            using (var client = LoopbackTransport.Connect("127.0.0.1", port))
            {
                host.Dispose();
                client.Send(PeerId.Host, new byte[] { 1 }, SendMode.Unreliable);
                System.Threading.Thread.Sleep(20);
                client.Send(PeerId.Host, new byte[] { 1 }, SendMode.Reliable);
                Assert.False(client.TryReceive(out _, out _));
            }
        }

        [Fact]
        public void Loopback_ConnectToClosedPort_ThrowsTransportException()
        {
            // Keep the port bound but not listening, so the connection is refused and no parallel test can take the port.
            using (var reserved = new System.Net.Sockets.Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                reserved.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                var port = ((IPEndPoint)reserved.LocalEndPoint).Port;
                Assert.Throws<TransportException>(() => LoopbackTransport.Connect("127.0.0.1", port));
            }
        }
    }
}
