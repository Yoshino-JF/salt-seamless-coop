using System;
using System.Collections.Generic;
using System.Linq;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.Session;
using SaltCoop.Core.Transport;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class SessionTests
    {
        private sealed class Client
        {
            public MemoryTransport Transport;
            public ClientSession Session;
            public readonly List<RejectReason> Rejects = new List<RejectReason>();
            public readonly List<PlayerState> States = new List<PlayerState>();
            public readonly List<byte> Joined = new List<byte>();
            public readonly List<byte> Left = new List<byte>();
            public readonly List<PlayerLook> Looks = new List<PlayerLook>();
            public readonly List<MonsterStates> Monsters = new List<MonsterStates>();
            public readonly List<GuardStates> Guards = new List<GuardStates>();
            public readonly List<MonsterGone> Gone = new List<MonsterGone>();
            public readonly List<WorldFlags> Flags = new List<WorldFlags>();
            public readonly List<WorldFlagsReset> Resets = new List<WorldFlagsReset>();
            public readonly List<SequenceFired> Sequences = new List<SequenceFired>();
            public readonly List<SanctuaryState> Sanctuaries = new List<SanctuaryState>();
            public readonly List<HostAbilities> Abilities = new List<HostAbilities>();
            public readonly List<ItemsTaken> Taken = new List<ItemsTaken>();
            public readonly List<FixedDrop> Drops = new List<FixedDrop>();
            public readonly List<KillShare> Kills = new List<KillShare>();
            public readonly List<NpcTalk> Talks = new List<NpcTalk>();
            public int WorldsReceived;
            public int HostLost;
            public int ConnectFailed;
        }

        private readonly MemoryHub _hub = new MemoryHub();
        private readonly MemoryTransport _hostTransport;
        private HostSession _host;
        private readonly List<Client> _clients = new List<Client>();
        private readonly List<PlayerState> _hostStates = new List<PlayerState>();
        private readonly List<byte> _hostJoined = new List<byte>();
        private readonly List<byte> _hostLeft = new List<byte>();
        private readonly List<PlayerLook> _hostLooks = new List<PlayerLook>();
        private readonly List<HitReport> _hostHits = new List<HitReport>();
        private readonly List<ParryReport> _hostParries = new List<ParryReport>();
        private bool _worldReady = true;
        private WorldSnapshot _snapshot;
        private double _now;

        public SessionTests()
        {
            _hostTransport = _hub.CreateEndpoint();
            _host = new HostSession(_hostTransport, Config("host"), () => _worldReady, () => _snapshot);
            _host.PlayerJoined += (id, n) => _hostJoined.Add(id);
            _host.PlayerLeft += id => _hostLeft.Add(id);
            _host.StateReceived += s => _hostStates.Add(s);
            _host.LookReceived += l => _hostLooks.Add(l);
            _host.HitReceived += h => _hostHits.Add(h);
            _host.ParryReceived += p => _hostParries.Add(p);
        }

        private static SessionConfig Config(string name, string mod = "0.1.0", string game = "game", string password = "pw") =>
            new SessionConfig { Name = name, ModVersion = mod, GameFingerprint = game, Password = password };

        private Client AddClient(SessionConfig config = null)
        {
            var c = new Client { Transport = _hub.CreateEndpoint() };
            c.Session = new ClientSession(c.Transport, config ?? Config("guest"));
            c.Session.Rejected += r => c.Rejects.Add(r);
            c.Session.StateReceived += s => c.States.Add(s);
            c.Session.PlayerJoined += (id, n) => c.Joined.Add(id);
            c.Session.PlayerLeft += id => c.Left.Add(id);
            c.Session.HostLost += () => c.HostLost++;
            c.Session.ConnectFailed += () => c.ConnectFailed++;
            c.Session.LookReceived += l => c.Looks.Add(l);
            c.Session.MonstersReceived += m => c.Monsters.Add(m);
            c.Session.GuardsReceived += g => c.Guards.Add(g);
            c.Session.MonsterGoneReceived += g => c.Gone.Add(g);
            c.Session.FlagsReceived += f => c.Flags.Add(f);
            c.Session.FlagsResetReceived += f => c.Resets.Add(f);
            c.Session.SequenceReceived += s => c.Sequences.Add(s);
            c.Session.SanctuaryReceived += s => c.Sanctuaries.Add(s);
            c.Session.AbilitiesReceived += a => c.Abilities.Add(a);
            c.Session.ItemsTakenReceived += t => c.Taken.Add(t);
            c.Session.FixedDropReceived += d => c.Drops.Add(d);
            c.Session.KillShareReceived += k => c.Kills.Add(k);
            c.Session.NpcTalkReceived += t => c.Talks.Add(t);
            c.Session.WorldReceived += w => c.WorldsReceived++;
            _clients.Add(c);
            c.Session.Start();
            Pump();
            return c;
        }

        private void Pump(int rounds = 3, double step = 0.01)
        {
            for (var i = 0; i < rounds; i++)
            {
                _now += step;
                _host.Tick(_now);
                foreach (var c in _clients) c.Session.Tick(_now);
            }
        }

        private static PlayerState State(byte id, uint seq, float x = 0) =>
            new PlayerState(id, seq, x, 0, 0, 0, 1, 0, "idle", 0, 0, 100);

        [Fact]
        public void Join_AssignsIds_1_2_3_AndFifthPlayerGetsRoomFull()
        {
            var ids = new[] { AddClient(), AddClient(), AddClient() }.Select(c => c.Session.LocalPlayerId).ToArray();
            Assert.Equal(new byte?[] { 1, 2, 3 }, ids);
            var fifth = AddClient();
            Assert.Equal(new[] { RejectReason.RoomFull }, fifth.Rejects);
            Assert.Null(fifth.Session.LocalPlayerId);
            Assert.Equal(new byte[] { 1, 2, 3 }, _hostJoined);
        }

        [Fact]
        public void Join_TellsNewcomerAboutHostAndExistingPlayers()
        {
            var first = AddClient();
            var second = AddClient();
            Assert.Contains((byte)0, second.Joined);
            Assert.Contains((byte)1, second.Joined);
            Assert.Contains((byte)2, first.Joined);
            Assert.DoesNotContain((byte)2, second.Joined);
        }

        [Fact]
        public void DuelNeedsApprovalAndTargetsOnlyTheVictimUntilSomeoneLeaves()
        {
            var b = AddClient();
            var c = AddClient();
            var d = AddClient();
            var sent = new List<Duel>();
            var victim = new List<Duel>();
            var host = new List<Duel>();
            _host.DuelReceived += host.Add;
            b.Session.DuelReceived += victim.Add;
            c.Session.DuelReceived += sent.Add;
            var start = new Duel(2, true);
            var hit = new Duel(2, true, new HitReport(2, 1, new float[10], 10, 1, 0, 0, 5, 0, 10, 12), 12345, 96);
            c.Session.SendDuel(hit);
            c.Session.SendDuel(start);
            Pump();
            Assert.Empty(victim);
            _host.CanDuel = id => id == 2;
            d.Transport.Send(PeerId.Host, PacketCodec.Encode(start), SendMode.Reliable);
            Pump();
            Assert.False(_host.Dueling);
            c.Session.SendDuel(start);
            Pump();
            Assert.True(_host.Dueling);
            c.Session.SendDuel(hit);
            Pump();
            Assert.Equal(new[] { start, hit }, victim);
            Assert.Equal(new[] { start }, host);
            Assert.Equal(new[] { start }, sent);
            d.Session.Leave();
            Pump();
            Assert.False(_host.Dueling);
            c.Session.SendDuel(hit);
            Pump();
            Assert.Equal(new[] { start, hit, new Duel(0, false) }, victim);
        }

        [Fact]
        public void ThirdPlayerShotsRelayWithoutEchoAndSaltOnlyReturnsToOwner()
        {
            var two = AddClient();
            var three = AddClient();
            var shots = new List<ShotVisual>();
            var bats = new List<SaltBat>();
            _host.ShotReceived += shots.Add;
            two.Session.ShotReceived += shots.Add;
            three.Session.ShotReceived += _ => Assert.Fail("echo");
            _host.BatReceived += bats.Add;
            three.Session.BatReceived += bats.Add;
            two.Session.BatReceived += _ => Assert.Fail("wrong owner");
            var shot = new ShotVisual(2, 24, 100, 200, -300, 500);
            three.Session.SendVisual(shot);
            var request = new SaltBat(2, 350, 460, false);
            three.Session.SendBat(request);
            Pump();
            Assert.Equal(new[] { shot, shot }, shots);
            Assert.Equal(new[] { request }, bats);
            var result = new SaltBat(2, 350, 460, true);
            _host.Broadcast(result);
            Pump();
            Assert.Equal(new[] { request, result }, bats);
        }

        [Fact]
        public void NormalRoomsIgnoreSpawnRequests()
        {
            var a = AddClient();
            _host.SpawnRequested += _ => Assert.Fail("Production spawn");
            a.Session.SendSpawnRequest(new SpawnRequest(1, "dog"));
            Pump();
        }

        [Fact]
        public void FourthSlotSurvivesRosterLagThenReclaimsDepartedSilentMember()
        {
            var one = AddClient();
            AddClient();
            var fourth = AddClient();
            _host.InLobby = peer => peer.Value != 3;
            Assert.Contains(RejectReason.RoomFull, AddClient().Rejects);
            _clients.Remove(fourth);
            Pump(25, 0.1);
            Assert.Equal((byte?)3, AddClient().Session.LocalPlayerId);
            Assert.Contains((byte)3, one.Left);
            Assert.Equal(4, _host.PlayerCount);
        }

        [Fact]
        public void LateStateWhileFourthSeatIsVacantDoesNotBlockReplacement()
        {
            var watcher = AddClient();
            AddClient();
            var fourth = AddClient();
            fourth.Session.Leave();
            _clients.Remove(fourth);
            Pump();
            _host.SendTo(1, State(3, 9000), SendMode.Unreliable);
            Pump();
            var replacement = AddClient();
            replacement.Session.SendLocalState(State(3, 1));
            Pump();
            Assert.Equal(new uint[] { 1 }, watcher.States.Select(s => s.Sequence));
        }

        [Fact]
        public void FourthSlotCanBeReusedRepeatedly()
        {
            AddClient();
            AddClient();
            for (int i = 0; i < 4; i++)
            {
                var fourth = AddClient();
                Assert.Equal((byte?)3, fourth.Session.LocalPlayerId);
                fourth.Session.Leave();
                _clients.Remove(fourth);
                Pump();
            }
        }

        [Fact]
        public void LeavingFreesSlotForAnotherPlayer()
        {
            var a = AddClient();
            AddClient();
            AddClient();
            a.Session.Leave();
            _clients.Remove(a);
            Pump();
            var next = AddClient();
            Assert.Equal((byte?)1, next.Session.LocalPlayerId);
        }

        [Fact]
        public void Hello_DuringABossFight_IsRefused_AndTakenOnceItEnds()
        {
            // Design 5.1, 5.9: who joins (or comes back) while a boss fight goes on waits until it is over.
            var fighting = true;
            _host.BossFightGoingOn = () => fighting;
            var c = AddClient();
            Assert.Equal(new[] { RejectReason.BossFightInProgress }, c.Rejects);
            Assert.Null(c.Session.LocalPlayerId);
            Assert.Equal(0, c.HostLost);
            Assert.Empty(_hostJoined);

            fighting = false;
            var again = AddClient();
            Assert.Equal((byte?)1, again.Session.LocalPlayerId);
        }

        [Fact]
        public void TestProfileGuest_IsRefusedByANormalHost()
        {
            var config = Config("guest");
            config.TestMode = true;
            var c = AddClient(config);
            Assert.Equal(new[] { RejectReason.TestModeMismatch }, c.Rejects);
            Assert.Empty(_hostJoined);
        }

        [Fact]
        public void NormalGuest_IsRefusedByATestHost()
        {
            var hub = new MemoryHub();
            var hostConfig = Config("host");
            hostConfig.TestMode = true;
            var host = new HostSession(hub.CreateEndpoint(), hostConfig, () => true);
            var t = hub.CreateEndpoint();
            var guest = new ClientSession(t, Config("guest"));
            var rejects = new List<RejectReason>();
            guest.Rejected += r => rejects.Add(r);
            guest.Start();
            for (var i = 0; i < 20; i++)
            {
                host.Tick(i * 0.05);
                guest.Tick(i * 0.05);
            }
            Assert.Equal(new[] { RejectReason.TestModeMismatch }, rejects);
        }

        [Theory]
        [InlineData("mod", RejectReason.ModVersionMismatch)]
        [InlineData("game", RejectReason.GameVersionMismatch)]
        [InlineData("password", RejectReason.WrongPassword)]
        public void Join_Mismatch_Rejected(string field, RejectReason expected)
        {
            var config = Config("guest",
                field == "mod" ? "9.9.9" : "0.1.0",
                field == "game" ? "other" : "game",
                field == "password" ? "nope" : "pw");
            var c = AddClient(config);
            Assert.Equal(new[] { expected }, c.Rejects);
            Assert.Empty(_hostJoined);
        }

        [Theory]
        [InlineData(15)]
        [InlineData(16)]
        [InlineData(17)]
        [InlineData(18)]
        [InlineData(19)]
        [InlineData(20)]
        [InlineData(999)]
        public void Join_WrongProtocol_Rejected(int version)
        {
            var t = _hub.CreateEndpoint();
            t.Send(PeerId.Host, PacketCodec.Encode(new Hello((ushort)version, "0.1.0", "game", SessionConfig.HashPassword("pw"), "old", 1u)), SendMode.Reliable);
            Pump();
            Assert.True(t.TryReceive(out _, out var d));
            Assert.True(PacketCodec.TryDecode(d, out var m));
            Assert.Equal(new Reject(RejectReason.ProtocolMismatch), m);
        }

        [Fact]
        public void Join_BeforeWorldReady_Rejected_ThenRetrySucceeds()
        {
            _worldReady = false;
            var early = AddClient();
            Assert.Equal(new[] { RejectReason.WorldNotReady }, early.Rejects);
            _worldReady = true;
            Assert.NotNull(AddClient().Session.LocalPlayerId);
        }

        [Fact]
        public void State_RelayedToOthers_NotEchoedToSender()
        {
            var a = AddClient();
            var b = AddClient();
            a.Session.SendLocalState(State(1, 1, 5));
            Pump();
            Assert.Single(_hostStates);
            Assert.Single(b.States);
            Assert.Equal(5f, b.States[0].X);
            Assert.Empty(a.States);
        }

        [Fact]
        public void HostState_ReachesAllClients()
        {
            var a = AddClient();
            var b = AddClient();
            _host.SendLocalState(State(0, 1, 9));
            Pump();
            Assert.Equal(9f, a.States.Single().X);
            Assert.Equal(9f, b.States.Single().X);
        }

        [Fact]
        public void State_WithForgedPlayerId_IsDropped()
        {
            var a = AddClient();
            var b = AddClient();
            a.Transport.Send(PeerId.Host, PacketCodec.Encode(State(2, 1)), SendMode.Unreliable);
            Pump();
            Assert.Empty(_hostStates);
            Assert.Empty(b.States);
        }

        [Fact]
        public void State_OlderSequence_IsDropped()
        {
            var a = AddClient();
            a.Session.SendLocalState(State(1, 10));
            a.Session.SendLocalState(State(1, 9));
            a.Session.SendLocalState(State(1, 11));
            Pump();
            Assert.Equal(new uint[] { 10, 11 }, _hostStates.Select(s => s.Sequence).ToArray());
        }

        [Fact]
        public void State_FromUnknownPeer_IsDropped()
        {
            var stranger = _hub.CreateEndpoint();
            stranger.Send(PeerId.Host, PacketCodec.Encode(State(1, 1)), SendMode.Unreliable);
            Pump();
            Assert.Empty(_hostStates);
        }

        [Fact]
        public void SilentClient_RemovedAfter10s_AndOthersToldPlayerLeft()
        {
            var a = AddClient();
            var b = AddClient();
            _clients.Remove(a);
            for (var i = 0; i < 90; i++) Pump(1, 0.1);
            Assert.Empty(_hostLeft);
            for (var i = 0; i < 20; i++) Pump(1, 0.1);
            Assert.Equal(new byte[] { 1 }, _hostLeft);
            Assert.Equal(new byte[] { 1 }, b.Left);
        }

        [Fact]
        public void TickingClient_IsNotTimedOut_Over60s()
        {
            AddClient();
            for (var i = 0; i < 600; i++) Pump(1, 0.1);
            Assert.Empty(_hostLeft);
        }

        [Fact]
        public void SilentHost_HostLostFiresAt30s_NotBefore()
        {
            var c = AddClient();
            for (var i = 0; i < 290; i++) { _now += 0.1; c.Session.Tick(_now); }
            Assert.Equal(0, c.HostLost);
            for (var i = 0; i < 20; i++) { _now += 0.1; c.Session.Tick(_now); }
            Assert.Equal(1, c.HostLost);
        }

        [Fact]
        public void HostSilentFiveSeconds_ThenBack_IsAWaitAndAResume_NotHostLost()
        {
            // Design 5.9: a short loss of the host holds the guest's game and goes on when the host is back.
            var c = AddClient();
            var silent = new List<double>();
            var resumed = 0;
            c.Session.HostSilent += s => silent.Add(s);
            c.Session.HostResumed += () => resumed++;
            for (var i = 0; i < 50; i++) { _now += 0.1; c.Session.Tick(_now); }
            Assert.Single(silent);
            Assert.InRange(silent[0], 3, 3.3);
            Assert.Equal(0, resumed);
            Pump();
            Assert.Equal(1, resumed);
            Assert.Equal(0, c.HostLost);
            // And again, the next time.
            for (var i = 0; i < 50; i++) { _now += 0.1; c.Session.Tick(_now); }
            Assert.Equal(2, silent.Count);
        }

        [Fact]
        public void Welcome_CarriesTheHostsWait_WhichTheGuestUses()
        {
            // Design 5.10: the host's setting decides. A host that waits 12 s: the guest gives up at 12, not at its own 30.
            _host = new HostSession(_hostTransport, WithWait(Config("host"), 12), () => _worldReady, () => _snapshot);
            var c = AddClient();
            for (var i = 0; i < 110; i++) { _now += 0.1; c.Session.Tick(_now); }
            Assert.Equal(0, c.HostLost);
            for (var i = 0; i < 20; i++) { _now += 0.1; c.Session.Tick(_now); }
            Assert.Equal(1, c.HostLost);
        }

        private static SessionConfig WithWait(SessionConfig config, double seconds)
        {
            config.HostTimeoutSeconds = seconds;
            return config;
        }

        [Fact]
        public void Host_RelaysAGuestsTalk_ToTheOthers()
        {
            var a = AddClient();
            var b = AddClient();
            a.Session.SendNpcTalk(17);
            Pump();
            Assert.Equal((byte?)1, _host.Talks.HolderOf(17));
            Assert.Equal(new[] { new NpcTalk(1, 17) }, b.Talks);
            Assert.Empty(a.Talks);
            a.Session.SendNpcTalk(-1);
            Pump();
            Assert.Null(_host.Talks.HolderOf(17));
            Assert.Equal(new[] { new NpcTalk(1, 17), new NpcTalk(1, -1) }, b.Talks);
        }

        [Fact]
        public void Host_RefusesATalkHeldByAnother_TellsOnlyTheAsker()
        {
            // Both opened their mouths within one round trip: the one the host heard second has its dialog closed.
            var a = AddClient();
            var b = AddClient();
            a.Session.SendNpcTalk(17);
            Pump();
            b.Talks.Clear();
            b.Session.SendNpcTalk(17);
            Pump();
            Assert.Equal((byte?)1, _host.Talks.HolderOf(17));
            Assert.Equal(new[] { new NpcTalk(2, -1) }, b.Talks);
            Assert.Empty(a.Talks);
        }

        [Fact]
        public void Host_FreesTheTalkOfAGuestThatLeft()
        {
            var a = AddClient();
            var b = AddClient();
            a.Session.SendNpcTalk(17);
            Pump();
            b.Talks.Clear();
            a.Session.Leave();
            Pump();
            Assert.Null(_host.Talks.HolderOf(17));
            Assert.Equal(new[] { new NpcTalk(1, -1) }, b.Talks);
        }

        [Fact]
        public void Host_TellsANewcomerOfTalksGoingOn()
        {
            var a = AddClient();
            a.Session.SendNpcTalk(17);
            _host.SetHostTalk(5);
            Pump();
            var b = AddClient();
            Pump();
            Assert.Contains(new NpcTalk(1, 17), b.Talks);
            Assert.Contains(new NpcTalk(0, 5), b.Talks);
        }

        [Fact]
        public void Host_OwnTalk_IsBroadcast_AndRefusesGuests()
        {
            var a = AddClient();
            var changed = new List<NpcTalk>();
            _host.NpcTalkChanged += changed.Add;
            _host.SetHostTalk(5);
            Pump();
            Assert.Equal(new[] { new NpcTalk(0, 5) }, a.Talks);
            a.Session.SendNpcTalk(5);
            Pump();
            Assert.Equal(new[] { new NpcTalk(0, 5), new NpcTalk(1, -1) }, a.Talks);
            a.Session.SendNpcTalk(6);
            Pump();
            Assert.Equal(new[] { new NpcTalk(1, 6) }, changed);
            _host.SetHostTalk(-1);
            Pump();
            Assert.Null(_host.Talks.HolderOf(5));
        }

        [Fact]
        public void LateDropFromOldLink_DoesNotEndNewHandshake()
        {
            _hostTransport.Send(new PeerId(1), PacketCodec.Encode(new Dropped()), SendMode.Reliable);
            var a = AddClient();
            Assert.Equal((byte)1, a.Session.LocalPlayerId);
        }

        [Fact]
        public void Rescue_RequiresCorrectSenderAndHostApproval()
        {
            var a = AddClient();
            var b = AddClient();
            var requests = new List<BossRescue>();
            var notices = new List<BossRescue>();
            _host.RescueRequested += m => requests.Add(m);
            b.Session.RescueReceived += m => notices.Add(m);
            var cast = new BossRescue(2, 1, 9);
            a.Session.SendRescue(cast);
            b.Transport.Send(PeerId.Host, PacketCodec.Encode(cast), SendMode.Reliable);
            a.Transport.Send(PeerId.Host, PacketCodec.Encode(new BossRescue(2, MonsterState.NoPlayer, 0)), SendMode.Reliable);
            b.Transport.Send(PeerId.Host, PacketCodec.Encode(new BossRescue(2, MonsterState.NoPlayer, 9)), SendMode.Reliable);
            Pump();
            Assert.Equal(new[] { cast }, requests);
            Assert.Empty(notices);
            _host.Broadcast(cast);
            Pump();
            Assert.Equal(new[] { cast }, notices);
        }

        [Fact]
        public void AGuestDroppedForSilence_IsToldSo_AndCanJoinAgain()
        {
            // The guest froze past the host's 10 s: the host has let it go (its character is gone for the others). Back
            // again, it still thinks it is in; the host tells it, once a second at most, and takes a new Hello.
            var t = _hub.CreateEndpoint();
            t.Send(PeerId.Host, PacketCodec.Encode(HelloFrom(7)), SendMode.Reliable);
            Pump();
            DrainMessages(t);
            for (var i = 0; i < 110; i++) { _now += 0.1; _host.Tick(_now); }
            Assert.Equal(new byte[] { 1 }, _hostLeft);

            for (var i = 0; i < 3; i++) t.Send(PeerId.Host, PacketCodec.Encode(new Heartbeat(1)), SendMode.Unreliable);
            Pump();
            Assert.Single(DrainMessages(t).OfType<Dropped>());

            t.Send(PeerId.Host, PacketCodec.Encode(HelloFrom(8)), SendMode.Reliable);
            Pump();
            Assert.Contains(new Welcome(1, 4, 30), DrainMessages(t));
            t.Send(PeerId.Host, PacketCodec.Encode(new Heartbeat(2)), SendMode.Unreliable);
            Pump();
            Assert.Empty(DrainMessages(t).OfType<Dropped>());
        }

        [Fact]
        public void ADroppedGuestsSession_FiresDropped_Once()
        {
            var c = AddClient();
            var dropped = 0;
            c.Session.Dropped += () => dropped++;
            for (var i = 0; i < 110; i++) { _now += 0.1; _host.Tick(_now); }
            Assert.Equal(new byte[] { 1 }, _hostLeft);
            Pump(30, 0.1);
            Assert.Equal(1, dropped);
            Assert.Equal(0, c.HostLost);
        }

        private static Hello HelloFrom(uint nonce) =>
            new Hello(PacketCodec.ProtocolVersion, "0.1.0", "game", SessionConfig.HashPassword("pw"), "again", nonce);

        private static List<IMessage> DrainMessages(MemoryTransport t)
        {
            var messages = new List<IMessage>();
            while (t.TryReceive(out _, out var d))
            {
                if (PacketCodec.TryDecode(d, out var m)) messages.Add(m);
            }
            return messages;
        }

        [Fact]
        public void RepeatedHello_SameNonce_KeepsThePlayer_AndResendsTheRoster()
        {
            var other = AddClient();
            var t = _hub.CreateEndpoint();
            t.Send(PeerId.Host, PacketCodec.Encode(HelloFrom(7)), SendMode.Reliable);
            Pump();
            DrainMessages(t);
            var joinsBefore = _hostJoined.Count;

            t.Send(PeerId.Host, PacketCodec.Encode(HelloFrom(7)), SendMode.Reliable);
            Pump();

            var replies = DrainMessages(t);
            Assert.Contains(new Welcome(2, 4, 30), replies);
            Assert.Contains(new PlayerJoined(0, "host"), replies);
            Assert.Equal(joinsBefore, _hostJoined.Count);
            Assert.Empty(_hostLeft);
            Assert.Empty(other.Left);
        }

        [Fact]
        public void RepeatedHello_NewNonce_IsAReconnect_AndAcceptsRestartedSequences()
        {
            var other = AddClient();
            var t = _hub.CreateEndpoint();
            t.Send(PeerId.Host, PacketCodec.Encode(HelloFrom(7)), SendMode.Reliable);
            Pump();
            t.Send(PeerId.Host, PacketCodec.Encode(State(2, 500)), SendMode.Unreliable);
            Pump();
            DrainMessages(t);
            other.States.Clear();

            t.Send(PeerId.Host, PacketCodec.Encode(HelloFrom(8)), SendMode.Reliable);
            Pump();

            var replies = DrainMessages(t);
            Assert.Contains(new PlayerJoined(0, "host"), replies);
            Assert.Contains(new PlayerJoined(1, "guest"), replies);
            Assert.Equal(new byte[] { 2 }, other.Left);
            Assert.Equal(2, other.Joined.Count(id => id == 2));

            t.Send(PeerId.Host, PacketCodec.Encode(State(2, 1, 42)), SendMode.Unreliable);
            Pump();
            Assert.Equal(42f, other.States.Single().X);
        }

        [Fact]
        public void Hello_IsResent_UntilTheHostAnswers()
        {
            var t = _hub.CreateEndpoint();
            var session = new ClientSession(t, Config("guest"));
            session.Start();
            session.Tick(0);
            // The host never ticked, so the first Hello is unanswered; a retry must follow without any new call to Start.
            _hostTransport.TryReceive(out _, out _);
            session.Tick(3.1);
            Assert.True(_hostTransport.TryReceive(out _, out var retry));
            Assert.True(PacketCodec.TryDecode(retry, out var m));
            Assert.IsType<Hello>(m);
        }

        [Fact]
        public void Hello_IsNotResent_AfterWelcome()
        {
            var c = AddClient();
            var before = _hostJoined.Count;
            for (var i = 0; i < 100; i++) Pump(1, 0.1);
            Assert.Equal(before, _hostJoined.Count);
            Assert.Equal((byte?)1, c.Session.LocalPlayerId);
        }

        [Fact]
        public void NeverAnswered_FiresConnectFailed_NotHostLost()
        {
            var t = _hub.CreateEndpoint();
            var session = new ClientSession(t, Config("guest"));
            var failed = 0;
            var lost = 0;
            session.ConnectFailed += () => failed++;
            session.HostLost += () => lost++;
            session.Start();
            for (var i = 0; i < 290; i++) session.Tick(i * 0.1);
            Assert.Equal(0, failed);
            for (var i = 290; i < 320; i++) session.Tick(i * 0.1);
            Assert.Equal(1, failed);
            Assert.Equal(0, lost);
        }

        [Fact]
        public void HostSilentAfterJoining_StillFiresHostLost_NotConnectFailed()
        {
            var c = AddClient();
            for (var i = 0; i < 320; i++) { _now += 0.1; c.Session.Tick(_now); }
            Assert.Equal(1, c.HostLost);
            Assert.Equal(0, c.ConnectFailed);
        }

        [Fact]
        public void HostLeave_NotifiesClientsImmediately()
        {
            var c = AddClient();
            _host.Leave();
            Pump();
            Assert.Equal(1, c.HostLost);
        }

        [Fact]
        public void RejectedClient_DoesNotFireHostLost()
        {
            _worldReady = false;
            var c = AddClient();
            for (var i = 0; i < 400; i++) { _now += 0.1; c.Session.Tick(_now); }
            Assert.Equal(0, c.HostLost);
        }

        [Fact]
        public void Reject_HasChineseText_ForEveryReason()
        {
            foreach (RejectReason r in Enum.GetValues(typeof(RejectReason)))
                Assert.Matches(@"\p{IsCJKUnifiedIdeographs}", RejectText.ToChinese(r));
        }

        [Fact]
        public void GarbagePackets_AreIgnored()
        {
            var a = AddClient();
            var random = new Random(1);
            var stranger = _hub.CreateEndpoint();
            for (var i = 0; i < 500; i++)
            {
                var junk = new byte[random.Next(0, 80)];
                random.NextBytes(junk);
                stranger.Send(PeerId.Host, junk, SendMode.Unreliable);
                _hostTransport.Send(new PeerId(1), junk, SendMode.Unreliable);
            }
            Pump();
            Assert.Empty(a.Rejects);
            Assert.Equal((byte?)1, a.Session.LocalPlayerId);
        }

        [Fact]
        public void HashPassword_IsStableAndHidesThePassword()
        {
            Assert.Equal(SessionConfig.HashPassword("pw"), SessionConfig.HashPassword("pw"));
            Assert.NotEqual("pw", SessionConfig.HashPassword("pw"));
            Assert.NotEqual(SessionConfig.HashPassword("pw"), SessionConfig.HashPassword("Pw"));
        }
        private static PlayerLook Look(byte id, uint version = 1) =>
            new PlayerLook(id, version, new short[7], new short[] { 1, 2, 3, 4 }, new short[6], new sbyte[6], 0, new bool[2], 0, -1);

        private static HitReport Hit(byte attacker, ushort netId = 5) =>
            new HitReport(attacker, netId, new float[10], 0, 1, 0, 0, 5, 0, 0, 0);

        private static MonsterStates Monsters(uint seq) =>
            new MonsterStates(seq, new[] { new MonsterState(5, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 10, 10, 0, 255) });

        [Fact]
        public void Look_FromAGuest_ReachesHostAndOtherGuests_NotTheSender()
        {
            var a = AddClient();
            var b = AddClient();
            a.Session.SendLocalLook(Look(1));
            _host.SendLocalLook(Look(0));
            Pump();
            Assert.Equal(new[] { Look(1) }, _hostLooks);
            Assert.Contains(Look(1), b.Looks);
            Assert.Contains(Look(0), b.Looks);
            Assert.DoesNotContain(a.Looks, l => l.PlayerId == 1);
            Assert.Contains(Look(0), a.Looks);
        }

        [Fact]
        public void Look_WithAnotherPlayersId_IsDropped()
        {
            var a = AddClient();
            var b = AddClient();
            a.Session.SendLocalLook(Look(2));
            Pump();
            Assert.Empty(_hostLooks);
            Assert.Empty(b.Looks);
        }

        [Fact]
        public void Look_IsResentToALateJoiner_ButNotForPlayersWhoLeft()
        {
            var a = AddClient();
            var b = AddClient();
            a.Session.SendLocalLook(Look(1, 1));
            a.Session.SendLocalLook(Look(1, 2));
            b.Session.SendLocalLook(Look(2));
            _host.SendLocalLook(Look(0));
            Pump();
            b.Session.Leave();
            _clients.Remove(b);
            Pump();

            var late = AddClient();
            Pump();
            Assert.Contains(Look(0), late.Looks);
            Assert.Contains(Look(1, 2), late.Looks);
            Assert.DoesNotContain(Look(1, 1), late.Looks);
            // Player 2 left, so its cached look must not reach whoever takes id 2 next.
            Assert.DoesNotContain(late.Looks, l => l.PlayerId == 2);
        }

        [Fact]
        public void HitReport_ReachesOnlyTheHost_AndASpoofedAttackerIsDropped()
        {
            var a = AddClient();
            var b = AddClient();
            a.Session.SendHit(Hit(1));
            a.Session.SendHit(Hit(2));
            Pump();
            Assert.Equal(new[] { Hit(1) }, _hostHits);
            Assert.Empty(b.Monsters);
            Assert.Empty(b.Gone);
        }

        [Fact]
        public void ParryReport_ReachesTheHost_AndASpoofedPlayerIsDropped()
        {
            var a = AddClient();
            a.Session.SendParry(new ParryReport(1, 9));
            a.Session.SendParry(new ParryReport(0, 9));
            Pump();
            Assert.Equal(new[] { new ParryReport(1, 9) }, _hostParries);
        }

        [Fact]
        public void SendTo_ReachesOnlyThatPlayer_AndUnknownIdIsIgnored()
        {
            var a = AddClient();
            var b = AddClient();
            Assert.Equal(new byte[] { 1, 2 }, _host.PlayerIds.OrderBy(i => i));
            _host.SendTo(2, new MonsterGone(5, GoneReason.Removed), SendMode.Reliable);
            _host.SendTo(3, new MonsterGone(6, GoneReason.Removed), SendMode.Reliable);
            Pump();
            Assert.Empty(a.Gone);
            Assert.Equal(new[] { new MonsterGone(5, GoneReason.Removed) }, b.Gone);
        }

        [Fact]
        public void MonsterStates_FromTheHost_ReachClientEvent_InOrderOfSequence()
        {
            var a = AddClient();
            _host.SendTo(1, Monsters(5), SendMode.Unreliable);
            Pump(1);
            _host.SendTo(1, Monsters(3), SendMode.Unreliable);
            Pump(1);
            _host.SendTo(1, Monsters(6), SendMode.Unreliable);
            Pump();
            Assert.Equal(new uint[] { 5, 6 }, a.Monsters.Select(m => m.Sequence));
        }

        [Fact]
        public void GuardStates_FromTheHost_ReachClientEvent_InOrderOfSequence()
        {
            var a = AddClient();
            foreach (var sequence in new uint[] { 5, 3, 6 })
            {
                _host.SendTo(1, new GuardStates(sequence, new[] { new GuardState(0, 2, 41, 1f, 2f, 1, 0, 3, 0, 3, 1, 0f) }), SendMode.Unreliable);
                Pump(1);
            }
            Pump();
            Assert.Equal(new uint[] { 5, 6 }, a.Guards.Select(g => g.Sequence));
        }
        [Fact]
        public void ExecutionReport_ReachesTheHost_AndASpoofedPlayerIsDropped()
        {
            var got = new List<ExecutionReport>();
            _host.ExecutionReceived += e => got.Add(e);
            var a = AddClient();
            a.Session.SendExecution(new ExecutionReport(1, 9, true));
            a.Session.SendExecution(new ExecutionReport(2, 9, true));
            a.Session.SendExecution(new ExecutionReport(1, 9, false));
            Pump();
            Assert.Equal(new[] { new ExecutionReport(1, 9, true), new ExecutionReport(1, 9, false) }, got);
        }
        [Fact]
        public void SpawnRequest_ReachesTheHost_AndASpoofedPlayerIsDropped()
        {
            var config = Config("host");
            config.TestMode = true;
            _host = new HostSession(_hostTransport, config, () => true, () => null);
            var got = new List<SpawnRequest>();
            _host.SpawnRequested += r => got.Add(r);
            var a = AddClient(config);
            a.Session.SendSpawnRequest(new SpawnRequest(1, "dog"));
            a.Session.SendSpawnRequest(new SpawnRequest(2, "knight"));
            Pump();
            Assert.Equal(new[] { new SpawnRequest(1, "dog") }, got);
        }

        [Fact]
        public void Snapshot_IsSentWithWelcome()
        {
            _snapshot = PacketCodecTests.Snapshot("dragon", "lever_1");
            var a = AddClient();
            Assert.Equal(_snapshot, a.Session.World.Current);
            Assert.Equal(1, a.WorldsReceived);
        }

        [Fact]
        public void NoSnapshot_WhenTheHostHasNone()
        {
            var a = AddClient();
            Assert.NotNull(a.Session.LocalPlayerId);
            Assert.Null(a.Session.World.Current);
        }

        [Fact]
        public void WorldFlags_FromAGuest_ReachHostEvent_AndOtherGuests_NotTheSender()
        {
            var got = new List<WorldFlags>();
            _host.FlagsReceived += f => got.Add(f);
            _snapshot = PacketCodecTests.Snapshot();
            var a = AddClient();
            var b = AddClient();
            a.Session.SendFlags(new[] { "lever_3" });
            Pump();
            Assert.Equal(new[] { new WorldFlags(1, new[] { "lever_3" }) }, got);
            Assert.Equal(new[] { new WorldFlags(1, new[] { "lever_3" }) }, b.Flags);
            Assert.Empty(a.Flags);
            Assert.Contains("lever_3", b.Session.World.Current.Flags);
            Assert.Contains("lever_3", a.Session.World.Current.Flags);
        }

        [Fact]
        public void WorldFlagsReset_FromAGuest_ReachHostAndOtherGuests_AndLeaveEveryStoredWorld()
        {
            var got = new List<WorldFlagsReset>();
            _host.FlagsResetReceived += f => got.Add(f);
            _snapshot = PacketCodecTests.Snapshot();
            var a = AddClient();
            var b = AddClient();
            a.Session.SendFlags(new[] { "lever_3" });
            Pump();
            a.Session.SendFlagsReset(new[] { "lever_3" });
            a.Transport.Send(PeerId.Host, PacketCodec.Encode(new WorldFlagsReset(2, new[] { "spoof" })), SendMode.Reliable);
            Pump();
            Assert.Equal(new[] { new WorldFlagsReset(1, new[] { "lever_3" }) }, got);
            Assert.Equal(new[] { new WorldFlagsReset(1, new[] { "lever_3" }) }, b.Resets);
            Assert.Empty(a.Resets);
            Assert.DoesNotContain("lever_3", a.Session.World.Current.Flags);
            Assert.DoesNotContain("lever_3", b.Session.World.Current.Flags);
        }

        [Fact]
        public void HostFlagsReset_ReachEveryGuest()
        {
            var a = AddClient();
            _host.Broadcast(new WorldFlagsReset(0, new[] { "dragon" }));
            Pump();
            Assert.Single(a.Resets);
        }

        [Fact]
        public void WorldFlags_WithAnotherPlayersId_AreDropped()
        {
            var got = new List<WorldFlags>();
            _host.FlagsReceived += f => got.Add(f);
            var a = AddClient();
            var b = AddClient();
            a.Transport.Send(PeerId.Host, PacketCodec.Encode(new WorldFlags(2, new[] { "x" })), SendMode.Reliable);
            Pump();
            Assert.Empty(got);
            Assert.Empty(b.Flags);
        }

        [Fact]
        public void Prayer_RelaysOnceToEveryoneExceptCaster_OnlyInWorld()
        {
            var a = AddClient();
            var b = AddClient();
            var c = AddClient();
            var received = new List<byte>();
            _host.PrayerReceived += p => received.Add(0);
            a.Session.PrayerReceived += p => received.Add(1);
            b.Session.PrayerReceived += p => received.Add(2);
            c.Session.PrayerReceived += p => received.Add(3);
            var cast = new PrayerCast(a.Session.LocalPlayerId.Value, 34, 100, 200, 1.5f);
            a.Session.SendPrayer(cast);
            Pump();
            Assert.Equal(new byte[] { 0, 2, 3 }, received.OrderBy(id => id));
            received.Clear();
            _host.Broadcast(new PrayerCast(0, 4, 100, 200, 1.5f));
            Pump();
            Assert.Equal(new byte[] { 1, 2, 3 }, received.OrderBy(id => id));
            received.Clear();
            b.Transport.Send(PeerId.Host, PacketCodec.Encode(cast), SendMode.Reliable);
            Pump();
            Assert.Empty(received);
            _worldReady = false;
            a.Session.SendPrayer(cast);
            Pump();
            Assert.Empty(received);
        }

        [Fact]
        public void Host_RelaysItemsTaken_ToOtherGuestsOnly()
        {
            var got = new List<ItemsTaken>();
            _host.ItemsTakenReceived += t => got.Add(t);
            var a = AddClient();
            var b = AddClient();
            a.Session.SendItemsTaken("sack_3", new[] { "salt1" });
            Pump();
            var expected = new[] { new ItemsTaken(1, "sack_3", new[] { "salt1" }) };
            Assert.Equal(expected, got);
            Assert.Equal(expected, b.Taken);
            Assert.Empty(a.Taken);
        }

        [Fact]
        public void Host_DropsItemsTaken_FromWrongPlayer()
        {
            var got = new List<ItemsTaken>();
            _host.ItemsTakenReceived += t => got.Add(t);
            var a = AddClient();
            var b = AddClient();
            a.Transport.Send(PeerId.Host, PacketCodec.Encode(new ItemsTaken(2, "sack_3", new[] { "salt1" })), SendMode.Reliable);
            Pump();
            Assert.Empty(got);
            Assert.Empty(b.Taken);
        }

        [Fact]
        public void Host_IgnoresItemsTaken_WhenNotInWorld()
        {
            var got = new List<ItemsTaken>();
            _host.ItemsTakenReceived += t => got.Add(t);
            var a = AddClient();
            var b = AddClient();
            _worldReady = false;
            a.Session.SendItemsTaken("sack_3", new[] { "salt1" });
            Pump();
            Assert.Empty(got);
            Assert.Empty(b.Taken);
        }

        [Fact]
        public void Host_HearsAGuestsBossDeath_FromThatGuestOnly()
        {
            var got = new List<BossDeath>();
            _host.BossDeathReceived += d => got.Add(d);
            var a = AddClient();
            var b = AddClient();
            a.Session.SendBossDeath();
            a.Transport.Send(PeerId.Host, PacketCodec.Encode(new BossDeath(2)), SendMode.Reliable);
            Pump();
            Assert.Equal(new[] { new BossDeath(1) }, got);
        }

        [Fact]
        public void Host_IgnoresFixedDrop_FromGuest()
        {
            var a = AddClient();
            var b = AddClient();
            a.Transport.Send(PeerId.Host, PacketCodec.Encode(new FixedDrop("bandit_7", new[] { "key_x" }, 1f, 2f)), SendMode.Reliable);
            Pump();
            Assert.Empty(b.Drops);
            Assert.Empty(a.Drops);
        }

        [Fact]
        public void HostKillShare_ReachesEveryGuest()
        {
            var a = AddClient();
            var b = AddClient();
            _host.Broadcast(new KillShare(388, 17, false));
            Pump();
            Assert.Equal(new[] { new KillShare(388, 17, false) }, a.Kills);
            Assert.Equal(new[] { new KillShare(388, 17, false) }, b.Kills);
        }

        [Fact]
        public void Host_IgnoresKillShare_FromGuest()
        {
            var a = AddClient();
            var b = AddClient();
            a.Transport.Send(PeerId.Host, PacketCodec.Encode(new KillShare(388, 17, false)), SendMode.Reliable);
            Pump();
            Assert.Empty(a.Kills);
            Assert.Empty(b.Kills);
        }

        [Fact]
        public void Client_RaisesFixedDropReceived()
        {
            var a = AddClient();
            _host.Broadcast(new FixedDrop("bandit_7", new[] { "key_x" }, 1f, 2f));
            Pump();
            Assert.Equal(new[] { new FixedDrop("bandit_7", new[] { "key_x" }, 1f, 2f) }, a.Drops);
        }

        [Fact]
        public void HostFlags_ReachEveryGuest()
        {
            var a = AddClient();
            var b = AddClient();
            _host.Broadcast(new WorldFlags(0, new[] { "dragon" }));
            Pump();
            Assert.Single(a.Flags);
            Assert.Single(b.Flags);
        }

        [Fact]
        public void SequenceFired_FromAGuest_IsRelayedLikeFlags()
        {
            var got = new List<SequenceFired>();
            _host.SequenceReceived += s => got.Add(s);
            var a = AddClient();
            var b = AddClient();
            a.Session.SendSequence("gate_3");
            a.Transport.Send(PeerId.Host, PacketCodec.Encode(new SequenceFired(2, "spoof")), SendMode.Reliable);
            Pump();
            Assert.Equal(new[] { new SequenceFired(1, "gate_3") }, got);
            Assert.Equal(new[] { new SequenceFired(1, "gate_3") }, b.Sequences);
            Assert.Empty(a.Sequences);
        }

        [Fact]
        public void SanctuaryState_FromAGuest_GoesToTheHostOnly_UntilTheHostBroadcastsIt()
        {
            var got = new List<(SanctuaryState, byte)>();
            _host.SanctuaryReceived += (s, from) => got.Add((s, from));
            _snapshot = PacketCodecTests.Snapshot();
            var a = AddClient();
            var b = AddClient();
            var claim = new SanctuaryState(5, 2, 1, new[] { -1, -1, -1, -1 });
            a.Session.SendSanctuary(claim);
            Pump();
            Assert.Equal(new[] { (claim, (byte)1) }, got);
            Assert.Empty(b.Sanctuaries);
            Assert.Equal(claim, a.Session.World.Current.Sanctuaries[5]);

            _host.Broadcast(claim);
            Pump();
            Assert.Equal(new[] { claim }, b.Sanctuaries);
            Assert.Equal(claim, b.Session.World.Current.Sanctuaries[5]);
        }

        [Fact]
        public void HostAbilities_FromAGuest_IsDropped()
        {
            var a = AddClient();
            var b = AddClient();
            a.Transport.Send(PeerId.Host, PacketCodec.Encode(new HostAbilities(1, new string[0])), SendMode.Reliable);
            Pump();
            Assert.Empty(b.Abilities);

            _host.Broadcast(new HostAbilities(3, new[] { "key_fortress" }));
            Pump();
            Assert.Equal(new[] { new HostAbilities(3, new[] { "key_fortress" }) }, b.Abilities);
        }

        [Fact]
        public void RefreshRequest_ReachesOnlyTheHost_AndASpoofedPlayerIsDropped()
        {
            var got = new List<RefreshRequest>();
            _host.RefreshRequested += r => got.Add(r);
            var a = AddClient();
            a.Session.SendRefreshRequest();
            a.Transport.Send(PeerId.Host, PacketCodec.Encode(new RefreshRequest(2)), SendMode.Reliable);
            Pump();
            Assert.Equal(new[] { new RefreshRequest(1) }, got);
        }

        [Fact]
        public void WorldMessages_AreDropped_WhileTheHostIsNotInTheWorld()
        {
            var flags = new List<WorldFlags>();
            var sequences = new List<SequenceFired>();
            var sanctuaries = new List<SanctuaryState>();
            var refreshes = new List<RefreshRequest>();
            _host.FlagsReceived += f => flags.Add(f);
            _host.SequenceReceived += s => sequences.Add(s);
            _host.SanctuaryReceived += (s, from) => sanctuaries.Add(s);
            _host.RefreshRequested += r => refreshes.Add(r);
            var a = AddClient();
            var b = AddClient();
            _worldReady = false;
            a.Session.SendFlags(new[] { "lever_3" });
            a.Session.SendSequence("gate_3");
            a.Session.SendSanctuary(new SanctuaryState(5, 2, 1, new int[4]));
            a.Session.SendRefreshRequest();
            Pump();
            Assert.Empty(flags);
            Assert.Empty(sequences);
            Assert.Empty(sanctuaries);
            Assert.Empty(refreshes);
            Assert.Empty(b.Flags);
            Assert.Empty(b.Sequences);
        }

        [Fact]
        public void ClientWorld_AppliesLaterFlags_WithoutDuplicates()
        {
            _snapshot = PacketCodecTests.Snapshot("a");
            var c = AddClient();
            _host.Broadcast(new WorldFlags(0, new[] { "b", "a" }));
            _host.Broadcast(new WorldFlags(0, new[] { "b" }));
            Pump();
            Assert.Equal(new[] { "a", "b" }, c.Session.World.Current.Flags);
        }
    }
}
