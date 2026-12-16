using System;
using System.Collections.Generic;
using System.Linq;
using ProjectTower.steam;
using SaltCoop.Core;
using SaltCoop.Core.Session;
using Steamworks;

namespace SaltCoop.Steam
{
    /// <summary>
    /// The rooms of Steam friends (phase 7A): a friend playing this game in a lobby may have a room open; the lobby's
    /// data says whether it is one of the mod's and which version. Asked for when the menu's join page opens and every
    /// few seconds while it shows. The callback object is made once and never disposed (see SteamLobby).
    /// </summary>
    internal static class SteamRooms
    {
        private const uint SaltAppId = 283640;
        private const string VersionKey = "saltcoop_version";

        private static Callback<LobbyDataUpdate_t> _data;
        private static readonly Dictionary<ulong, string> Asked = new Dictionary<ulong, string>();
        private static readonly Dictionary<ulong, FriendRoom> Rooms = new Dictionary<ulong, FriendRoom>();
        private static string _logged;

        public static FriendRoom[] Current => Rooms.Values.ToArray();

        public static ulong ReopenedRoom(ulong owner, ulong previous)
        {
            if (owner == 0) return previous;
            Refresh();
            foreach (var room in Rooms.Values)
            {
                if (room.Lobby == previous) continue;
                var original = SteamMatchmaking.GetLobbyData(new CSteamID(room.Lobby), SteamLobby.HostKey);
                if (RoomSearch.SameHost(owner, original)) return room.Lobby;
            }
            return previous;
        }

        public static void Refresh()
        {
            if (CoopRuntime.Options.Transport != TransportKind.Steam || !SteamServiceMgr.steamInitialized) return;
            try
            {
                if (_data == null) _data = Callback<LobbyDataUpdate_t>.Create(OnData);
                var seen = new HashSet<ulong>();
                var friends = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
                var playing = 0;
                for (var i = 0; i < friends; i++)
                {
                    var friend = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
                    if (!SteamFriends.GetFriendGamePlayed(friend, out var game) || game.m_gameID.AppID().m_AppId != SaltAppId) continue;
                    playing++;
                    var lobby = game.m_steamIDLobby;
                    if (!lobby.IsValid()) continue;
                    seen.Add(lobby.m_SteamID);
                    Asked[lobby.m_SteamID] = SteamFriends.GetFriendPersonaName(friend);
                    SteamMatchmaking.RequestLobbyData(lobby);
                }
                foreach (var gone in Rooms.Keys.Where(k => !seen.Contains(k)).ToArray()) Rooms.Remove(gone);
                foreach (var gone in Asked.Keys.Where(k => !seen.Contains(k)).ToArray()) Asked.Remove(gone);
                var line = friends + "/" + playing + "/" + seen.Count;
                if (line != _logged)
                {
                    _logged = line;
                    CoopRuntime.Log.Event("steam_rooms", new { friends, playing, inLobby = seen.Count });
                }
            }
            catch (Exception e)
            {
                CoopRuntime.Log.Event("steam_rooms_failed", new { description = ExceptionText.Describe(e) });
            }
        }

        private static void OnData(LobbyDataUpdate_t update)
        {
            var id = update.m_ulSteamIDLobby;
            if (!Asked.TryGetValue(id, out var name)) return;
            var version = update.m_bSuccess != 0 ? SteamMatchmaking.GetLobbyData(new CSteamID(id), VersionKey) : null;
            if (string.IsNullOrEmpty(version))
            {
                // Not one of the mod's rooms, or gone.
                Rooms.Remove(id);
                return;
            }
            if (!Rooms.TryGetValue(id, out var known) || known.Version != version || known.Name != name)
                CoopRuntime.Log.Event("steam_room_found", new { lobby = id.ToString(), version });
            Rooms[id] = new FriendRoom(id, name, version);
        }
    }
}
