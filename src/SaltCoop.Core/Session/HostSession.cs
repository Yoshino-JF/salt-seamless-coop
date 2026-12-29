using System;
using System.Collections.Generic;
using System.Linq;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.Transport;

namespace SaltCoop.Core.Session
{
    /// <summary>Host side of a session. The host is always player 0 and relays every player's state. Not thread-safe.</summary>
    public sealed class HostSession
    {
        private sealed class Peer
        {
            public PeerId Address;
            public byte Id;
            public string Name;
            public uint Nonce;
            public double LastHeard;
            public uint LastSequence;
            public bool HasState;
        }

        private readonly ITransport _transport;
        private readonly SessionConfig _config;
        private readonly Func<bool> _isWorldReady;
        private readonly Func<WorldSnapshot> _snapshotProvider;
        private readonly string _passwordHash;
        private readonly Dictionary<PeerId, Peer> _peers = new Dictionary<PeerId, Peer>();
        private readonly Dictionary<byte, PlayerLook> _looks = new Dictionary<byte, PlayerLook>();
        private double _now;
        private double _lastHeartbeat;
        private uint _heartbeat;

        public event Action<byte, string> PlayerJoined;
        public event Action<byte> PlayerLeft;
        public event Action<PlayerState> StateReceived;
        public event Action<PlayerLook> LookReceived;
        public event Action<HitReport> HitReceived;
        public event Action<ParryReport> ParryReceived;
        public event Action<ExecutionReport> ExecutionReceived;
        public event Action<SpawnRequest> SpawnRequested;
        public event Action<WorldFlags> FlagsReceived;
        public event Action<WorldFlagsReset> FlagsResetReceived;
        public event Action<SequenceFired> SequenceReceived;

        /// <summary>A guest changed a sanctuary. Not relayed: the host decides and broadcasts what the world keeps.</summary>
        public event Action<SanctuaryState, byte> SanctuaryReceived;
        public event Action<RefreshRequest> RefreshRequested;
        public event Action<ItemsTaken> ItemsTakenReceived;
        public event Action<Duel> DuelReceived;
        public Func<byte, bool> CanDuel;
        public bool Dueling { get; private set; }

        public void RouteDuel(Duel duel)
        {
            if (!duel.Valid || (duel.From != 0 && !_peers.Values.Any(p => p.Id == duel.From))) return;
            if (duel.Strike == null)
            {
                if (duel.Active == Dueling || (duel.Active && (_peers.Count == 0 || !_isWorldReady() ||
                    CanDuel == null || !CanDuel(duel.From)))) return;
                Dueling = duel.Active;
                Broadcast(duel);
                DuelReceived?.Invoke(duel);
                return;
            }
            if (!Dueling) return;
            var victim = (byte)duel.Strike.NetId;
            if (victim == 0) DuelReceived?.Invoke(duel);
            else SendTo(victim, duel, SendMode.Reliable);
        }

        public event Action<ShotVisual> ShotReceived;
        public event Action<SaltBat> BatReceived;
        public event Action<PrayerCast> PrayerReceived;
        public event Action<BossDeath> BossDeathReceived;
        public event Action<BossRescue> RescueRequested;
        public event Action<MimicOpened> MimicOpenedReceived;
        /// <summary>A guest's talk with an NPC began or ended (also when it left the session talking).</summary>
        public event Action<NpcTalk> NpcTalkChanged;

        /// <summary>Who talks with which story NPC: the host decides (player 0 is the host itself).</summary>
        public World.NpcTalkBook Talks { get; } = new World.NpcTalkBook();

        /// <summary>The host itself talks with the NPC of this dialog now (-1: with none). False: a guest has it.</summary>
        public bool SetHostTalk(short dialog)
        {
            if (dialog < 0) Talks.Release(0);
            else if (!Talks.TryTake(0, dialog)) return false;
            Broadcast(new NpcTalk(0, dialog), SendMode.Reliable, null);
            return true;
        }

        /// <param name="snapshotProvider">The host's world, sent to each guest right after its Welcome; null sends nothing.</param>
        private const double DroppedNoticeSeconds = 1;
        // Guests let go for silence, until when their link is kept, and when each was last told so.
        private readonly Dictionary<PeerId, (double until, double lastTold)> _dropped = new Dictionary<PeerId, (double, double)>();

        /// <summary>Whether a boss fight is going on in the host's world: nobody joins in the middle of one.</summary>
        public Func<bool> BossFightGoingOn { get; set; }

        public HostSession(ITransport transport, SessionConfig config, Func<bool> isWorldReady, Func<WorldSnapshot> snapshotProvider = null)
        {
            _transport = transport;
            _config = config;
            _isWorldReady = isWorldReady;
            _snapshotProvider = snapshotProvider;
            _passwordHash = SessionConfig.HashPassword(config.Password);
        }

        public int PlayerCount => _peers.Count + 1;

        /// <summary>Ids of the connected guests (the host itself is 0 and not listed).</summary>
        public IEnumerable<byte> PlayerIds => _peers.Values.Select(p => p.Id).ToList();

        public void Tick(double now)
        {
            _now = now;
            _transport.Tick(now);
            while (_transport.TryReceive(out var from, out var data))
            {
                if (PacketCodec.TryDecode(data, out var message)) Handle(from, message);
            }

            foreach (var peer in _peers.Values.Where(p => now - p.LastHeard >= _config.ClientTimeoutSeconds).ToList())
            {
                // Let go for the others (its character goes, a boss fight counts it out), but its link stays for as long
                // as a guest waits for a host: should it send again, it is told it was dropped.
                Remove(peer, false);
                _dropped[peer.Address] = (now + _config.HostTimeoutSeconds, double.MinValue);
            }
            foreach (var address in _dropped.Where(d => now >= d.Value.until).Select(d => d.Key).ToList())
            {
                _dropped.Remove(address);
                _transport.Disconnect(address);
            }

            if (now - _lastHeartbeat >= _config.HeartbeatSeconds)
            {
                _lastHeartbeat = now;
                Broadcast(new Heartbeat(_heartbeat++), SendMode.Unreliable, null);
            }
        }

        public void SendLocalState(PlayerState state) => Broadcast(state, SendMode.Unreliable, null);

        /// <summary>Sends the host's own look to everyone and keeps it for players who join later.</summary>
        public void SendLocalLook(PlayerLook look)
        {
            _looks[0] = look;
            Broadcast(look, SendMode.Reliable, null);
        }

        /// <summary>Whether a connected guest has not been heard for this long (it is not dropped yet).</summary>
        public bool AnyGuestSilent(double now, double seconds) => _peers.Values.Any(p => now - p.LastHeard >= seconds);

        /// <summary>Sends to one guest; an id that is not connected is ignored.</summary>
        public void SendTo(byte playerId, IMessage message, SendMode mode)
        {
            var peer = _peers.Values.FirstOrDefault(p => p.Id == playerId);
            if (peer != null) Send(peer.Address, message, mode);
        }

        /// <summary>Sends reliably to every guest.</summary>
        public void SendVisual(ShotVisual shot) => Broadcast(shot, SendMode.Unreliable, null);

        public void Broadcast(IMessage message) => Broadcast(message, SendMode.Reliable, null);

        public void Leave() => Broadcast(new Bye(), SendMode.Reliable, null);

        private void Handle(PeerId from, IMessage message)
        {
            if (message is Hello hello)
            {
                _dropped.Remove(from);
                HandleHello(from, hello);
                return;
            }

            if (!_peers.TryGetValue(from, out var peer))
            {
                if (_dropped.TryGetValue(from, out var gone) && _now - gone.lastTold >= DroppedNoticeSeconds)
                {
                    _dropped[from] = (gone.until, _now);
                    Send(from, new Dropped(), SendMode.Reliable);
                }
                return;
            }
            peer.LastHeard = _now;

            switch (message)
            {
                case PlayerState state:
                    if (state.PlayerId != peer.Id) return;
                    if (peer.HasState && state.Sequence <= peer.LastSequence) return;
                    peer.HasState = true;
                    peer.LastSequence = state.Sequence;
                    StateReceived?.Invoke(state);
                    Broadcast(state, SendMode.Unreliable, peer);
                    break;
                case PlayerLook look:
                    if (look.PlayerId != peer.Id) return;
                    _looks[peer.Id] = look;
                    LookReceived?.Invoke(look);
                    Broadcast(look, SendMode.Reliable, peer);
                    break;
                case HitReport hit:
                    if (hit.AttackerId == peer.Id) HitReceived?.Invoke(hit);
                    break;
                case ParryReport parry:
                    if (parry.PlayerId == peer.Id) ParryReceived?.Invoke(parry);
                    break;
                case Duel duel:
                    if (duel.From == peer.Id) RouteDuel(duel);
                    break;
                case ShotVisual shot:
                    if (shot.FromPlayer != peer.Id) return;
                    Broadcast(shot, SendMode.Unreliable, peer);
                    ShotReceived?.Invoke(shot);
                    break;
                case SaltBat bat:
                    if (!bat.Recovered && bat.Player == peer.Id) BatReceived?.Invoke(bat);
                    break;
                case SpawnRequest spawn:
                    if (_config.TestMode && spawn.PlayerId == peer.Id) SpawnRequested?.Invoke(spawn);
                    break;
                case ExecutionReport execution:
                    if (execution.PlayerId == peer.Id) ExecutionReceived?.Invoke(execution);
                    break;
                case WorldFlags _:
                case WorldFlagsReset _:
                case SequenceFired _:
                case SanctuaryState _:
                case RefreshRequest _:
                case ItemsTaken _:
                case PrayerCast _:
                case BossDeath _:
                case BossRescue _:
                case MimicOpened _:
                    // A host back at the title screen has no world to write these into, and must not relay them either.
                    if (_isWorldReady()) HandleWorld(peer, message);
                    break;
                case NpcTalk talk:
                    if (talk.PlayerId != peer.Id) break;
                    if (talk.Dialog >= 0 && !Talks.TryTake(peer.Id, talk.Dialog))
                    {
                        // Another was first: only the asker hears, and closes its dialog.
                        Send(peer.Address, new NpcTalk(peer.Id, -1), SendMode.Reliable);
                        break;
                    }
                    if (talk.Dialog < 0) Talks.Release(peer.Id);
                    NpcTalkChanged?.Invoke(talk);
                    Broadcast(talk, SendMode.Reliable, peer);
                    break;
                case Bye _:
                    Remove(peer);
                    break;
            }
        }

        private void HandleWorld(Peer peer, IMessage message)
        {
            switch (message)
            {
                case WorldFlags flags:
                    if (flags.FromPlayer != peer.Id) return;
                    FlagsReceived?.Invoke(flags);
                    Broadcast(flags, SendMode.Reliable, peer);
                    break;
                case WorldFlagsReset reset:
                    if (reset.FromPlayer != peer.Id) return;
                    FlagsResetReceived?.Invoke(reset);
                    Broadcast(reset, SendMode.Reliable, peer);
                    break;
                case SequenceFired sequence:
                    if (sequence.FromPlayer != peer.Id) return;
                    SequenceReceived?.Invoke(sequence);
                    Broadcast(sequence, SendMode.Reliable, peer);
                    break;
                case SanctuaryState sanctuary:
                    SanctuaryReceived?.Invoke(sanctuary, peer.Id);
                    break;
                case RefreshRequest refresh:
                    if (refresh.PlayerId == peer.Id) RefreshRequested?.Invoke(refresh);
                    break;
                case BossRescue rescue:
                    if (rescue.FromGuest(peer.Id)) RescueRequested?.Invoke(rescue);
                    break;
                case BossDeath death:
                    if (death.PlayerId == peer.Id) BossDeathReceived?.Invoke(death);
                    break;
                case MimicOpened mimic:
                    if (mimic.PlayerId == peer.Id) MimicOpenedReceived?.Invoke(mimic);
                    break;
                case PrayerCast prayer:
                    if (prayer.FromPlayer != peer.Id) return;
                    Broadcast(prayer, SendMode.Reliable, peer);
                    PrayerReceived?.Invoke(prayer);
                    break;
                case ItemsTaken taken:
                    if (taken.FromPlayer != peer.Id) return;
                    ItemsTakenReceived?.Invoke(taken);
                    Broadcast(taken, SendMode.Reliable, peer);
                    break;
            }
        }

        private void HandleHello(PeerId from, Hello hello)
        {
            if (_peers.TryGetValue(from, out var existing))
            {
                if (existing.Nonce == hello.Nonce)
                {
                    // The guest retried because it has not heard back yet.
                    existing.LastHeard = _now;
                    SendWelcome(existing);
                    return;
                }

                // The same Steam user with a new nonce restarted the game before the old session timed out. Treat the old
                // one as gone so that everyone resets its sequence numbers. The link itself stays open for the reply.
                Remove(existing, false);
            }

            var reason = Validate(hello);
            if (reason != null)
            {
                Send(from, new Reject(reason.Value), SendMode.Reliable);
                return;
            }

            if (Dueling) RouteDuel(new Duel(0, false));
            var peer = new Peer { Address = from, Id = NextId(), Name = hello.Name, Nonce = hello.Nonce, LastHeard = _now };
            SendWelcome(peer);
            Broadcast(new PlayerJoined(peer.Id, peer.Name), SendMode.Reliable, null);
            _peers[from] = peer;
            PlayerJoined?.Invoke(peer.Id, peer.Name);
        }

        private void SendWelcome(Peer peer)
        {
            Send(peer.Address, new Welcome(peer.Id, (byte)_config.MaxPlayers, (byte)Math.Max(1, Math.Min(255, _config.HostTimeoutSeconds))), SendMode.Reliable);
            var snapshot = _snapshotProvider?.Invoke();
            if (snapshot != null) Send(peer.Address, snapshot, SendMode.Reliable);
            Send(peer.Address, new PlayerJoined(0, _config.Name), SendMode.Reliable);
            // The talks going on, so that a newcomer does not open one of them (its own game runs the first lines of a
            // dialog before the host can say no).
            foreach (var talk in Talks.All) Send(peer.Address, new NpcTalk(talk.Key, talk.Value), SendMode.Reliable);
            foreach (var other in _peers.Values)
            {
                if (other != peer) Send(peer.Address, new PlayerJoined(other.Id, other.Name), SendMode.Reliable);
            }
            foreach (var look in _looks.Values)
            {
                if (look.PlayerId != peer.Id) Send(peer.Address, look, SendMode.Reliable);
            }
        }

        public Func<PeerId, bool> InLobby;

        private RejectReason? Validate(Hello hello)
        {
            if (hello.ProtocolVersion != PacketCodec.ProtocolVersion) return RejectReason.ProtocolMismatch;
            if (hello.ModVersion != _config.ModVersion) return RejectReason.ModVersionMismatch;
            if (hello.GameFingerprint != _config.GameFingerprint) return RejectReason.GameVersionMismatch;
            if (hello.PasswordHash != _passwordHash) return RejectReason.WrongPassword;
            // Test tools reset and spawn things; they must never reach a normal save, in either direction.
            if (hello.TestMode != _config.TestMode) return RejectReason.TestModeMismatch;
            if (!_isWorldReady()) return RejectReason.WorldNotReady;
            if (BossFightGoingOn != null && BossFightGoingOn()) return RejectReason.BossFightInProgress;
            if (_peers.Count + 1 >= _config.MaxPlayers && InLobby != null)
                foreach (var stale in _peers.Values.Where(p => _now - p.LastHeard >= 2 && !InLobby(p.Address)).ToList())
                    Remove(stale);
            if (_peers.Count + 1 >= _config.MaxPlayers) return RejectReason.RoomFull;
            return null;
        }

        private byte NextId()
        {
            for (byte id = 1; id < _config.MaxPlayers; id++)
            {
                if (_peers.Values.All(p => p.Id != id)) return id;
            }
            throw new InvalidOperationException("No free player id");
        }

        private void Remove(Peer peer, bool closeLink = true)
        {
            _peers.Remove(peer.Address);
            if (Dueling) RouteDuel(new Duel(0, false));
            _looks.Remove(peer.Id);
            if (closeLink) _transport.Disconnect(peer.Address);
            if (Talks.HeldBy(peer.Id) != null)
            {
                // It left talking: the NPC is free again.
                Talks.Release(peer.Id);
                var freed = new NpcTalk(peer.Id, -1);
                NpcTalkChanged?.Invoke(freed);
                Broadcast(freed, SendMode.Reliable, null);
            }
            Broadcast(new PlayerLeft(peer.Id), SendMode.Reliable, null);
            PlayerLeft?.Invoke(peer.Id);
        }

        private void Broadcast(IMessage message, SendMode mode, Peer except)
        {
            var data = PacketCodec.Encode(message);
            foreach (var peer in _peers.Values)
            {
                if (peer != except) _transport.Send(peer.Address, data, mode);
            }
        }

        private void Send(PeerId to, IMessage message, SendMode mode) => _transport.Send(to, PacketCodec.Encode(message), mode);
    }
}
