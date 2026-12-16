using System;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.Session;
using SaltCoop.Core.Transport;
using Xunit;

namespace SaltCoop.Core.Tests
{
    /// <summary>
    /// A guest that was welcomed but never got the host's world stood at the title "connected" and could open no save,
    /// for ever (a player's report, 0.8.1: after a drop and a rejoin). It asks again until the world is there.
    /// </summary>
    public class WorldAskedAgainTests
    {
        private const byte WorldSnapshotType = 16;

        /// <summary>The host's side of the wire, losing the first world snapshots it is given to send.</summary>
        private sealed class Lossy : ITransport
        {
            private readonly ITransport _inner;
            public int WorldsToLose;
            public int WorldsSent;

            public Lossy(ITransport inner) { _inner = inner; }

            public void Send(PeerId peer, byte[] data, SendMode mode)
            {
                if (data.Length > 2 && data[2] == WorldSnapshotType)
                {
                    WorldsSent++;
                    if (WorldsToLose > 0) { WorldsToLose--; return; }
                }
                _inner.Send(peer, data, mode);
            }

            public bool TryReceive(out PeerId peer, out byte[] data) => _inner.TryReceive(out peer, out data);
            public void Tick(double nowSeconds) => _inner.Tick(nowSeconds);
            public void Disconnect(PeerId peer) => _inner.Disconnect(peer);
            public void Dispose() => (_inner as IDisposable)?.Dispose();
        }

        private static SessionConfig Config(string name) =>
            new SessionConfig { Name = name, ModVersion = "0.1.0", GameFingerprint = "game", Password = "pw" };

        private readonly Lossy _wire;
        private readonly HostSession _host;
        private readonly ClientSession _guest;
        private int _worlds, _joined;
        private double _now;

        public WorldAskedAgainTests()
        {
            var hub = new MemoryHub();
            _wire = new Lossy(hub.CreateEndpoint());
            _host = new HostSession(_wire, Config("host"), () => true, () => PacketCodecTests.Snapshot("door_1"));
            _host.PlayerJoined += (id, name) => _joined++;
            _guest = new ClientSession(hub.CreateEndpoint(), Config("guest")) { AsksForWorld = true };
            _guest.WorldReceived += w => _worlds++;
        }

        private void Run(double seconds)
        {
            for (var end = _now + seconds; _now < end; _now += 0.1)
            {
                _host.Tick(_now);
                _guest.Tick(_now);
            }
        }

        [Fact]
        public void WelcomedWithoutTheWorld_TheGuestAsksAgainAndGetsIt()
        {
            _wire.WorldsToLose = 1;
            _guest.Start();
            Run(1);
            Assert.NotNull(_guest.LocalPlayerId);
            Assert.Null(_guest.World.Current);

            Run(5);
            Assert.NotNull(_guest.World.Current);
            Assert.Equal(1, _worlds);
        }

        [Fact]
        public void AskingAgain_TheGuestIsStillTheSamePlayer()
        {
            _wire.WorldsToLose = 2;
            _guest.Start();
            Run(1);
            var id = _guest.LocalPlayerId;
            Run(10);
            Assert.NotNull(_guest.World.Current);
            Assert.Equal(id, _guest.LocalPlayerId);
            Assert.Equal(1, _joined);
            Assert.Equal(2, _host.PlayerCount);
        }

        [Fact]
        public void HeartbeatsWithoutAnyWorld_ReleaseTheSlotAndRequestFreshConnectionOnce()
        {
            _wire.WorldsToLose = 100;
            var failed = 0;
            _guest.ConnectFailed += () => failed++;
            _guest.Start();
            Run(29);
            Assert.Equal(0, failed);
            Run(5);
            Assert.Equal(1, failed);
            Assert.Equal(1, _host.PlayerCount);
        }

        [Fact]
        public void WithTheWorldThere_NothingIsAskedAgain()
        {
            _guest.Start();
            Run(20);
            Assert.Equal(1, _wire.WorldsSent);
            Assert.Equal(1, _worlds);
        }

        [Fact]
        public void AGuestThatDoesNotAsk_WaitsAsBefore()
        {
            var hub = new MemoryHub();
            var wire = new Lossy(hub.CreateEndpoint()) { WorldsToLose = 1 };
            var host = new HostSession(wire, Config("host"), () => true, () => PacketCodecTests.Snapshot());
            var guest = new ClientSession(hub.CreateEndpoint(), Config("guest"));
            guest.Start();
            for (var now = 0.0; now < 10; now += 0.1) { host.Tick(now); guest.Tick(now); }
            Assert.Equal(1, wire.WorldsSent);
        }
    }
}
