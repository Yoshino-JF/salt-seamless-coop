using System;
using System.Collections.Generic;
using SaltCoop.Core.Transport;
using Steamworks;

namespace SaltCoop.Steam
{
    /// <summary>
    /// Steam P2P through the game's own Steamworks.NET. Callbacks are pumped by the game's SteamAPI.RunCallbacks each frame.
    /// A guest addresses the host as PeerId.Host; the host addresses each guest by its Steam ID. Session requests are only
    /// accepted from members of the room.
    /// </summary>
    internal sealed class SteamTransport : ITransport
    {
        private const int ReliableChannel = 0;
        private const int UnreliableChannel = 1;
        private const int MaxDatagram = 1200;

        private readonly CSteamID _hostId;
        private readonly bool _isHost;
        private readonly Func<CSteamID, bool> _isRoomMember;
        private readonly HashSet<ulong> _connectedLogged = new HashSet<ulong>();
        private readonly HashSet<ulong> _peers = new HashSet<ulong>();
        private readonly List<CSteamID> _waiting = new List<CSteamID>();
        private Callback<P2PSessionRequest_t> _sessionRequest;
        private Callback<P2PSessionConnectFail_t> _connectFail;
        private byte[] _buffer = new byte[4096];
        private double _nextStateCheck;

        private SteamTransport(bool isHost, CSteamID hostId, Func<CSteamID, bool> isRoomMember)
        {
            _isHost = isHost;
            _hostId = hostId;
            _isRoomMember = isRoomMember;
            SteamNetworking.AllowP2PPacketRelay(true);
            _sessionRequest = Callback<P2PSessionRequest_t>.Create(OnSessionRequest);
            _connectFail = Callback<P2PSessionConnectFail_t>.Create(OnConnectFail);
        }

        public static SteamTransport ForHost(Func<CSteamID, bool> isRoomMember) => new SteamTransport(true, CSteamID.Nil, isRoomMember);

        public static SteamTransport ForGuest(CSteamID host) => new SteamTransport(false, host, id => id == host);

        public void Send(PeerId peer, byte[] data, SendMode mode)
        {
            if (mode == SendMode.Unreliable && data.Length > MaxDatagram)
                throw new ArgumentException("Datagram too large: " + data.Length);

            var target = peer == PeerId.Host ? _hostId : new CSteamID(peer.Value);
            var type = mode == SendMode.Reliable ? EP2PSend.k_EP2PSendReliable : EP2PSend.k_EP2PSendUnreliableNoDelay;
            var channel = mode == SendMode.Reliable ? ReliableChannel : UnreliableChannel;
            _peers.Add(target.m_SteamID);
            SteamNetworking.SendP2PPacket(target, data, (uint)data.Length, type, channel);
        }

        public bool TryReceive(out PeerId peer, out byte[] data) =>
            TryRead(ReliableChannel, out peer, out data) || TryRead(UnreliableChannel, out peer, out data);

        public void Tick(double nowSeconds)
        {
            if (nowSeconds < _nextStateCheck) return;
            _nextStateCheck = nowSeconds + 1;
            RetryWaitingRequests();
            foreach (var id in _peers)
            {
                if (_connectedLogged.Contains(id)) continue;
                if (SteamNetworking.GetP2PSessionState(new CSteamID(id), out var state) && state.m_bConnectionActive != 0)
                {
                    _connectedLogged.Add(id);
                    CoopRuntime.Log.Event("steam_p2p_connected", new { peer = id.ToString(), usingRelay = state.m_bUsingRelay != 0 });
                }
            }
        }

        public void Disconnect(PeerId peer)
        {
            var target = peer == PeerId.Host ? _hostId : new CSteamID(peer.Value);
            _peers.Remove(target.m_SteamID);
            _connectedLogged.Remove(target.m_SteamID);
            SteamNetworking.CloseP2PSessionWithUser(target);
        }

        public void Dispose()
        {
            foreach (var id in _peers) SteamNetworking.CloseP2PSessionWithUser(new CSteamID(id));
            _peers.Clear();
            _sessionRequest?.Unregister();
            _connectFail?.Unregister();
            _sessionRequest = null;
            _connectFail = null;
        }

        private bool TryRead(int channel, out PeerId peer, out byte[] data)
        {
            peer = default(PeerId);
            data = null;
            while (SteamNetworking.IsP2PPacketAvailable(out var size, channel))
            {
                if (size > _buffer.Length) _buffer = new byte[size];
                if (!SteamNetworking.ReadP2PPacket(_buffer, (uint)_buffer.Length, out var read, out var from, channel)) return false;

                if (_isHost)
                {
                    peer = new PeerId(from.m_SteamID);
                    _peers.Add(from.m_SteamID);
                }
                else
                {
                    if (from != _hostId) continue;
                    peer = PeerId.Host;
                }

                data = new byte[read];
                Buffer.BlockCopy(_buffer, 0, data, 0, (int)read);
                return true;
            }
            return false;
        }

        private void OnSessionRequest(P2PSessionRequest_t request)
        {
            if (_isRoomMember(request.m_steamIDRemote))
            {
                SteamNetworking.AcceptP2PSessionWithUser(request.m_steamIDRemote);
                CoopRuntime.Log.Event("steam_p2p_accepted", new { peer = request.m_steamIDRemote.m_SteamID.ToString() });
            }
            else
            {
                // The room's member list can lag behind the first packet, so check again on later ticks.
                _waiting.Add(request.m_steamIDRemote);
                CoopRuntime.Log.Event("steam_p2p_waiting", new { peer = request.m_steamIDRemote.m_SteamID.ToString() });
            }
        }

        private void RetryWaitingRequests()
        {
            for (var i = _waiting.Count - 1; i >= 0; i--)
            {
                if (!_isRoomMember(_waiting[i])) continue;
                SteamNetworking.AcceptP2PSessionWithUser(_waiting[i]);
                CoopRuntime.Log.Event("steam_p2p_accepted", new { peer = _waiting[i].m_SteamID.ToString() });
                _waiting.RemoveAt(i);
            }
        }

        private void OnConnectFail(P2PSessionConnectFail_t failure)
        {
            CoopRuntime.Log.Event("steam_error", new { peer = failure.m_steamIDRemote.m_SteamID.ToString(), code = (int)failure.m_eP2PSessionError });
        }
    }
}
