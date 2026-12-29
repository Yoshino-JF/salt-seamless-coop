using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using ProjectTower;
using ProjectTower.gamestate;
using ProjectTower.steam;
using SaltCoop.Core;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.Session;
using SaltCoop.Core.Sync;
using SaltCoop.Core.Transport;
using SaltCoop.Core.World;
using SaltCoop.Game;
using SaltCoop.Steam;

namespace SaltCoop
{
    /// <summary>Process-wide mod state and the per-frame session loop. All of it runs on the game's main thread.</summary>
    internal static class CoopRuntime
    {
        private const double SendRate = 30;
        private const double RejoinDelaySeconds = 2;
        private const double ConnectRetrySeconds = 2;
        private const double SteamRetrySeconds = 5;
        private const double FrameStatsSeconds = 30;
        private const double LookResendSeconds = 5;
        private const double MonsterRate = 20;
        private const int GameStatePlaying = 1;

        public static DiagLog Log;
        public static ProfileStore Profile;
        public static LaunchOptions Options;

        /// <summary>The player's own settings (coop.ini in the profile's config folder).</summary>
        public static CoopConfig Config = new CoopConfig();
        public static string Fingerprint;
        public static PuppetManager Puppets;

        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static ITransport _transport;
        private static SteamLobby _lobby;
        private static bool _lobbyPending;
        private static double _searchDeadline;
        private static ulong _friendHost;
        private static HostSession _host;
        private static ClientSession _client;
        private static uint _sequence;
        private static readonly SendPacer Pacer = new SendPacer(SendRate);
        private static double _nextConnect;
        private static bool _worldReadyLogged;
        private static bool _stopped;
        private static string _title;
        private const int GameStateCredits = 4;
        private const double GuestSilentSeconds = 3;
        private static bool _hostInWorld;
        private static bool _smokePicked;
        private static double _smokePickFrom = -1;
        private static double _lastFrame = -1, _statsStart, _maxFrame;
        private static int _frames;
        private static uint _lookVersion;
        private static readonly SendPacer MonsterPacer = new SendPacer(MonsterRate);
        private static MonsterCapture _monsterCapture;
        private static MonsterReplicator _replicator;
        private static PlayerLook _lastLook;
        private static double _lastLookSent = double.NegativeInfinity;

        public static double Now => Clock.Elapsed.TotalSeconds;
        internal static double FrameTime { get; private set; }

        /// <summary>Guest: connected and accepted by the host.</summary>
        public static bool Welcomed => _client?.LocalPlayerId != null && !_stopped;

        public static bool InSession => _host != null || _client != null;

        public static bool IsHost => _host != null && !_stopped;

        public static MirrorManager Mirrors;

        public static MonsterCapture Capture => _monsterCapture;

        /// <summary>0 on the host, the guest's id once welcomed, otherwise NoPlayer.</summary>
        public static byte LocalPlayerId => _host != null ? (byte)0 : _client?.LocalPlayerId ?? MonsterState.NoPlayer;

        public static void OnFrame()
        {
            var now = FrameTime = Now;
            RecordFrame(now);
            // A guest only loads a save once it has the host's world, so that the save opens there.
            var welcomed = _client?.LocalPlayerId != null;
            // ...and not while the host's boss fight goes on (the menus are held the same way, BossFights.LoadPrefix).
            if (BossFights.HoldsLoad)
            {
                if (WorldEntry.Slot(Options.AutoloadSlot) != null) BossFights.LogHeld(-1);
            }
            else if (Options.Role != SessionRole.Join || HostWorld != null || (Options.SmokeNoWorld && welcomed) || SmokeWorld.LoadAlone)
                WorldEntry.UpdateAutoload(WorldEntry.Slot(Options.AutoloadSlot), now);
            if (Options.SmokeNewCharacter || NewCharacterJoin.SmokeAsked) NewCharacterJoin.SmokeUpdate(now, Options.Role != SessionRole.Join || (welcomed && HostWorld != null));
            if (Options.SmokePickSlot != null && !_smokePicked && welcomed && HostWorld != null)
            {
                if (_smokePickFrom < 0) _smokePickFrom = now;
                if (now - _smokePickFrom >= Options.SmokePickAfter)
                {
                    _smokePicked = true;
                    WorldEntry.RequestAutoload(Options.SmokePickSlot.Value);
                }
            }

            DevConsole.Update();
            NameTyping.Hook();
            CoopMenu.Update();
            if (Options.SmokeInput && Options.MenuMode) CoopMenu.PollSmoke();
            if (_stopped && Options.Role != SessionRole.Solo)
            {
                // Stopped for good (wrong password, another version, no room to open): why stays on the title screen,
                // and goes once a save is open.
                if (!WorldEntry.IsWorldReady && !string.IsNullOrEmpty(_title)) StatusOverlay.Hold("state", _title);
                else StatusOverlay.Release("state");
            }
            if (Options.Role == SessionRole.Solo || _stopped) return;
            if (Options.Transport == TransportKind.Steam && !SteamServiceMgr.steamInitialized) ExitSteamUnavailable();
            if (Puppets == null) Puppets = new PuppetManager();
            if (Mirrors == null) Mirrors = new MirrorManager();

            var ready = WorldEntry.IsWorldReady;
            if (ready && !_worldReadyLogged)
            {
                _worldReadyLogged = true;
                Log.Event("world_ready");
            }

            EnsureSession(now, ready);
            _host?.Tick(now);
            _client?.Tick(now);
            if (_client?.LocalPlayerId != null && !_welcomeLogged)
            {
                _welcomeLogged = true;
                Log.Event("session_welcomed", new { id = _client.LocalPlayerId.Value, world = HostWorld != null });
            }
            // "Choose a character" only once a save can be opened: with the host's world here (0.8.1 said it at the
            // welcome, over a menu that still held the saves shut).
            if (!ready && _client?.LocalPlayerId != null) SetTitle(HostWorld != null || Options.SmokeNoWorld ? "已连接房主，请选择角色" : "已找到房主，正在接收世界数据……");
            // Outside the world (title, menus) the session's state stands on the screen; in the world only passing notes do.
            if (!ready && Options.Role != SessionRole.Solo && !string.IsNullOrEmpty(_title)) StatusOverlay.Hold("state", _title);
            else StatusOverlay.Release("state");
            if (!ready && IsHost && !_stopped) BossFights.OnHostOutOfWorld();
            NewCharacterJoin.Update(now);
            Disconnects.Update(now);
            // Also out of the world: a talk cut short by leaving it frees its NPC.
            NpcTalks.Update(now);
            if (Options.SmokeInput && !ready) SmokeWorld.PollTitleRequests();
            Endings.Update();
            // The host left its world with the session open (back at its title, or into the credits after an ending):
            // the guests are told, as when it leaves the game.
            if (IsHost)
            {
                if (ready) _hostInWorld = true;
                else if (_hostInWorld)
                {
                    _hostInWorld = false;
                    Log.Event("host_left_world", new { credits = GameStateManager.gameState == GameStateCredits });
                    _host.Leave();
                    NpcTalks.ForgetStabbed();
                }
                if (ready && _host.AnyGuestSilent(now, GuestSilentSeconds)) StatusOverlay.Hold("guestwait", "有队友的连接中断了，等待中");
                else StatusOverlay.Release("guestwait");
            }
            if (_stopped || !ready) return;
            // A new character in its own new world for a moment, on its way into the host's: nothing is exchanged yet.
            if (NewCharacterJoin.Pending && !HomeWorld.Active) return;

            // A guest that opened a save without the host's world (a new character, or a save picked before the world
            // arrived) is in its own world: it must not exchange world progress with the host.
            if (_client != null && !HomeWorld.Active)
            {
                LeaveSession("新建角色或这个存档暂时不能加入房主，请回到标题画面选择已有存档", "joined_without_host_world");
                return;
            }

            Puppets.Update(now);
            if (_client != null)
            {
                WorldApply.UpdateEntry();
                SharedAbilities.UpdateGuest();
            }
            GuestSaves.Update(now);
            if (InSession) WorldSync.Update(now);
            if (InSession && WorldEntry.IsWorldReady)
            {
                SharedBats.Update(now);
                RemoteShots.Update(now);
            }
            if (_client != null) Mirrors.Update(now);
            if (_client != null) MonsterDebuffs.Update(now);
            if (_client != null) MonsterHolds.UpdateGuest(now);
            // Guests' blows kept through a hit window land before the boss fight softens this frame's blows, as the ones
            // that came in this frame do: after it, a boss's health went out unsoftened for a snapshot (2026-11-14).
            if (IsHost) HitBridge.UpdateDeferred(now);
            if (InSession) BossFights.Update();
            if (InSession) DuelPlay.Update();
            if (IsHost) PuppetGrabs.Update(now);
            if (IsHost) MonsterHolds.UpdateHost(now);
            if (Options.SmokeInput) SmokeDriver.Update(now);
            if (Options.SmokeInput) SmokeWorld.Update(now);
            SanctuaryDiagnostics.Update(now);
            ArenaDiagnostics.Update(now);
            if (InSession) GroundWatch.Update(now);
            if (InSession && DevConsole.Enabled)
            {
                DevSpawn.Update();
                if (Options.SmokeInput) DevSpawn.PollSmokeRequests();
            }
            if (IsHost)
            {
                ActiveAreaDiagnostics.Update(now);
                SharedAbilities.UpdateHost(now, false);
                WorldRefresh.Update();
                HitBridge.UpdateExecutions(now);
                SendMonsters(now);
            }
            SendLocalState(now);
        }

        private static bool _exited;

        /// <summary>
        /// The game is closing: the others are told, the link and the room are closed. Called before the game shuts
        /// Steam down (SteamServiceMgr.Close); after that Steam refuses every call, which up to 0.7.0 ended the game
        /// with an error (and the goodbye unsent). Whatever fails here must not stop the game from closing.
        /// </summary>
        public static void OnExit()
        {
            if (_exited) return;
            _exited = true;
            foreach (var step in new Action[] { () => _host?.Leave(), () => _client?.Leave(), () => _transport?.Tick(Now + 1), () => _transport?.Dispose(), () => _lobby?.Dispose() })
            {
                try { step(); }
                catch (Exception e) { Log.Event("exit_step_failed", new { description = ExceptionText.Describe(e) }); }
            }
            Log.Event("session_closed_on_exit");
        }

        /// <summary>SteamServiceMgr.Close prefix.</summary>
        public static void BeforeSteamCloses() => OnExit();

        private static ulong _joinLobby;
        private static string _roomHash;
        private static readonly Random Codes = new Random();

        /// <summary>Menu mode: the number of the room joined last, else the player's own room's (a player who only
        /// ever joined has the number typed in the old launcher there).</summary>
        public static string RememberedRoom =>
            PasswordStore.Load(Profile.ConfigDir, PasswordStore.LastJoinedFileName) ?? PasswordStore.Load(Profile.ConfigDir);

        /// <summary>
        /// Menu mode: the way to play picked in the title menu. Whatever room or link is open from an earlier pick is
        /// closed first. A host's room keeps its own number (made the first time); a guest goes to the room of this
        /// number, or straight into a friend's room (lobby).
        /// </summary>
        public static void ChooseMode(SessionRole role, string code = null, ulong lobby = 0)
        {
            EndForMenu();
            Options.Choose(role);
            _joinLobby = role == SessionRole.Join ? lobby : 0;
            _friendHost = 0;
            if (role == SessionRole.Host && Options.Transport == TransportKind.Steam)
                Options.UsePassword(PasswordStore.Load(Profile.ConfigDir) ?? RoomCode.New(Codes));
            if (role == SessionRole.Join && code != null) Options.UsePassword(code);
            Log.Event("mode_chosen", new { role = role.ToString(), byCode = code != null, friendRoom = lobby != 0 });
        }

        /// <summary>At the title: the session of an earlier pick ends, as when the game is left, and nothing of it stays.</summary>
        private static void EndForMenu()
        {
            // A save the session asked to open again (after it sent the player to the title) is not opened under
            // another way to play; and the last line of the old way does not stay on the title screen (review, 0.8.0).
            WorldEntry.ForgetAsked();
            NpcTalks.ForgetStabbed();
            _nextConnect = 0;
            _soloNote = null;
            SetTitle("");
            StatusOverlay.Release("state");
            if (_host == null && _client == null && _lobby == null && !_stopped) return;
            Log.Event("session_closed_for_menu", new { host = _host != null, guest = _client != null });
            try
            {
                _host?.Leave();
                _client?.Leave();
                _transport?.Tick(Now);
            }
            catch (Exception e)
            {
                Log.Event("cleanup_failed", new { description = ExceptionText.Describe(e) });
            }
            _host = null;
            CloseClient();
            _lobbyPending = false;
            _stopped = false;
            _hostInWorld = false;
            _nextConnect = 0;
            _soloNote = null;
            _roomHash = null;
            _monsterCapture = null;
            _replicator = null;
            Puppets?.Clear();
            Mirrors?.Clear();
            BossFights.Reset();
            PuppetGrabs.Reset();
            MonsterDebuffs.Reset();
            MonsterHolds.Reset();
            TeammateMarks.Reset();
            RemoteShots.Reset();
            DuelPlay.Reset();
            SharedBats.Reset();
            Disconnects.Unfreeze();
            SetTitle("");
            StatusOverlay.Release("state");
            StatusOverlay.Release("guestwait");
        }

        private static void EnsureSession(double now, bool ready)
        {
            if (InSession) return;
            if (_lobbyPending)
            {
                if (Options.Role != SessionRole.Join || now < _searchDeadline) return;
                // A missing Steam callback must not block every later attempt. Outside the callback here.
                Log.Event("steam_search_timeout");
                CloseClient();
                _lobbyPending = false;
                _nextConnect = now + SteamRetrySeconds;
                SetTitle("Steam 查找房间超时，正在重试");
                return;
            }

            if (Options.Role == SessionRole.Host)
            {
                // The host opens the room straight away so a guest gets "world not ready" rather than "no room".
                if (Options.Transport == TransportKind.Steam) StartSteamHost();
                else if (TryCreateLoopback(out var hostLink)) StartHost(hostLink);
                return;
            }

            // A guest joins from the title screen only: a save that is already open is the guest's own world.
            // (Not while a guest is on its way out of a session: it is still in the world for a moment, saving.)
            if (ready && !Disconnects.Leaving) SetTitle(_soloNote ?? "已在单人世界中，回到标题画面才能加入房主");
            // Test builds: a save opened alone on request stays alone (the loopback link's refused connections each
            // hold the game for seconds).
            if (SmokeWorld.LoadAlone) return;
            if (!Loader.loaded || GameStateManager.gameState == GameStatePlaying || now < _nextConnect) return;
            _nextConnect = now + ConnectRetrySeconds;
            if (Options.Transport == TransportKind.Steam)
            {
                // Still in the room after "wait" (see OnRejected): ask its host again, without a new search.
                if (_lobby != null && _roomOwner != null && _lobby.StillHostedBy(_roomOwner.Value))
                    StartClient(SteamTransport.ForGuest(_roomOwner.Value));
                else
                {
                    if (_roomOwner != null) CloseClient();
                    StartSteamGuest();
                }
            }
            else if (TryCreateLoopback(out var guestLink)) StartClient(guestLink);
        }

        private static void StartHost(ITransport transport)
        {
            _transport = Impair(transport);
            _host = new HostSession(_transport, NewConfig(), () => WorldEntry.IsWorldReady, WorldCapture.Snapshot);
            _host.BossFightGoingOn = () => BossFights.InFight;
            _host.PlayerJoined += (id, name) =>
            {
                Puppets.OnPlayerJoined(id, name);
                SharedAbilities.UpdateHost(Now, true);
            };
            _host.PlayerLeft += id =>
            {
                Puppets.OnPlayerLeft(id);
                SharedBats.Remove(id);
                BossFights.OnPlayerLeft(id);
            };
            _host.StateReceived += s => Puppets.OnState(s);
            _host.LookReceived += l => Puppets.OnLook(l);
            _host.HitReceived += HitBridge.ApplyOnHost;
            _host.ParryReceived += HitBridge.ApplyParryOnHost;
            _host.ExecutionReceived += HitBridge.OnExecution;
            if (DevConsole.Enabled) _host.SpawnRequested += DevSpawn.OnRequest;
            if (transport is SteamTransport)
                _host.InLobby = peer => _lobby == null || _lobby.IsMember(new Steamworks.CSteamID(peer.Value));
            _host.FlagsReceived += f => WorldSync.ApplyFlags(f.FromPlayer, f.Flags);
            _host.FlagsResetReceived += f => WorldSync.ApplyRemoteReset(f.FromPlayer, f.Flags);
            // (What eats at a monster is the host's to say: such a word from a guest is taken and dropped.)
            _host.SequenceReceived += q => { if (!NpcTalks.OnStabSequence(q) && !PuppetGrabs.OnSequence(q) && !MonsterDebuffs.OnSequence(q) && !MonsterHolds.OnSequence(q)) WorldSync.ApplySequence(q.Name); };
            _host.RefreshRequested += r => WorldRefresh.RefreshFor(r.PlayerId);
            _host.ItemsTakenReceived += SharedPickups.OnRemoteTake;
            _host.CanDuel = DuelPlay.Eligible;
            _host.DuelReceived += DuelPlay.Receive;
            _host.ShotReceived += RemoteShots.Receive;
            _host.BatReceived += SharedBats.Request;
            _host.PrayerReceived += SharedPrayers.Receive;
            _host.BossDeathReceived += d => BossFights.OnDeath(d.PlayerId);
            _host.RescueRequested += BossFights.OnRescueRequest;
            _host.MimicOpenedReceived += Mimics.OnOpened;
            SharedPickups.Begin();
            _host.SanctuaryReceived += (s, from) =>
            {
                // The host rules on it (design 5.7): a sanctuary the team holds is not rewritten; what the guest's view
                // lacked is kept. Everyone gets the outcome, which also puts the sender right.
                var current = WorldSync.CurrentSanctuary(s.Index);
                if (current == null) return;
                var merged = SaltCoop.Core.World.SanctuaryRules.Merge(current, s, out var accepted);
                if (!accepted) Log.Event("sanctuary_refused", new { from = (int)from, index = s.Index, creed = s.Creed, kept = merged.Creed });
                var changed = !merged.Equals(current);
                if (changed) WorldSync.ApplySanctuary(merged);
                if (changed || !accepted) _host.Broadcast(merged);
            };
            _monsterCapture = new MonsterCapture();
            _replicator = new MonsterReplicator();
            Log.Event("session_host_started", new { transport = Options.Transport.ToString() });
            SetTitle(Options.MenuMode && Options.Transport == TransportKind.Steam
                ? "正在主持房间，房间号 " + Options.Password + "，Steam 好友可以直接加入"
                : "房主，等待玩家加入");
        }

        private static void StartClient(ITransport transport)
        {
            _transport = Impair(transport);
            _client = new ClientSession(_transport, NewConfig());
            _client.PlayerJoined += (id, name) => Puppets.OnPlayerJoined(id, name);
            _client.PlayerLeft += id =>
            {
                Puppets.OnPlayerLeft(id);
                BossFights.OnPlayerLeft(id);
            };
            _client.StateReceived += s => Puppets.OnState(s);
            _client.LookReceived += l => Puppets.OnLook(l);
            _client.MonstersReceived += m => Mirrors.OnStates(m, Now);
            _client.GuardsReceived += g => SanctuaryGuards.OnStates(g, Now);
            if (Options.SmokeNoWorld) _client.WorldReceived += w => _client.World.Clear();
            // Welcomed without the host's world (lost on the way, or unreadable), the guest asks again until it has it.
            _client.AsksForWorld = !Options.SmokeNoWorld;
            _client.WorldAskedAgain += since => Log.Event("world_asked_again", new { since });
            _client.Undecodable += (type, length) => Log.Event("packet_undecodable", new { type, length });
            _client.MonsterGoneReceived += g => Mirrors.OnGone(g);
            _client.FlagsReceived += f => WorldSync.ApplyFlags(f.FromPlayer, f.Flags);
            _client.FlagsResetReceived += f => WorldSync.ApplyRemoteReset(f.FromPlayer, f.Flags);
            _client.SequenceReceived += q => { if (!Endings.OnSequence(q) && !Prologue.OnSequence(q) && !NpcTalks.OnStabSequence(q) && !PuppetGrabs.OnSequence(q) && !MonsterDebuffs.OnSequence(q) && !MonsterHolds.OnSequence(q)) WorldSync.ApplySequence(q.Name); };
            _client.SanctuaryReceived += s => WorldSync.ApplySanctuary(s);
            _client.AbilitiesReceived += SharedAbilities.OnReceived;
            _client.ItemsTakenReceived += SharedPickups.OnRemoteTake;
            _client.DuelReceived += DuelPlay.Receive;
            _client.ShotReceived += RemoteShots.Receive;
            _client.BatReceived += SharedBats.Recover;
            _client.PrayerReceived += SharedPrayers.Receive;
            _client.FixedDropReceived += SharedPickups.OnFixedDrop;
            _client.KillShareReceived += MirrorLoot.OnKillShare;
            _client.NpcTalkReceived += NpcTalks.OnNpcTalk;
            _client.BossFightReceived += BossFights.OnBossFight;
            _client.RescueReceived += BossFights.OnRescue;
            SharedPickups.Begin();
            _client.Rejected += OnRejected;
            _client.HostLost += OnHostLost;
            _client.HostSilent += seconds => Disconnects.Freeze();
            _client.HostResumed += Disconnects.Unfreeze;
            _client.Dropped += OnDropped;
            _client.ConnectFailed += OnConnectFailed;
            _client.Start();
            _soloNote = null;
            _welcomeLogged = false;
            Log.Event("session_client_started", new { transport = Options.Transport.ToString() });
            SetTitle("正在连接房主");
        }

        private static void StartSteamHost()
        {
            _lobbyPending = true;
            _lobby = new SteamLobby();
            SetTitle("正在创建 Steam 房间");
            _lobby.Host(Options.Password, SessionConfig.RoomVersion,
                () =>
                {
                    _lobbyPending = false;
                    SaltCoop.Core.Session.PasswordStore.Save(Profile.ConfigDir, Options.Password);
                    StartHost(SteamTransport.ForHost(_lobby.IsMember));
                },
                message =>
                {
                    _lobbyPending = false;
                    _stopped = true;
                    Log.Event("steam_error", new { message });
                    SetTitle(message);
                });
        }

        private static void StartSteamGuest()
        {
            _lobbyPending = true;
            _searchDeadline = Now + 35;
            // Every search uses the same lobby object (see SteamLobby).
            if (_lobby == null) _lobby = new SteamLobby();
            if (_joinLobby != 0)
            {
                // A friend's room picked in the menu: straight in, the room itself says what to show the host.
                SetTitle("正在进入好友的房间");
                var previous = _joinLobby;
                _joinLobby = SteamRooms.ReopenedRoom(_friendHost, previous);
                if (_joinLobby != previous) Log.Event("steam_friend_room_reopened");
                _lobby.JoinDirect(new Steamworks.CSteamID(_joinLobby), _friendHost,
                    (owner, hash) =>
                    {
                        _lobbyPending = false;
                        _roomOwner = owner;
                        _friendHost = owner.m_SteamID;
                        _roomHash = string.IsNullOrEmpty(hash) ? null : hash;
                        StartClient(SteamTransport.ForGuest(owner));
                    },
                    message =>
                    {
                        _lobbyPending = false;
                        _nextConnect = Now + SteamRetrySeconds;
                        Log.Event("steam_join_retry", new { message, direct = true });
                        SetTitle(message + "，可取消重选");
                    });
                return;
            }
            _roomHash = null;
            SetTitle("正在查找 Steam 房间");
            _lobby.Join(Options.Password, SessionConfig.RoomVersion,
                owner =>
                {
                    _lobbyPending = false;
                    _roomOwner = owner;
                    SaltCoop.Core.Session.PasswordStore.Save(Profile.ConfigDir, Options.Password,
                        Options.MenuMode ? PasswordStore.LastJoinedFileName : PasswordStore.FileName);
                    StartClient(SteamTransport.ForGuest(owner));
                },
                message =>
                {
                    // The host may simply not have opened the room yet, so keep looking. This runs inside the lobby's own
                    // Steam callback, so the lobby is kept for the next search, not disposed here.
                    _lobbyPending = false;
                    _nextConnect = Now + SteamRetrySeconds;
                    Log.Event("steam_join_retry", new { message });
                    SetTitle(message);
                });
        }

        private static bool TryCreateLoopback(out ITransport transport)
        {
            transport = null;
            try
            {
                transport = CreateLoopback();
                return true;
            }
            catch (TransportException e)
            {
                Log.Event("transport_failed", new { message = e.Message });
                SetTitle(e.Message);
                if (Options.Role == SessionRole.Host) _stopped = true;
                return false;
            }
        }

        private static ITransport CreateLoopback()
        {
            if (Options.Role == SessionRole.Host) return LoopbackTransport.Listen(Options.Port);
            var parts = Options.JoinAddress.Split(':');
            var port = parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : Options.Port;
            return LoopbackTransport.Connect(parts[0], port);
        }

        private static ITransport Impair(ITransport t)
        {
            // Test builds: a link the smoke scripts can cut for a while.
            if (Options.SmokeInput) t = SmokeLink = new BlackoutTransport(t);
            if (Options.DelayMs <= 0 && Options.JitterMs <= 0 && Options.LossRate <= 0) return t;
            return new ImpairedTransport(t, Options.DelayMs, Options.JitterMs, Options.LossRate, Environment.TickCount);
        }

        /// <summary>Test builds: the current link, which can be made dead for some seconds.</summary>
        internal static void SmokeNetwork(int delay, int jitter, int loss)
        {
            if (Options.SmokeInput && _transport is ImpairedTransport link)
                link.Configure(delay, jitter, loss / 100.0);
        }

        public static BlackoutTransport SmokeLink { get; private set; }

        private static SessionConfig NewConfig() => new SessionConfig
        {
            ModVersion = ModInfo.Version,
            GameFingerprint = Fingerprint,
            Password = Options.Password,
            PasswordHash = Options.Role == SessionRole.Join ? _roomHash : null,
            Name = SteamServiceMgr.name ?? Options.Profile,
            TestMode = SaltCoop.Core.Dev.DevProfiles.IsTestProfile(Options.Profile),
            // A launcher's --wait-seconds, where one is given; else the player's settings file.
            HostTimeoutSeconds = Options.WaitSecondsGiven ? Options.WaitSeconds : Config.HostWaitSeconds,
        };

        private static void ExitSteamUnavailable()
        {
            Log.Event("steam_unavailable");
Notify.Error("Steam 没有准备好，请先启动 Steam 并登录拥有《盐与避难所》的账号");
            Environment.Exit(ExitCodes.SteamUnavailable);
        }

        /// <summary>This guest's running world is the host's (its own world is set aside), online or not.</summary>
        public static bool InHostWorld => Options.Role == SessionRole.Join && HomeWorld.Active;

        /// <summary>This guest is in the host's world and still connected: world changes go both ways.</summary>
        public static bool GuestOnline => InHostWorld && _client != null && !_stopped;

        /// <summary>Guest: the host's world as last heard, or null outside a session.</summary>
        public static WorldSnapshot HostWorld => _stopped ? null : _client?.World.Current;

        private static string _soloNote;
        private static bool _welcomeLogged;

        /// <summary>Guest: leave the host and play this save alone; back at the title screen it can join again.</summary>
        public static void LeaveSession(string reason, string eventName)
        {
            if (_client == null) return;
            Log.Event(eventName);
            _client.Leave();
            _transport?.Tick(Now);
            CloseClient();
            Puppets.Clear();
            Mirrors.Clear();
            BossFights.Reset();
            PuppetGrabs.Reset();
            MonsterDebuffs.Reset();
            MonsterHolds.Reset();
            TeammateMarks.Reset();
            RemoteShots.Reset();
            DuelPlay.Reset();
            SharedBats.Reset();
            _soloNote = reason;
            SetTitle(reason);
            // The save is open by now (in the guest's own world), where the title's line is not drawn: a passing note.
            StatusOverlay.Notice(reason, 10);
        }

        /// <summary>Host: sends reliably to every guest.</summary>
        public static void Broadcast(IMessage message)
        {
            if (!_stopped) _host?.Broadcast(message);
        }

        public static void SendWorldFlags(string[] flags)
        {
            if (_stopped) return;
            if (_host != null) _host.Broadcast(new WorldFlags(0, flags));
            else _client?.SendFlags(flags);
        }

        /// <summary>Guest: its player died in the boss fight.</summary>
        /// <summary>Guest: its player opened a mimic's mirror.</summary>
        /// <summary>Host: the host itself talks with this NPC now (-1: with none). False: a guest has it.</summary>
        public static bool SetHostTalk(short dialog) => _host == null || _host.SetHostTalk(dialog);

        public static byte? HostTalkHolder(short dialog) => _host?.Talks.HolderOf(dialog);

        public static void SendNpcTalk(short dialog)
        {
            if (!_stopped) _client?.SendNpcTalk(dialog);
        }

        public static void SendMimicOpened(ushort netId)
        {
            if (!_stopped) _client?.SendMimicOpened(netId);
        }

        public static void RequestRescue(BossRescue request)
        {
            if (_stopped) return;
            if (IsHost) BossFights.OnRescueRequest(request);
            else _client?.SendRescue(request);
        }

        public static void SendBossDeath()
        {
            if (!_stopped) _client?.SendBossDeath();
        }

        internal static void SendDuel(Duel duel)
        {
            if (_stopped) return;
            if (_host != null) _host.RouteDuel(duel);
            else _client?.SendDuel(duel);
        }

        internal static void SendShot(ShotVisual shot)
        {
            if (_stopped || !shot.Valid) return;
            if (_host != null) _host.SendVisual(shot);
            else _client?.SendVisual(shot);
        }

        internal static void SendBat(SaltBat bat) => _client?.SendBat(bat);

        public static void SendPrayer(PrayerCast prayer)
        {
            if (_stopped || !prayer.Valid || prayer.FromPlayer != LocalPlayerId) return;
            if (_host != null) _host.Broadcast(prayer);
            else _client?.SendPrayer(prayer);
        }

        /// <summary>The local player took a fixed item: everyone else gets the same (design 5.6).</summary>
        public static void SendItemsTaken(string flag, string[] items)
        {
            if (_stopped) return;
            if (_host != null) _host.Broadcast(new ItemsTaken(0, flag, items));
            else _client?.SendItemsTaken(flag, items);
        }

        /// <summary>Test builds: world flags taken back on this machine, for everyone else.</summary>
        public static void SendWorldFlagsReset(string[] flags)
        {
            if (_stopped) return;
            if (_host != null) _host.Broadcast(new WorldFlagsReset(0, flags));
            else _client?.SendFlagsReset(flags);
        }

        public static void SendSequence(string name)
        {
            if (_stopped) return;
            if (_host != null) _host.Broadcast(new SequenceFired(0, name));
            else _client?.SendSequence(name);
        }

        public static void SendSanctuary(SanctuaryState state)
        {
            if (_stopped) return;
            if (_host != null) _host.Broadcast(state);
            else _client?.SendSanctuary(state);
        }

        public static void SendRefreshRequest() => _client?.SendRefreshRequest();

        public static void SendHit(HitReport hit) => _client?.SendHit(hit);

        public static void SendParry(ParryReport parry) => _client?.SendParry(parry);

        public static void SendExecution(ExecutionReport execution) => _client?.SendExecution(execution);

        public static void SendSpawnRequest(SpawnRequest request) => _client?.SendSpawnRequest(request);

        /// <summary>Host: each guest gets the monsters near it, 20 times a second.</summary>
        private static void SendMonsters(double now)
        {
            if (!MonsterPacer.IsDue(now)) return;
            var states = _monsterCapture.Capture(_replicator);
            var clients = new Dictionary<byte, (float x, float y)>();
            foreach (var (id, c) in Puppets.LiveCharactersById) clients[id] = (c.loc.X, c.loc.Y);
            foreach (var (player, message) in _replicator.Update(states, clients, BossFights.ActiveBossIds))
                _host.SendTo(player, message, message is MonsterStates ? SendMode.Unreliable : SendMode.Reliable);
            // The sanctuary's own NPCs fighting those monsters: each guest's copy of them plays these poses.
            var guards = SanctuaryGuards.Capture(now, _monsterCapture);
            if (guards != null)
            {
                foreach (var id in clients.Keys) _host.SendTo(id, guards, SendMode.Unreliable);
            }
        }

        private static void SendLocalState(double now)
        {
            byte? id = _host != null ? (byte?)0 : _client?.LocalPlayerId;
            if (id == null || (!Pacer.IsDue(now) && !DuelPlay.Urgent)) return;
            var state = LocalStateCapture.Capture(id.Value, ++_sequence);
            if (state == null) return;
            DuelPlay.Record(state, now);
            if (_host != null) _host.SendLocalState(state);
            else _client.SendLocalState(state);
            SetTitle(_host != null ? "房主，联机中" : "已加入房主世界");
            SendLocalLook(id.Value, now);
        }

        /// <summary>Sends the local look when it changes, and again every few seconds in case a reliable send was lost on a restart.</summary>
        private static void SendLocalLook(byte id, double now)
        {
            var look = LookCapture.Capture(id, _lookVersion + 1);
            if (look == null) return;
            var changed = !look.SameLookAs(_lastLook);
            if (!changed && now - _lastLookSent < LookResendSeconds) return;
            _lookVersion++;
            _lastLook = look;
            _lastLookSent = now;
            if (_host != null) _host.SendLocalLook(look);
            else _client.SendLocalLook(look);
            if (changed)
            {
                Log.Event("look_sent", new
                {
                    version = look.Version,
                    appearance = look.Appearance,
                    armor = look.Armor,
                    loadout = look.LoadoutIdx,
                    categories = look.LoadoutCategory,
                    active = look.ActiveLoadout,
                    twoHanded = look.TwoHanded,
                });
            }
        }

        private static void OnRejected(RejectReason reason)
        {
            Log.Event("session_rejected", new { reason = reason.ToString() });
            var mismatch = reason == RejectReason.ProtocolMismatch || reason == RejectReason.ModVersionMismatch;
            SetTitle(RejectText.ToChinese(reason) + (mismatch ? "（本机 " + SessionConfig.RoomVersion + "）" : ""));
            // Not ready yet, or in a boss fight: it keeps asking, and stays in the Steam room meanwhile. Leaving the
            // room and searching for it again every two seconds, for as long as a boss fight lasts, was needless; and
            // with host and guest on one Steam account (the tests) the guest's leaving closed the host's room.
            var waits = reason == RejectReason.RoomFull || reason == RejectReason.WorldNotReady || reason == RejectReason.BossFightInProgress;
            CloseClient(waits);
            if (waits) _nextConnect = Now + RejoinDelaySeconds;
            else _stopped = true;
        }

        private static void OnConnectFailed()
        {
            Log.Event("connect_failed");
            SetTitle("连接不上房主，正在重试");
            CloseClient();
            Puppets.Clear();
            Mirrors.Clear();
            BossFights.Reset();
            PuppetGrabs.Reset();
            MonsterDebuffs.Reset();
            MonsterHolds.Reset();
            TeammateMarks.Reset();
            RemoteShots.Reset();
            DuelPlay.Reset();
            SharedBats.Reset();
            _nextConnect = Now + RejoinDelaySeconds;
        }

        /// <summary>A co-op failure ends the session but leaves the game itself running, and keeps the cause for the report.</summary>
        public static void OnFrameFailed(string description)
        {
            Log.Event("frame_exception", new { description });
            // The guests are not left waiting for a host that has stopped.
            try { _host?.Leave(); _transport?.Tick(Now); }
            catch (Exception) { }
            _stopped = true;
            try
            {
                // A world held for a silent host is let go: nothing would wake it again.
                Disconnects.Unfreeze();
                HitBridge.EndAll("session_stopped");
                Mirrors?.Clear();
            }
            catch (Exception e)
            {
                Log.Event("cleanup_failed", new { description = ExceptionText.Describe(e) });
            }
            SetTitle("联机已出错并停止，请把日志反馈给作者");
            StatusOverlay.Notice("联机已出错并停止，请把日志反馈给作者", 10);
        }

        private static void OnHostLost()
        {
            Log.Event("host_lost");
            EndClientSession(Endings.Shared ? Endings.HostFinished : "房主已离开，正在重新查找房间");
        }

        /// <summary>The host let this guest go while it was silent (frozen, or cut off), and has said so.</summary>
        private static void OnDropped()
        {
            Log.Event("dropped");
            EndClientSession("连接中断了一会儿，正在重新加入");
        }

        /// <summary>
        /// The session ended under this guest. Nothing is stopped for good: the guest saves, goes back to the title and
        /// looks for the room again there (EnsureSession), as when it was first started.
        /// </summary>
        private static void EndClientSession(string notice)
        {
            SetTitle(notice);
            CloseClient();
            Puppets.Clear();
            Mirrors.Clear();
            BossFights.Reset();
            PuppetGrabs.Reset();
            MonsterDebuffs.Reset();
            MonsterHolds.Reset();
            TeammateMarks.Reset();
            RemoteShots.Reset();
            DuelPlay.Reset();
            SharedBats.Reset();
            _nextConnect = Now + RejoinDelaySeconds;
            Disconnects.Leave(notice);
        }

        private static Steamworks.CSteamID? _roomOwner;

        /// <param name="keepRoom">The guest stays in the Steam room it found (it will ask the same host again).</param>
        private static void CloseClient(bool keepRoom = false)
        {
            SharedAbilities.Clear();
            NpcTalks.Reset();
            _client = null;
            _transport?.Dispose();
            _transport = null;
            if (keepRoom) return;
            _lobby?.Dispose();
            _lobby = null;
            _roomOwner = null;
        }

        private static string _devHint;

        /// <summary>The test tools' current hint, also drawn on screen in test profiles.</summary>
        public static string DevHint => _devHint;

        /// <summary>A short status for the player, shown in the window title as the session's own are.</summary>
        /// <summary>A passing note to the player: on the screen for a few seconds, and in the log.</summary>
        public static void SetStatus(string status)
        {
            StatusOverlay.Notice(status);
            Log.Event("status", new { status });
        }

        private static void SetTitle(string status)
        {
            if (status == _title) return;
            _title = status;
            ShowTitle();
            Log.Event("status", new { status });
        }

        /// <summary>Test builds: a short note after the status in the window title (the selected spawn kind, the test field).</summary>
        public static void SetDevHint(string hint)
        {
            _devHint = hint;
            ShowTitle();
        }

        private static void ShowTitle()
        {
            var game = Game1.game;
            if (game != null) game.Window.Title = "盐与避难所 无缝联机 - " + _title + (string.IsNullOrEmpty(_devHint) ? "" : " | " + _devHint);
        }

        private static void RecordFrame(double now)
        {
            if (_lastFrame >= 0)
            {
                _maxFrame = Math.Max(_maxFrame, now - _lastFrame);
                _frames++;
            }
            _lastFrame = now;
            if (now - _statsStart < FrameStatsSeconds) return;

            Log.Event("frame_stats", new
            {
                avgMs = _frames > 0 ? Math.Round((now - _statsStart) * 1000 / _frames, 2) : 0,
                maxMs = Math.Round(_maxFrame * 1000, 1),
                frames = _frames,
                puppets = Puppets?.Count ?? 0,
            });
            _statsStart = now;
            _maxFrame = 0;
            _frames = 0;
        }
    }

    internal static class ModInfo
    {
        public const string Version = SessionConfig.CurrentVersion;
    }
}
