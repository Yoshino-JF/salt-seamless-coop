using System;
using SaltCoop.Core.Session;
using Steamworks;

namespace SaltCoop.Steam
{
    /// <summary>
    /// A room is a public Steam lobby that can only be found by searching for the exact password hash and mod version, so
    /// strangers do not see it and no friend invitation is required.
    /// </summary>
    /// <remarks>
    /// The game's Steamworks.NET 7 call results own native memory registered with steam_api. Each one is made once and
    /// reused for every search: up to 0.3.8 the guest cancelled the search's call result from inside its own callback and made new ones for
    /// the next search, and the guest crashed on its second search with a native heap corruption. So a lobby is never
    /// disposed from inside one of its callbacks; a guest keeps the same lobby object while it keeps looking.
    /// </remarks>
    internal sealed class SteamLobby : IDisposable
    {
        private const string VersionKey = "saltcoop_version";
        internal const string HostKey = "saltcoop_host";
        private const string PasswordKey = "saltcoop_password";
        private const int MaxMembers = 8; // Leave handshake headroom. HostSession still caps gameplay at four.

        private readonly CallResult<LobbyCreated_t> _created;
        private readonly CallResult<LobbyMatchList_t> _matches;
        private readonly CallResult<LobbyEnter_t> _entered;
        private string _version;
        private string _password;
        private Action _ready;
        private Action<CSteamID> _found;
        private Action<CSteamID, string> _foundDirect;
        private readonly SaltCoop.Core.Session.RoomSearch _search = new SaltCoop.Core.Session.RoomSearch();
        private Action<string> _failed;
        private CSteamID _entering = CSteamID.Nil;
        private CSteamID _lobby = CSteamID.Nil;
        private ulong _expectedOwner;
        public bool StillHostedBy(CSteamID owner) => _lobby != CSteamID.Nil
            && SteamMatchmaking.GetLobbyOwner(_lobby) == owner && IsMember(owner);

        public SteamLobby()
        {
            _created = CallResult<LobbyCreated_t>.Create(OnCreated);
            _matches = CallResult<LobbyMatchList_t>.Create(OnMatches);
            _entered = CallResult<LobbyEnter_t>.Create(OnEntered);
        }

        public bool IsMember(CSteamID user)
        {
            if (_lobby == CSteamID.Nil) return false;
            var count = SteamMatchmaking.GetNumLobbyMembers(_lobby);
            for (var i = 0; i < count; i++)
            {
                if (SteamMatchmaking.GetLobbyMemberByIndex(_lobby, i) == user) return true;
            }
            return false;
        }

        public void Host(string password, string version, Action ready, Action<string> failed)
        {
            _version = version;
            _password = password;
            _ready = ready;
            _failed = failed;
            _creating = true;
            _created.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePublic, MaxMembers));
        }

        /// <summary>Searches for the room once; call again (on the same object) to search again after a failure.</summary>
        public void Join(string password, string version, Action<CSteamID> found, Action<string> failed)
        {
            _expectedOwner = 0;
            _version = version;
            _found = found;
            _foundDirect = null;
            _failed = failed;
            // After a search that found nothing, one for the number alone: a room of another version is told apart
            // from no room (RoomSearch). Each search is a new request on the same call result, never from its callback.
            if (!_search.AnyVersion) SteamMatchmaking.AddRequestLobbyListStringFilter(VersionKey, version, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListStringFilter(PasswordKey, SessionConfig.HashPassword(password), ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
            _matches.Set(SteamMatchmaking.RequestLobbyList());
        }

        /// <summary>
        /// Enters a friend's room found in the friends list (phase 7A): no number is typed, the room's own password
        /// hash is read from the room once inside. Call again (on the same object) to try again after a failure.
        /// </summary>
        public void JoinDirect(CSteamID lobby, ulong expectedOwner, Action<CSteamID, string> found, Action<string> failed)
        {
            _expectedOwner = expectedOwner;
            _version = SessionConfig.RoomVersion;
            _found = null;
            _foundDirect = found;
            _failed = failed;
            _entering = lobby;
            _entered.Set(SteamMatchmaking.JoinLobby(lobby));
        }

        private bool _creating, _abandoned;

        private void OnCreated(LobbyCreated_t result, bool ioFailure)
        {
            _creating = false;
            if (_abandoned)
            {
                // The player picked another way to play while Steam was still making the room: it is left at once,
                // or this machine would sit in a room without data until the game closes (review, 0.8.0).
                if (!ioFailure && result.m_eResult == EResult.k_EResultOK) SteamMatchmaking.LeaveLobby(new CSteamID(result.m_ulSteamIDLobby));
                return;
            }
            if (ioFailure || result.m_eResult != EResult.k_EResultOK)
            {
                _failed("无法创建 Steam 房间（错误 " + result.m_eResult + "）");
                return;
            }
            _lobby = new CSteamID(result.m_ulSteamIDLobby);
            SteamMatchmaking.SetLobbyData(_lobby, HostKey, SteamMatchmaking.GetLobbyOwner(_lobby).m_SteamID.ToString());
            SteamMatchmaking.SetLobbyData(_lobby, VersionKey, _version);
            SteamMatchmaking.SetLobbyData(_lobby, PasswordKey, SessionConfig.HashPassword(_password));
            CoopRuntime.Log.Event("steam_lobby_created", new { lobby = _lobby.m_SteamID.ToString() });
            _ready();
        }

        private void OnMatches(LobbyMatchList_t list, bool ioFailure)
        {
            if (ioFailure)
            {
                _failed("查找 Steam 房间失败");
                return;
            }
            if (list.m_nLobbiesMatching == 0)
            {
                _failed(_search.NothingFound(_version));
                return;
            }
            var first = SteamMatchmaking.GetLobbyByIndex(0);
            // A stale room with the same number can otherwise win every search.
            for (var i = 0; i < list.m_nLobbiesMatching; i++)
            {
                var candidate = SteamMatchmaking.GetLobbyByIndex(i);
                if (SteamMatchmaking.GetLobbyData(candidate, VersionKey) != _version) continue;
                var host = SteamMatchmaking.GetLobbyData(candidate, HostKey);
                if (!ulong.TryParse(host, out var id) || id == 0) continue;
                if (_staleLobby == candidate) continue;
                first = candidate;
                break;
            }
            var refused = _search.Found(SteamMatchmaking.GetLobbyData(first, VersionKey), _version, out var enter);
            if (!enter)
            {
                CoopRuntime.Log.Event("steam_room_other_version", new { lobby = first.m_SteamID.ToString(), room = SteamMatchmaking.GetLobbyData(first, VersionKey), local = _version });
                _failed(refused);
                return;
            }
            _entering = first;
            _entered.Set(SteamMatchmaking.JoinLobby(_entering));
        }

        private CSteamID _staleLobby = CSteamID.Nil;

        private void OnEntered(LobbyEnter_t entered, bool ioFailure)
        {
            // 1 is k_EChatRoomEnterResponseSuccess.
            if (ioFailure || entered.m_EChatRoomEnterResponse != 1)
            {
                _failed("无法加入 Steam 房间，房间可能已满或已关闭");
                return;
            }
            _lobby = new CSteamID(entered.m_ulSteamIDLobby);
            var owner = SteamMatchmaking.GetLobbyOwner(_lobby);
            var refused = _search.Found(SteamMatchmaking.GetLobbyData(_lobby, VersionKey), _version, out var compatible);
            if (_lobby != _entering || !compatible || !RoomSearch.SameHost(owner.m_SteamID,
                SteamMatchmaking.GetLobbyData(_lobby, HostKey), _expectedOwner))
            {
                _staleLobby = _lobby;
                SteamMatchmaking.LeaveLobby(_lobby);
                _lobby = CSteamID.Nil;
                _failed(refused ?? "原房主已离开，正在重新查找房间");
                return;
            }
            CoopRuntime.Log.Event("steam_lobby_joined", new { lobby = _lobby.m_SteamID.ToString(), owner = owner.m_SteamID.ToString(), direct = _foundDirect != null });
            if (_foundDirect != null) _foundDirect(owner, SteamMatchmaking.GetLobbyData(_lobby, PasswordKey));
            else _found(owner);
        }

        /// <summary>Leaves the room. Never call this from inside one of the lobby's own callbacks (see the class remarks).</summary>
        public void Dispose()
        {
            if (_lobby != CSteamID.Nil) SteamMatchmaking.LeaveLobby(_lobby);
            _lobby = CSteamID.Nil;
            // A room still being made is let come, to be left then (OnCreated): cancelled, it would stay unknown here.
            if (_creating) _abandoned = true;
            else _created.Cancel();
            _matches.Cancel();
            _entered.Cancel();
        }
    }
}
