using System;
using System.Collections.Generic;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.Transport;
using SaltCoop.Core.World;

namespace SaltCoop.Core.Session
{
    /// <summary>Guest side of a session. Not thread-safe.</summary>
    public sealed class ClientSession
    {
        private readonly ITransport _transport;
        private readonly SessionConfig _config;
        private readonly HashSet<byte> _departed = new HashSet<byte>();
        private readonly Dictionary<byte, uint> _lastSequence = new Dictionary<byte, uint>();
        private readonly uint _nonce = (uint)Guid.NewGuid().GetHashCode();
        private double? _lastHello;
        private double _now;
        private double? _lastHeard;
        private double _lastHeartbeat;
        private uint _heartbeat;
        private uint? _lastMonsterSequence;
        private uint? _lastGuardSequence;
        private bool _silent;
        private double _hostWait;
        private bool _ended;

        public event Action<byte, string> PlayerJoined;
        public event Action<byte> PlayerLeft;
        public event Action<PlayerState> StateReceived;
        public event Action<RejectReason> Rejected;
        public event Action HostLost;
        public event Action<PlayerLook> LookReceived;
        /// <summary>The host has been silent for a few seconds (the argument); it may yet come back.</summary>
        public event Action<double> HostSilent;
        /// <summary>The host is heard again after HostSilent.</summary>
        public event Action HostResumed;
        /// <summary>The host let this guest go for silence and says so: the session is over for it.</summary>
        public event Action Dropped;
        public event Action<MonsterStates> MonstersReceived;
        public event Action<GuardStates> GuardsReceived;
        public event Action<MonsterGone> MonsterGoneReceived;
        public event Action<WorldSnapshot> WorldReceived;
        public event Action<WorldFlags> FlagsReceived;
        public event Action<WorldFlagsReset> FlagsResetReceived;
        public event Action<SequenceFired> SequenceReceived;
        public event Action<SanctuaryState> SanctuaryReceived;
        public event Action<HostAbilities> AbilitiesReceived;
        public event Action<ItemsTaken> ItemsTakenReceived;
        public event Action<Duel> DuelReceived;
        public event Action<ShotVisual> ShotReceived;
        public event Action<SaltBat> BatReceived;
        public event Action<PrayerCast> PrayerReceived;
        public event Action<FixedDrop> FixedDropReceived;
        public event Action<KillShare> KillShareReceived;
        public event Action<BossFight> BossFightReceived;
        public event Action<BossRescue> RescueReceived;
        /// <summary>Another player's talk with an NPC began or ended; or, about this player with -1, its own was refused.</summary>
        public event Action<NpcTalk> NpcTalkReceived;

        /// <summary>The host never answered, as opposed to HostLost: it answered and then went away.</summary>
        public event Action ConnectFailed;

        public ClientSession(ITransport transport, SessionConfig config)
        {
            _transport = transport;
            _config = config;
            _hostWait = config.HostTimeoutSeconds;
        }

        public byte? LocalPlayerId { get; private set; }

        /// <summary>
        /// Welcomed but without the host's world, the guest asks again (the same Hello: the host answers it with the
        /// welcome and the world anew) until the world is there. Without it a lost world left the guest at the title,
        /// "connected" and unable to open a save, for ever (a player's report, 0.8.1).
        /// </summary>
        public bool AsksForWorld { get; set; }

        /// <summary>The guest asked for the world again: seconds since its welcome.</summary>
        public event Action<double> WorldAskedAgain;

        /// <summary>Something from the host could not be read: its type byte and its length. It is dropped.</summary>
        public event Action<int, int> Undecodable;

        private double? _welcomedAt, _lastWorldAsk;

        /// <summary>The host's world: the snapshot from joining plus every later change, including this guest's own.</summary>
        public WorldSnapshotStore World { get; } = new WorldSnapshotStore();

        public void Start() => SendHello();

        public void Tick(double now)
        {
            _now = now;
            if (_lastHeard == null) _lastHeard = now;
            _transport.Tick(now);
            while (!_ended && _transport.TryReceive(out var from, out var data))
            {
                if (from != PeerId.Host) continue;
                if (PacketCodec.TryDecode(data, out var message)) Handle(message);
                else Undecodable?.Invoke(data != null && data.Length > 2 ? data[2] : -1, data?.Length ?? 0);
            }
            if (_ended) return;

            var silence = now - _lastHeard.Value;
            if (LocalPlayerId != null && !_silent && silence >= _config.HostSilentSeconds && silence < _hostWait)
            {
                _silent = true;
                HostSilent?.Invoke(silence);
            }
            if (silence >= _hostWait)
            {
                if (LocalPlayerId != null)
                {
                    EndWithHostLost();
                }
                else
                {
                    _ended = true;
                    ConnectFailed?.Invoke();
                }
                return;
            }

            if (LocalPlayerId == null)
            {
                if (_lastHello == null) _lastHello = now;
                if (now - _lastHello.Value >= _config.HelloRetrySeconds)
                {
                    _lastHello = now;
                    SendHello();
                }
            }

            if (LocalPlayerId != null && AsksForWorld && World.Current == null)
            {
                if (_welcomedAt == null) _welcomedAt = _lastWorldAsk = now;
                // A live Steam route can keep delivering heartbeats and Welcomes without a usable world.
                // Retire the link and let the title-screen search create a fresh session.
                if (now - _welcomedAt.Value >= Math.Max(30, _hostWait))
                {
                    Leave();
                    ConnectFailed?.Invoke();
                    return;
                }
                if (now - _lastWorldAsk.Value >= _config.HelloRetrySeconds)
                {
                    _lastWorldAsk = now;
                    SendHello();
                    WorldAskedAgain?.Invoke(now - _welcomedAt.Value);
                }
            }

            if (LocalPlayerId != null && now - _lastHeartbeat >= _config.HeartbeatSeconds)
            {
                _lastHeartbeat = now;
                _transport.Send(PeerId.Host, PacketCodec.Encode(new Heartbeat(_heartbeat++)), SendMode.Unreliable);
            }
        }

        public void SendLocalState(PlayerState state)
        {
            if (!_ended) _transport.Send(PeerId.Host, PacketCodec.Encode(state), SendMode.Unreliable);
        }

        public void SendLocalLook(PlayerLook look)
        {
            if (!_ended) _transport.Send(PeerId.Host, PacketCodec.Encode(look), SendMode.Reliable);
        }

        public void SendHit(HitReport hit)
        {
            if (!_ended) _transport.Send(PeerId.Host, PacketCodec.Encode(hit), SendMode.Reliable);
        }

        public void SendParry(ParryReport parry)
        {
            if (!_ended) _transport.Send(PeerId.Host, PacketCodec.Encode(parry), SendMode.Reliable);
        }

        public void SendSpawnRequest(SpawnRequest request)
        {
            if (!_ended) _transport.Send(PeerId.Host, PacketCodec.Encode(request), SendMode.Reliable);
        }

        public void SendExecution(ExecutionReport execution)
        {
            if (!_ended) _transport.Send(PeerId.Host, PacketCodec.Encode(execution), SendMode.Reliable);
        }

        public void SendFlags(string[] flags)
        {
            if (_ended || LocalPlayerId == null || flags == null || flags.Length == 0) return;
            World.AddFlags(flags);
            _transport.Send(PeerId.Host, PacketCodec.Encode(new WorldFlags(LocalPlayerId.Value, flags)), SendMode.Reliable);
        }

        /// <summary>This player talks with the NPC of this dialog now; -1: with none.</summary>
        public void SendNpcTalk(short dialog)
        {
            if (!_ended && LocalPlayerId != null) _transport.Send(PeerId.Host, PacketCodec.Encode(new NpcTalk(LocalPlayerId.Value, dialog)), SendMode.Reliable);
        }

        public void SendMimicOpened(ushort netId)
        {
            if (!_ended && LocalPlayerId != null) _transport.Send(PeerId.Host, PacketCodec.Encode(new MimicOpened(LocalPlayerId.Value, netId)), SendMode.Reliable);
        }

        public void SendRescue(BossRescue request)
        {
            if (!_ended && LocalPlayerId.HasValue && request.FromGuest(LocalPlayerId.Value))
                _transport.Send(PeerId.Host, PacketCodec.Encode(request), SendMode.Reliable);
        }

        public void SendBossDeath()
        {
            if (!_ended && LocalPlayerId != null) _transport.Send(PeerId.Host, PacketCodec.Encode(new BossDeath(LocalPlayerId.Value)), SendMode.Reliable);
        }

        public void SendDuel(Duel duel)
        {
            if (!_ended && LocalPlayerId == duel.From && duel.Valid)
                _transport.Send(PeerId.Host, PacketCodec.Encode(duel), SendMode.Reliable);
        }

        public void SendVisual(ShotVisual shot)
        {
            if (!_ended && LocalPlayerId == shot.FromPlayer && shot.Valid)
                _transport.Send(PeerId.Host, PacketCodec.Encode(shot), SendMode.Unreliable);
        }

        public void SendBat(SaltBat bat)
        {
            if (!_ended && LocalPlayerId == bat.Player && bat.Valid && !bat.Recovered)
                _transport.Send(PeerId.Host, PacketCodec.Encode(bat), SendMode.Reliable);
        }

        public void SendPrayer(PrayerCast prayer)
        {
            if (!_ended && LocalPlayerId == prayer.FromPlayer && prayer.Valid)
                _transport.Send(PeerId.Host, PacketCodec.Encode(prayer), SendMode.Reliable);
        }

        public void SendItemsTaken(string flag, string[] items)
        {
            if (_ended || LocalPlayerId == null || string.IsNullOrEmpty(flag) || items == null) return;
            _transport.Send(PeerId.Host, PacketCodec.Encode(new ItemsTaken(LocalPlayerId.Value, flag, items)), SendMode.Reliable);
        }

        public void SendFlagsReset(string[] flags)
        {
            if (_ended || LocalPlayerId == null || flags == null || flags.Length == 0) return;
            World.RemoveFlags(flags);
            _transport.Send(PeerId.Host, PacketCodec.Encode(new WorldFlagsReset(LocalPlayerId.Value, flags)), SendMode.Reliable);
        }

        public void SendSequence(string name)
        {
            if (_ended || LocalPlayerId == null) return;
            _transport.Send(PeerId.Host, PacketCodec.Encode(new SequenceFired(LocalPlayerId.Value, name)), SendMode.Reliable);
        }

        public void SendSanctuary(SanctuaryState state)
        {
            if (_ended || LocalPlayerId == null) return;
            World.SetSanctuary(state);
            _transport.Send(PeerId.Host, PacketCodec.Encode(state), SendMode.Reliable);
        }

        public void SendRefreshRequest()
        {
            if (_ended || LocalPlayerId == null) return;
            _transport.Send(PeerId.Host, PacketCodec.Encode(new RefreshRequest(LocalPlayerId.Value)), SendMode.Reliable);
        }

        public void Leave()
        {
            if (_ended) return;
            _ended = true;
            _transport.Send(PeerId.Host, PacketCodec.Encode(new Bye()), SendMode.Reliable);
        }

        private void SendHello()
        {
            var hello = new Hello(PacketCodec.ProtocolVersion, _config.ModVersion, _config.GameFingerprint,
                _config.HashToSend, _config.Name, _nonce, _config.TestMode);
            _transport.Send(PeerId.Host, PacketCodec.Encode(hello), SendMode.Reliable);
        }

        private void Handle(IMessage message)
        {
            if (_ended) return;
            if (LocalPlayerId == null && (message is Dropped || message is Bye)) return;
            _lastHeard = _now;
            if (_silent)
            {
                _silent = false;
                HostResumed?.Invoke();
            }

            switch (message)
            {
                case Welcome welcome:
                    LocalPlayerId = welcome.PlayerId;
                    if (welcome.HostWaitSeconds > 0) _hostWait = welcome.HostWaitSeconds;
                    break;
                case Dropped _:
                    _ended = true;
                    Dropped?.Invoke();
                    break;
                case Reject reject:
                    _ended = true;
                    Rejected?.Invoke(reject.Reason);
                    break;
                case PlayerJoined joined:
                    _departed.Remove(joined.PlayerId);
                    if (joined.PlayerId != LocalPlayerId) PlayerJoined?.Invoke(joined.PlayerId, joined.Name);
                    break;
                case PlayerLeft left:
                    _departed.Add(left.PlayerId);
                    _lastSequence.Remove(left.PlayerId);
                    PlayerLeft?.Invoke(left.PlayerId);
                    break;
                case PlayerState state:
                    if (state.PlayerId == LocalPlayerId || _departed.Contains(state.PlayerId)) return;
                    if (_lastSequence.TryGetValue(state.PlayerId, out var last) && state.Sequence <= last) return;
                    _lastSequence[state.PlayerId] = state.Sequence;
                    StateReceived?.Invoke(state);
                    break;
                case PlayerLook look:
                    if (look.PlayerId != LocalPlayerId && !_departed.Contains(look.PlayerId)) LookReceived?.Invoke(look);
                    break;
                case MonsterStates monsters:
                    if (_lastMonsterSequence.HasValue && monsters.Sequence <= _lastMonsterSequence.Value) return;
                    _lastMonsterSequence = monsters.Sequence;
                    MonstersReceived?.Invoke(monsters);
                    break;
                case GuardStates guards:
                    if (_lastGuardSequence.HasValue && guards.Sequence <= _lastGuardSequence.Value) return;
                    _lastGuardSequence = guards.Sequence;
                    GuardsReceived?.Invoke(guards);
                    break;
                case MonsterGone gone:
                    MonsterGoneReceived?.Invoke(gone);
                    break;
                case WorldSnapshot snapshot:
                    World.Set(snapshot);
                    WorldReceived?.Invoke(snapshot);
                    break;
                case WorldFlags flags:
                    if (flags.FromPlayer == LocalPlayerId) return;
                    World.AddFlags(flags.Flags);
                    FlagsReceived?.Invoke(flags);
                    break;
                case WorldFlagsReset reset:
                    if (reset.FromPlayer == LocalPlayerId) return;
                    World.RemoveFlags(reset.Flags);
                    FlagsResetReceived?.Invoke(reset);
                    break;
                case SequenceFired sequence:
                    if (sequence.FromPlayer != LocalPlayerId) SequenceReceived?.Invoke(sequence);
                    break;
                case SanctuaryState sanctuary:
                    World.SetSanctuary(sanctuary);
                    SanctuaryReceived?.Invoke(sanctuary);
                    break;
                case HostAbilities abilities:
                    AbilitiesReceived?.Invoke(abilities);
                    break;
                case Duel duel:
                    if (LocalPlayerId != null && (duel.Strike == null || duel.Strike.NetId == LocalPlayerId))
                        DuelReceived?.Invoke(duel);
                    break;
                case ShotVisual shot:
                    if (LocalPlayerId != null && shot.FromPlayer != LocalPlayerId) ShotReceived?.Invoke(shot);
                    break;
                case SaltBat bat:
                    if (bat.Recovered && bat.Player == LocalPlayerId) BatReceived?.Invoke(bat);
                    break;
                case PrayerCast prayer:
                    if (LocalPlayerId != null && prayer.FromPlayer != LocalPlayerId) PrayerReceived?.Invoke(prayer);
                    break;
                case ItemsTaken taken:
                    if (taken.FromPlayer != LocalPlayerId) ItemsTakenReceived?.Invoke(taken);
                    break;
                case FixedDrop drop:
                    FixedDropReceived?.Invoke(drop);
                    break;
                case KillShare kill:
                    KillShareReceived?.Invoke(kill);
                    break;
                case BossRescue rescue:
                    if (LocalPlayerId.HasValue && rescue.Ticket != 0) RescueReceived?.Invoke(rescue);
                    break;
                case BossFight fight:
                    BossFightReceived?.Invoke(fight);
                    break;
                case NpcTalk talk:
                    NpcTalkReceived?.Invoke(talk);
                    break;
                case Bye _:
                    EndWithHostLost();
                    break;
            }
        }

        private void EndWithHostLost()
        {
            _ended = true;
            HostLost?.Invoke();
        }
    }
}
