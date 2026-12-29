using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.map;
using ProjectTower.map.triggers;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// Boss fights across machines (design 5.4). The host is the only referee: when anyone, the host or a guest, stands in
    /// an active boss arena, the fight starts and every machine pulls its own player to where that player stands. From there
    /// the game's own code runs on each machine: the arena locks its players in, the intro plays, the boss bar shows. A guest
    /// has no boss of its own to fill its arena (it only has the host boss's mirror), so while the host says the fight is on,
    /// the guest's arena counts that mirror as its boss.
    /// </summary>
    internal static class BossFights
    {
        private static readonly AccessTools.FieldRef<Arena, Vector2> ArenaLoc = AccessTools.FieldRefAccess<Arena, Vector2>("loc");
        private static readonly AccessTools.FieldRef<Arena, int> ArenaId = AccessTools.FieldRefAccess<Arena, int>("ID");
        private static readonly MethodInfo Vanquish = AccessTools.Method(typeof(GameStateManager), "Vanquish");

        // Host.
        private static readonly BossFightState State = new BossFightState();
        // Every boss of the fight's arena still standing, with its health a frame ago (the softening works from it), and
        // the bosses the guests have heard of.
        private static readonly Dictionary<Character, float> _bosses = new Dictionary<Character, float>();
        private static readonly HashSet<ushort> _announced = new HashSet<ushort>();
        // The parts a boss's health is made of (the torture tree's tortured), with their health a frame ago.
        private static readonly Dictionary<Character, float> _parts = new Dictionary<Character, float>();
        private static float _toughness = 1f;
        private static BossFight _start;
        // After a fight is lost no new one starts for a while: the dead still lie in the arena until the game respawns
        // them at a sanctuary (its death screen runs about 8 s), and a teammate's last report before dying can still show
        // them alive there, which would start a new fight among the dead.
        private const double RetryAfterWipeSeconds = 12;
        private static double _noStartUntil = -1;

        // Each machine: its own player died in the fight and waits, watching a living teammate, for the outcome.
        private const float HoldDeathScreen = 4f;
        private static bool _localDead;
        private static bool _readySent;
        private static readonly Dictionary<byte, uint> RescueTickets = new Dictionary<byte, uint>();

        public static bool CanRescue => InFight && _inFight && !_localDead && RescueTickets.Count != 0;

        public static void CastRescue()
        {
            if (!CanRescue) return;
            var first = RescueTickets.OrderBy(t => t.Value).First();
            CoopRuntime.RequestRescue(new BossRescue(first.Key, CoopRuntime.LocalPlayerId, first.Value));
        }

        public static void OnRescueRequest(BossRescue request)
        {
            if (!CoopRuntime.IsHost || !State.TryRescue(request, out var result)) return;
            CoopRuntime.Broadcast(result);
            OnRescue(result);
        }

        public static void OnRescue(BossRescue result)
        {
            if (!InFight || result.Ticket == 0) return;
            if (result.Waiting)
            {
                RescueTickets[result.Target] = result.Ticket;
                CoopRuntime.Log.Event("boss_rescue_ready", new { target = result.Target, ticket = result.Ticket });
                return;
            }
            if (!RescueTickets.TryGetValue(result.Target, out var ticket) || ticket != result.Ticket) return;
            RescueTickets.Remove(result.Target);
            CoopRuntime.Log.Event("boss_rescue", new { target = result.Target, caster = result.Caster, ticket });
            if (result.Target != CoopRuntime.LocalPlayerId || !_localDead || !WorldEntry.IsWorldReady) return;
            Revive(_start.Arena, result.Caster);
        }
        private static int _goldAtDeath;
        // What this death took, as the game's SetSaltTaker did it (a second or so into dying): the salt carried, a tenth of
        // the gold, and the salt still owed from an earlier death, which it overwrote (with who held it, or its statue).
        // A win gives back exactly that; salt that came in since (a kill's salt arriving late, a teammate's kills while
        // lying dead) stays (2026-11-14).
        private static bool _deathTook;
        private static int _saltTaken, _goldTaken, _owedBefore;
        private static Vector2 _ownerBefore;
        private static bool _statueBefore;
        // Whether the local player was alive when the fight began here: one already dying then is not in it, and the game
        // respawns them as ever.
        private static bool _fightSeen, _inFight, _heardInWorld;

        private static double _holdLogged = -10;

        /// <summary>
        /// Guest at the title screen while the host's boss fight goes on: no save is opened and no new game started until
        /// it ends (design 5.1). True when the load must wait.
        /// </summary>
        public static bool HoldsLoad
        {
            get
            {
                if (CoopRuntime.Options.Role != SaltCoop.Core.SessionRole.Join || !CoopRuntime.Welcomed || _guestArena < 0 || WorldEntry.IsWorldReady)
                {
                    StatusOverlay.Release("bosswait");
                    return false;
                }
                StatusOverlay.Hold("bosswait", "房主正在打 Boss，打完后才能进入");
                return true;
            }
        }

        /// <summary>MenuMgr.DoSpecialTrans prefix: 0 starts a new game, 1 opens a save.</summary>
        public static bool LoadPrefix(int level)
        {
            if ((level != 0 && level != 1) || !HoldsLoad) return true;
            LogHeld(level);
            return false;
        }

        /// <summary>A load was held back (by the menus, or the mod's own opening of a save: level -1); logged now and then.</summary>
        public static void LogHeld(int level)
        {
            if (CoopRuntime.Now - _holdLogged <= 5) return;
            _holdLogged = CoopRuntime.Now;
            CoopRuntime.Log.Event("load_held", new { reason = "boss_fight", level });
        }
        private static readonly AccessTools.FieldRef<ProjectTower.director.CamMgr, ProjectTower.player.Player> CamPlayer =
            AccessTools.FieldRefAccess<ProjectTower.director.CamMgr, ProjectTower.player.Player>("player");
        internal static ISet<ushort> ActiveBossIds => State.IsFighting ? _announced : null;

        private static readonly Dictionary<Character, (int attacker, double until)> Threat =
            new Dictionary<Character, (int, double)>();

        internal static Character ChooseTarget(Character boss)
        {
            if (!CoopRuntime.IsHost || !State.IsFighting || !boss.boss || boss.grabbing >= 0 || !_bosses.ContainsKey(boss)) return null;
            Threat.TryGetValue(boss, out var hit);
            Character best = null;
            float distance = float.MaxValue;
            void Consider(byte id, Character c)
            {
                if (c == null || !c.exists || c.hp <= 0 || c.dyingFrame > 0 || !State.AliveIds.Contains(id) || !InFightArena(c.loc)) return;
                var score = hit.until > CoopRuntime.Now && hit.attacker == c.ID ? -1f : Vector2.DistanceSquared(c.loc, boss.loc);
                if (score < distance) { best = c; distance = score; }
            }
            Consider(0, GameStateManager.GetMainCharacter());
            foreach (var (id, c) in CoopRuntime.Puppets.LiveCharactersById) Consider(id, c);
            if (CoopRuntime.Options.SmokeInput && best != null)
                CoopRuntime.Log.Event("boss_choice", new { arena = State.Arena, slot = best.playerIdx, recent = distance < 0 });
            return best;
        }
        private static byte? _watching;

        // Guest: the fight the host announced, its bosses, and their mirrors once they are here.
        private static int _guestArena = -1;
        private static readonly List<ushort> _guestBossNetIds = new List<ushort>();
        private static readonly List<Character> _guestBosses = new List<Character>();

        /// <summary>Guest: the arena of the fight the host announced (-1: none).</summary>
        public static int GuestArena => _guestArena;

        public static bool InFight => CoopRuntime.IsHost ? State.IsFighting : _guestArena >= 0;

        /// <summary>The local player is alive in the fight now going on, and this place (a teammate's) is in its arena.</summary>
        public static bool FightingWith(Vector2 mate) => InFight && _fightSeen && _inFight && !_localDead && InFightArena(mate);

        private static bool GuestsOnline => CoopRuntime.IsHost && CoopRuntime.Puppets != null && CoopRuntime.Puppets.LiveCharactersById.Any();

        public static void Update()
        {
            if (!WorldEntry.IsWorldReady || MapMgr.map?.triggerMgr?.arena == null) return;
            if (CoopRuntime.IsHost) UpdateHost();
            else if (_guestArena >= 0) ResolveGuestBoss();
            UpdateLocalDeath();
        }

        /// <summary>
        /// A player who dies in a boss fight does not go back to a sanctuary: the game's death screen is held before the
        /// point where it respawns them, and the camera follows a living teammate until the host says how it ended.
        /// </summary>
        private static void UpdateLocalDeath()
        {
            var me = GameStateManager.GetMainCharacter();
            var p = GameStateManager.GetMainPlayer();
            if (me == null || p == null) return;
            if (!InFight)
            {
                _localDead = false;
                _fightSeen = false;
                return;
            }
            if (!_fightSeen)
            {
                _fightSeen = true;
                _inFight = me.dyingFrame <= 0f && me.hp > 0f && (CoopRuntime.IsHost || _heardInWorld);
                if (!_inFight)
                {
                    CoopRuntime.Log.Event("boss_fight_began_dead", new { hp = me.hp, dying = me.dyingFrame });
                    // The host counted this guest alive from its last report: it hears it is dead, as of any death.
                    if (!CoopRuntime.IsHost) CoopRuntime.SendBossDeath();
                }
            }
            if (!_inFight) return;
            // Dead: its dying has begun, or its health is gone (a deadly fall takes it at once; the dying pose starts a little
            // later). Not health alone in the game's god mode: that fills it again at the start of each update after a
            // blow above full health has taken it below zero.
            if (!_localDead && (me.dyingFrame > 0f || (me.hp <= 0f && !ProjectTower.debug.DebugMgr.godMode)))
            {
                _localDead = true;
                _readySent = false;
                // Taken a moment later by the game (a tenth of the gold; the carried salt over any still owed); given back
                // if the fight is won.
                _goldAtDeath = p.gold;
                _deathTook = false;
                CoopRuntime.Log.Event("boss_player_died", new { gold = p.gold, salt = p.salt });
                if (CoopRuntime.IsHost) OnDeath(0);
                else CoopRuntime.SendBossDeath();
            }
            // Match HealAura's revive threshold. A player already dying when the fight started never gets a ticket.
            if (_localDead && !_readySent && me.dyingFrame > 1f)
            {
                _readySent = true;
                CoopRuntime.RequestRescue(new BossRescue(CoopRuntime.LocalPlayerId, MonsterState.NoPlayer, 0));
            }
            if (_localDead && GameStateManager.uberDeadFrame > HoldDeathScreen) GameStateManager.uberDeadFrame = HoldDeathScreen;
            if (_localDead) UpdateSpectate(me);
        }

        /// <summary>
        /// Whom the dead player watches: the same teammate while they live, the next one when they die; left and right
        /// (stick, arrows or the keys bound to them) step round the living.
        /// </summary>
        private static void UpdateSpectate(Character me)
        {
            if (CoopRuntime.Puppets == null) return;
            var living = CoopRuntime.Puppets.LiveCharactersById.Where(t => t.c != null && t.c.hp > 0f).Select(t => t.id).OrderBy(id => id).ToList();
            var step = me.keys.keyTapRight || SmokeWorld.TakeSpectateStep(1) ? 1 : me.keys.keyTapLeft || SmokeWorld.TakeSpectateStep(-1) ? -1 : 0;
            var next = SpectateOrder.Next(living, _watching, step);
            if (next == _watching) return;
            CoopRuntime.Log.Event("spectate_target", new { player = next.HasValue ? (int)next.Value : -1, from = _watching.HasValue ? (int)_watching.Value : -1, step });
            _watching = next;
        }

        /// <summary>
        /// CharUpdateDeath.SetSaltTaker prefix (both forms): the game is about to take the dying local player's salt (and has
        /// just taken a tenth of its gold). In a fight, what it takes and what it overwrites is kept for a win.
        /// </summary>
        public static void BossDebtPrefix(ProjectTower.player.Player p, ref Vector2 __1)
        {
            if (CoopRuntime.IsHost || !InFight || p == null || p.ID != GameStateManager.mainPlayerIdx) return;
            foreach (var id in _guestBossNetIds)
                if (MirrorManager.TryOrigin(id, out var origin)) { __1 = origin; return; }
        }

        public static void SaltTakerPrefix(ProjectTower.player.Player p)
        {
            if (!_localDead || _deathTook || p == null || p.ID != GameStateManager.mainPlayerIdx) return;
            _deathTook = true;
            _saltTaken = p.salt;
            _owedBefore = p.saltTiedUp;
            _ownerBefore = p.saltOwnerVec;
            _statueBefore = p.statue.exists;
            _goldTaken = System.Math.Max(0, _goldAtDeath - p.gold);
            CoopRuntime.Log.Event("boss_salt_taken", new { salt = _saltTaken, gold = _goldTaken, owedBefore = _owedBefore });
        }

        /// <summary>Host: a player in the fight died; with nobody left alive, the fight is lost.</summary>
        public static void OnDeath(byte id)
        {
            if (!State.IsFighting) return;
            State.PlayerDied(id);
            CoopRuntime.Log.Event("boss_death_counted", new { id = (int)id, alive = State.AliveIds.Count });
            if (State.Outcome == BossFightOutcome.Wiped) End(BossFightKind.Wiped);
        }

        private const int DeadlyGround = 4;

        /// <summary>
        /// The fight ended: the dead come back where they lie if it was won; if lost, the game respawns them. One who does
        /// not lie in the arena (fallen out of it, into a pit) or lies on deadly ground comes back where the fight began:
        /// left at the bottom of a pit it was alive with no way out (players' reports on 0.8.2: stuck under the ground in
        /// boss fights).
        /// </summary>
        private static void ApplyEnd(BossFightKind kind, int arena)
        {
            RescueTickets.Clear();
            if (!_localDead) return;
            if (kind == BossFightKind.Won) Revive(arena, null);
            else { _localDead = false; _watching = null; }
        }

        private static void Revive(int arena, byte? caster)
        {
            _localDead = false;
            _watching = null;
            var me = GameStateManager.GetMainCharacter();
            var p = GameStateManager.GetMainPlayer();
            if (me == null || p == null) return;
            me.platform = -1;
            // Like the game's sanctuary revive, without changing the player's respawn point.
            // Keep inverted gravity for a revival in place. Moving back uses the entrance's gravity.
            NativeBuffs.Cleanse(me.buffs, false);
            me.hpCapDmg = 0f;
            me.spCapDmg = 0f;
            me.hp = me.stats.GetMaxHP();
            me.stamina = me.stats.GetMaxSP();
            me.mp = me.stats.GetMaxMP();
            me.dyingFrame = 0f;
            me.ethereal = false;
            me.state = 0;
            me.anim.SetAnimation("idle");
            GameStateManager.uberDeadFrame = 0f;
            GameStateManager.obliteratedWordsFrame = 0f;
            // Nothing is lost by a death in a fight that was won (design 5.4): what the death took comes back, and salt still
            // owed from an earlier death stays owed to whoever held it (2026-11-14: it used to be lost, or handed back).
            if (_deathTook)
            {
                // Unless the one who took it already gave it back (the game's own recovery when it dies, queued like a kill's).
                if (p.saltTiedUp == _saltTaken && p.saltOwnerVec != Vector2.Zero) p.salt += _saltTaken;
                p.saltTiedUp = _owedBefore;
                p.saltOwnerVec = _ownerBefore;
                p.statue.exists = _statueBefore;
                p.gold += _goldTaken;
                _deathTook = false;
            }
            p.createSaltStatueFrame = -1f;
            var lay = me.loc;
            var moved = caster.HasValue || !InArena(arena, lay) || CharCols.GetCol(lay) == DeadlyGround;
            if (caster.HasValue && CoopRuntime.Puppets.TryRealPlace(caster.Value, out var place)
                && place.state.Hp > 0f && place.state.State == 0 && InArena(arena, place.loc) && CharCols.GetCol(place.loc) != DeadlyGround)
                TeammateTravel.MoveToTeammate(me, place);
            else if (moved)
                TeammateTravel.MoveTo(me, new Vector2(_start.X, _start.Y), _start.UpsideDown, _start.Airborne);
            if (caster.HasValue && me.state == 0) me.anim.SetAnimation("rescuedgetup");
            // The game measures a fall from here: not from where the fall that killed it began.
            me.update.lastGroundedLoc = me.loc;
            CoopRuntime.Log.Event("boss_revived", new { salt = p.salt, owed = p.saltTiedUp, ownerX = p.saltOwnerVec.X, gold = p.gold, x = me.loc.X, y = me.loc.Y, moved, layX = lay.X, layY = lay.Y });
        }

        /// <summary>
        /// CamMgr.Update prefix and postfix: while the local player lies dead in a fight, the camera works from a living
        /// teammate's character, so the game's own camera follows them through the arena.
        /// </summary>
        public static void CamUpdatePrefix(ProjectTower.director.CamMgr __instance, out int __state)
        {
            __state = -1;
            var p = CamPlayer(__instance);
            if (p == null || p.ID != GameStateManager.mainPlayerIdx) return;
            CameraCharIdx = -1;
            if (!InFight) return;
            if (!_localDead)
            {
                // A guest can cross the whole map on a pull. Do not pan from the old arena.
                if (!CoopRuntime.IsHost && p.charIdx >= 0 && p.charIdx < CharMgr.character.Length &&
                    MapEdit.ScrollManager.cannedDepth != null && MapEdit.ScrollManager.cannedDepth[0] > 0)
                {
                    var me = CharMgr.character[p.charIdx];
                    if (me != null && me.hp > 0 && me.dyingFrame <= 0 && me.playerIdx == p.ID)
                    {
                        var focus = me.loc - new Vector2(0, 80);
                        var delta = (focus - __instance.scroll) * MapEdit.ScrollManager.cannedDepth[0];
                        var size = MapEdit.ScrollManager.screenSize;
                        if (System.Math.Abs(delta.X) > size.X * 0.46f || System.Math.Abs(delta.Y) > size.Y * 0.46f)
                            __instance.scroll = __instance.gScroll = focus;
                    }
                }
                return;
            }
            var mate = Watched;
            // Only while the teammate is inside the fight's arena: thrown just past its edge, the camera would leave the
            // arena for a moment and the game would play the boss intro again on coming back (it could not end while the
            // player is dead: no boss bar, no music, the intro on the win); farther off, the game would put away the
            // boss outside the camera's area. The dead player's own body lies in the arena (2026-11-14, ruined axe).
            if (mate == null || !InFightArena(mate.loc)) return;
            __state = p.charIdx;
            p.charIdx = mate.ID;
            CameraCharIdx = mate.ID;
        }

        public static void CamUpdateFinalizer(ProjectTower.director.CamMgr __instance, int __state)
        {
            if (__state < 0) return;
            var p = CamPlayer(__instance);
            if (p != null) p.charIdx = __state;
        }

        public static bool LocalDead => _localDead;

        private static bool InFightArena(Vector2 loc) => InArena(CoopRuntime.IsHost ? State.Arena : _guestArena, loc);

        /// <summary>Inside an arena's bounds, whether or not the game counts it as active on this machine.</summary>
        private static bool InArena(int idx, Vector2 loc)
        {
            var arenas = MapMgr.map?.triggerMgr?.arena;
            return arenas != null && idx >= 0 && idx < arenas.Length && arenas[idx] != null && arenas[idx].GetIntersect(loc);
        }

        private static int _introsSkipped;

        /// <summary>
        /// BossToast.Set prefix: no intro while the local player lies dead in a fight. The game plays one when its camera's
        /// arena goes from none to one; the dead player's camera follows a teammate, who can be thrown out of the arena
        /// and come back. Started then, the intro could not finish while the player is dead: it hid the boss bar and the
        /// music, held the world still, and played on the win (2026-11-14, owner at the ruined axe).
        /// </summary>
        public static bool BossToastSetPrefix()
        {
            if (!InFight || (CoopRuntime.IsHost && !_localDead)) return true;
            if (_introsSkipped++ % 20 == 0) CoopRuntime.Log.Event("boss_intro_skipped", new { count = _introsSkipped });
            return false;
        }

        /// <summary>The character the game's camera last worked from in place of the dead local player's (-1: none).</summary>
        public static int CameraCharIdx { get; private set; } = -1;

        /// <summary>The living teammate the dead local player watches, if any.</summary>
        public static Character Watched => !_localDead || !_watching.HasValue || CoopRuntime.Puppets == null ? null
            : CoopRuntime.Puppets.LiveCharactersById.Where(t => t.id == _watching.Value).Select(t => t.c).FirstOrDefault(c => c != null && c.hp > 0f);

        private static float _heldDeathScreen = -1f;

        /// <summary>
        /// Prefix and postfix for the game's death screen (GameStateManager.Draw) and, separately, its boss bar
        /// (HUD.DrawBossHUD): once the death screen has been shown and is held, both are drawn as for a living player, so
        /// the dead player sees the arena and the boss bar through a living teammate's camera. Each puts the held count
        /// back right after, so the game does not start its death screen again.
        /// </summary>
        public static void DrawPrefix()
        {
            _heldDeathScreen = -1f;
            if (!_localDead || !InFight || GameStateManager.uberDeadFrame < HoldDeathScreen) return;
            _heldDeathScreen = GameStateManager.uberDeadFrame;
            GameStateManager.uberDeadFrame = 0f;
        }

        public static void DrawPostfix()
        {
            if (_heldDeathScreen < 0f) return;
            GameStateManager.uberDeadFrame = _heldDeathScreen;
            _heldDeathScreen = -1f;
        }

        /// <summary>Test builds, host: one of the fight's bosses still standing dies as a trap would kill it, credited to the host.</summary>
        public static void KillBossForTest(string order = "")
        {
            var me = GameStateManager.GetMainCharacter();
            // "last": the arena's bosses from the last one back, so a boss other than the usual one falls last.
            var bosses = State.IsFighting ? LivingBosses(State.Arena) : null;
            var boss = bosses == null ? null : order == "last" ? bosses.LastOrDefault() : bosses.FirstOrDefault();
            if (boss == null || me == null)
            {
                CoopRuntime.Log.Event("smoke_killed_none", new { player = "boss" });
                return;
            }
            // A boss made of parts falls once its parts are gone: those go first.
            var parts = BodyParts(boss);
            if (parts.Count > 0)
            {
                foreach (var part in parts.Where(c => c.hp > 0f))
                {
                    part.lastHitBy = me.ID;
                    part.hp = 0f;
                }
                CoopRuntime.Log.Event("smoke_killed", new { player = "parts", charIdx = boss.ID, name = MonsterCatalog.catalog[boss.monsterIdx].name, parts = parts.Count });
                return;
            }
            boss.lastHitBy = me.ID;
            boss.hp = 0f;
            ushort netId = 0;
            CoopRuntime.Capture?.TryGetNetId(boss, out netId);
            CoopRuntime.Log.Event("smoke_killed", new { player = "boss", charIdx = boss.ID, netId = (int)netId, name = MonsterCatalog.catalog[boss.monsterIdx].name });
        }

        /// <summary>Test builds, host: every boss still standing drops to this share of its health, unsoftened.</summary>
        internal static void TestThreat(string id)
        {
            if (!State.IsFighting) return;
            var attacker = id == "0" ? GameStateManager.GetMainCharacter() :
                CoopRuntime.Puppets.LiveCharactersById.First(p => p.id == byte.Parse(id)).c;
            foreach (var boss in LivingBosses(State.Arena))
            {
                var target = BodyParts(boss).FirstOrDefault(c => c.hp > 2) ?? boss;
                target.lastHitBy = attacker.ID;
                target.hp -= 1;
                CoopRuntime.Log.Event("test_threat", new { arena = State.Arena, slot = attacker.playerIdx });
            }
        }

        public static void HurtBossesForTest(float share)
        {
            if (!State.IsFighting) return;
            foreach (var boss in LivingBosses(State.Arena))
            {
                foreach (var part in BodyParts(boss).Where(c => c.hp > 0f))
                {
                    part.hp = System.Math.Max(1f, part.stats.GetMaxHP() * share);
                    _parts[part] = part.hp;
                }
                boss.hp = System.Math.Max(1f, boss.stats.GetMaxHP() * share);
                _bosses[boss] = boss.hp;
                CoopRuntime.Log.Event("smoke_boss_hurt", new { charIdx = boss.ID, name = MonsterCatalog.catalog[boss.monsterIdx].name, hp = boss.hp });
            }
        }

        /// <summary>
        /// The parts a boss's health is made of: while any of them is there, the game sets the boss's health every frame
        /// to half its full health plus what the parts have left (the torture tree and the tortured hanging from it).
        /// </summary>
        private static List<Character> BodyParts(Character boss)
        {
            var list = new List<Character>();
            if (boss.bossChildCount <= 0) return list;
            for (var j = 0; j < CharMgr.character.Length; j++)
            {
                var c = CharMgr.character[j];
                if (c.exists && c.bossParentIdx == boss.ID) list.Add(c);
            }
            return list;
        }

        /// <summary>
        /// The bosses of an arena still standing, as the game counts them when one dies (its win comes when none is left):
        /// the arena's own, and any other boss inside it, such as one a boss split off. The game's companion bosses that
        /// never die on their own (AI 32, the ghosts beside the ruined axe) do not count.
        /// </summary>
        private static List<Character> LivingBosses(int arenaIdx)
        {
            var list = new List<Character>();
            var arenas = MapMgr.map?.triggerMgr?.arena;
            if (arenas == null || arenaIdx < 0 || arenaIdx >= arenas.Length || arenas[arenaIdx] == null) return list;
            var arena = arenas[arenaIdx];
            void Add(Character c)
            {
                if (c == null || !c.exists || !c.boss || c.hp <= 0f || c.playerIdx > -1 || list.Contains(c)) return;
                if (c.monsterIdx < 0 || c.monsterIdx >= MonsterCatalog.catalog.Length || MonsterCatalog.catalog[c.monsterIdx].ai == 32) return;
                if (CoopRuntime.Puppets != null && CoopRuntime.Puppets.IsPuppet(c)) return;
                list.Add(c);
            }
            for (var k = 0; k < arena.bossCount && k < arena.bossCharIdx.Length; k++)
            {
                var idx = arena.bossCharIdx[k];
                if (idx >= 0 && idx < CharMgr.character.Length && CharMgr.character[idx].mapIdx == arena.bossMapIdx[k]) Add(CharMgr.character[idx]);
            }
            for (var j = 0; j < CharMgr.character.Length; j++)
            {
                var c = CharMgr.character[j];
                if (c.exists && c.boss && arena.GetIntersect(c.loc)) Add(c);
            }
            return list;
        }

        // Use one report for the guest's eligibility, arena and pull destination. The delayed
        // puppet can still be alive over a pit, or still look dead after a respawn.
        private static List<(byte id, Vector2 at, bool upsideDown, bool airborne)> FightPlayers()
        {
            var players = new List<(byte id, Vector2 at, bool upsideDown, bool airborne)>();
            var main = GameStateManager.GetMainCharacter();
            if (main != null && main.hp > 0f && main.dyingFrame <= 0f)
                players.Add((0, main.loc, main.buffs.GetUpsideDown(), main.state == 1));
            foreach (var (id, _) in CoopRuntime.Puppets.LiveCharactersById)
                if (CoopRuntime.Puppets.TryRealPlace(id, out var place) && place.state.Hp > 0f)
                    players.Add((id, place.loc, place.state.UpsideDown, place.state.State == 1));
            return players;
        }

        private static void UpdateHost()
        {
            if (State.IsFighting)
            {
                // Won when no boss of the arena is left standing, as the game decides it.
                var living = LivingBosses(State.Arena);
                if (living.Count == 0)
                {
                    End(BossFightKind.Won);
                    return;
                }
                foreach (var boss in living)
                {
                    // The guests hear of every boss (once each); one whose id was not yet known at the start is told now.
                    Announce(boss);
                    // A boss made of parts takes its blows through them: its toughness is theirs.
                    var parts = BodyParts(boss);
                    foreach (var part in parts.Where(c => c.hp > 0f))
                    {
                        if (_parts.TryGetValue(part, out var old) && part.hp < old && part.lastHitBy >= 0)
                            Threat[boss] = (part.lastHitBy, CoopRuntime.Now + 2);
                        Soften(part, _parts);
                    }
                    if (parts.Count > 0)
                    {
                        if (!_bosses.ContainsKey(boss)) Announce(boss);
                        _bosses[boss] = boss.hp;
                        continue;
                    }
                    if (!_bosses.TryGetValue(boss, out var before))
                    {
                        // A boss joined the fight (one split off, or the next of several): the guests hear of it too.
                        _bosses[boss] = boss.hp;
                        Announce(boss);
                        continue;
                    }
                    // Tougher with more players: each blow takes a smaller share of its health (design 5.4).
                    if (boss.hp < before && boss.lastHitBy >= 0) Threat[boss] = (boss.lastHitBy, CoopRuntime.Now + 2);
                    var softened = BossToughness.Soften(before, boss.hp, _toughness);
                    if (!softened.Equals(boss.hp))
                    {
                        CoopRuntime.Log.Event("boss_softened", new { charIdx = boss.ID, before, after = boss.hp, softened, toughness = _toughness });
                        boss.hp = softened;
                    }
                    _bosses[boss] = boss.hp;
                }
                foreach (var gone in _bosses.Keys.Where(b => !living.Contains(b)).ToList()) _bosses.Remove(gone);
                foreach (var gone in _parts.Keys.Where(c => !c.exists || c.hp <= 0f).ToList()) _parts.Remove(gone);
                return;
            }
            // Alone the host plays boss fights exactly as the game does.
            if (!GuestsOnline || CoopRuntime.Now < _noStartUntil) return;
            var players = FightPlayers();
            var tm = MapMgr.map.triggerMgr;
            foreach (var (id, at, upsideDown, airborne) in players)
            {
                var arena = tm.GetActiveArenaIdx(at);
                if (arena < 0) continue;
                var bosses = LivingBosses(arena);
                ushort netId = 0;
                var boss = CoopRuntime.Capture == null ? null : bosses.FirstOrDefault(b => CoopRuntime.Capture.TryGetNetId(b, out netId));
                if (boss == null) continue;
                _bosses.Clear();
                _parts.Clear();
                _announced.Clear();
                Threat.Clear();
                _announced.Add(netId);
                foreach (var b in bosses) _bosses[b] = b.hp;
                State.Start(arena, netId, players.Select(p => p.id));
                _toughness = BossToughness.Multiplier(State.AliveIds.Count, CoopRuntime.Config.BossHealthBonusPercent);
                CoopRuntime.Log.Event("boss_toughness", new { players = State.AliveIds.Count, toughness = _toughness, bosses = bosses.Count });
                _start = new BossFight(BossFightKind.Start, (byte)arena, netId, at.X, at.Y, upsideDown, airborne);
                CoopRuntime.Broadcast(_start);
                Log(_start, "host", id);
                PullIn(_start);
                foreach (var b in bosses) Announce(b);
                return;
            }
        }

        /// <summary>
        /// Host, every frame it is not in the world (back at the title with the session still open): a fight going on is
        /// over for everyone, as lost; its own bosses and dead stay as they are.
        /// </summary>
        public static void OnHostOutOfWorld()
        {
            if (State.IsFighting) Abandon();
        }

        /// <summary>The guests hear the fight was lost; its own bosses and dead stay as they are.</summary>
        private static void Abandon()
        {
            RescueTickets.Clear();
            var end = new BossFight(BossFightKind.Wiped, (byte)State.Arena, State.BossNetId, 0f, 0f);
            CoopRuntime.Broadcast(end);
            Log(end, "host", null);
            CoopRuntime.Log.Event("boss_fight_abandoned", new { arena = State.Arena });
            State.Clear();
            _bosses.Clear();
            _parts.Clear();
            _announced.Clear();
            _localDead = false;
            _watching = null;
        }

        private static void End(BossFightKind kind)
        {
            var arena = State.Arena;
            var end = new BossFight(kind, (byte)State.Arena, State.BossNetId, 0f, 0f);
            if (kind == BossFightKind.Won) State.BossDied();
            if (kind == BossFightKind.Wiped)
            {
                _noStartUntil = CoopRuntime.Now + RetryAfterWipeSeconds;
                // Lost: the bosses are whole again for the next try.
                foreach (var boss in LivingBosses(State.Arena))
                {
                    boss.hp = boss.stats.GetMaxHP();
                    boss.update.gHP = boss.hp;
                }
            }
            CoopRuntime.Broadcast(end);
            Log(end, "host", null);
            State.Clear();
            _bosses.Clear();
            _parts.Clear();
            _announced.Clear();
            ApplyEnd(kind, arena);
        }

        /// <summary>Host: a boss's body part whose blows are softened in the fight now going on.</summary>
        public static bool IsSoftenedPart(Character c)
        {
            if (!CoopRuntime.IsHost || !State.IsFighting || _toughness <= 1f || c.bossParentIdx < 0 || c.bossParentIdx >= CharMgr.character.Length) return false;
            var boss = CharMgr.character[c.bossParentIdx];
            return boss.exists && boss.boss && boss.bossChildCount > 0;
        }

        /// <summary>A part's blows softened by the fight's toughness, as a boss's are.</summary>
        private static void Soften(Character part, Dictionary<Character, float> last)
        {
            if (last.TryGetValue(part, out var before))
            {
                var softened = BossToughness.Soften(before, part.hp, _toughness);
                if (!softened.Equals(part.hp))
                {
                    CoopRuntime.Log.Event("boss_softened", new { charIdx = part.ID, part = true, before, after = part.hp, softened, toughness = _toughness });
                    part.hp = softened;
                }
            }
            last[part] = part.hp;
        }

        /// <summary>Host: the guests hear of each boss in the fight once, as the same fight's start, so they show it as a boss.</summary>
        private static void Announce(Character boss)
        {
            if (CoopRuntime.Capture == null || !CoopRuntime.Capture.TryGetNetId(boss, out var netId) || !_announced.Add(netId)) return;
            var more = new BossFight(BossFightKind.Start, _start.Arena, netId, _start.X, _start.Y, _start.UpsideDown, _start.Airborne);
            CoopRuntime.Broadcast(more);
            Log(more, "host", null);
        }

        /// <summary>Guest: what the host announced.</summary>
        public static void OnBossFight(BossFight m)
        {
            Log(m, "guest", null);
            if (m.Kind == BossFightKind.Start)
            {
                // A second start of the same fight names one more of its bosses.
                var first = _guestArena != m.Arena;
                if (first)
                {
                    ClearGuestBosses();
                    _guestArena = m.Arena;
                    BossToast.active = false;
                    // Where the fight began: a dead player who fell out of the arena comes back there on a win.
                    _start = m;
                    // Heard at the title screen: this guest is not in the fight and stays out of the world until it ends.
                    _heardInWorld = WorldEntry.IsWorldReady;
                }
                if (!_guestBossNetIds.Contains(m.BossNetId)) _guestBossNetIds.Add(m.BossNetId);
                ResolveGuestBoss();
                // Only as the fight begins: the word of one more boss in the middle of it moves nobody.
                if (first) PullIn(m);
                return;
            }
            ClearGuestBosses();
            var arena = _guestArena;
            _guestArena = -1;
            ApplyEnd(m.Kind, arena);
            // The host's own game shows the win when its boss's body goes; the guest has no such body.
            if (m.Kind == BossFightKind.Won && WorldEntry.IsWorldReady) Vanquish.Invoke(null, null);
        }

        /// <summary>
        /// The bosses' mirrors, in the order the host named them. A mirror can arrive after the news (a guest far away only
        /// hears of monsters near it) and goes when its boss dies.
        /// </summary>
        private static void ResolveGuestBoss()
        {
            if (CoopRuntime.Mirrors == null) return;
            var now = new List<Character>();
            foreach (var netId in _guestBossNetIds)
            {
                if (!CoopRuntime.Mirrors.TryGetMirror(netId, out var mirror)) continue;
                now.Add(mirror);
                // Shown as a boss: the boss bar, the intro's name, the hit rule that a boss is hit only inside its arena.
                // Every frame: a boss that changes form (the ruined axe) gets a new mirror in the same character slot, which
                // starts unflagged.
                if (mirror.boss && _guestBosses.Contains(mirror)) continue;
                mirror.boss = true;
                // Its bar shows its health at once: a new mirror's shown health starts empty and would slowly fill.
                mirror.update.gHP = mirror.hp;
                CoopRuntime.Log.Event("boss_mirror_found", new { netId, charIdx = mirror.ID });
            }
            _guestBosses.Clear();
            _guestBosses.AddRange(now);
        }

        private static void ClearGuestBosses()
        {
            foreach (var mirror in _guestBosses) mirror.boss = false;
            _guestBosses.Clear();
            _guestBossNetIds.Clear();
        }

        /// <summary>Each machine moves its own living player to the one who entered, as the game moves its second player.</summary>
        private static void PullIn(BossFight m)
        {
            var me = GameStateManager.GetMainCharacter();
            if (me == null || me.hp <= 0f || !WorldEntry.IsWorldReady) return;
            // Already inside the arena: it stays where it is. On a guest the arena does not count as active yet when the
            // news comes, so the guest who walked in was itself moved, to where the host had seen its puppet.
            if (InArena(m.Arena, me.loc)) return;
            TeammateTravel.MoveTo(me, new Vector2(m.X, m.Y), m.UpsideDown, m.Airborne);
            var camera = GameStateManager.GetMainPlayer()?.camMgr;
            if (camera != null) camera.scroll = camera.gScroll = me.loc - new Vector2(0, 80);
            // The one pulled in sees the boss bar full at once, as the one who walked in does: a boss far from any player
            // has not been updated, and its shown health would fill slowly from where it last was.
            if (CoopRuntime.IsHost) foreach (var boss in LivingBosses(m.Arena)) boss.update.gHP = boss.hp;
            CoopRuntime.Log.Event("boss_pulled_in", new { arena = (int)m.Arena, x = m.X, y = m.Y });
        }

        /// <summary>
        /// Arena.Update prefix. Guest in a fight: the arena is active with the boss's mirror as its boss, and the game's own
        /// update (which looks for a boss of this map's own) is skipped. Otherwise the game's update runs.
        /// </summary>
        public static bool ArenaUpdatePrefix(Arena __instance)
        {
            if (CoopRuntime.IsHost || _guestArena < 0 || ArenaId(__instance) != _guestArena) return true;
            if (_guestBosses.Count == 0) return false;
            __instance.active = true;
            var n = System.Math.Min(_guestBosses.Count, __instance.bossCharIdx.Length);
            __instance.bossCount = System.Math.Max(__instance.bossCount, n);
            for (var k = 0; k < __instance.bossCharIdx.Length; k++) __instance.bossCharIdx[k] = k < n ? _guestBosses[k].ID : -1;
            return false;
        }

        /// <summary>
        /// Arena.Update postfix. Host with guests online: an arena near a guest counts too, as one near the host does, so a
        /// guest who reaches a boss first finds it awake there.
        /// </summary>
        public static void ArenaUpdatePostfix(Arena __instance)
        {
            if (!GuestsOnline || __instance.active || __instance.bossCount == 0) return;
            var at = ArenaLoc(__instance);
            int ax = (int)(at.X / 3200f), ay = (int)(at.Y / 1600f);
            if (!CoopRuntime.Puppets.LiveCharactersById.Any(p => System.Math.Abs((int)(p.c.loc.X / 3200f) - ax) <= 1 && System.Math.Abs((int)(p.c.loc.Y / 1600f) - ay) <= 1)) return;
            for (var j = 0; j < CharMgr.maxChars; j++)
            {
                var c = CharMgr.character[j];
                if (!c.exists) continue;
                for (var k = 0; k < __instance.bossCount && k < __instance.bossMapIdx.Length; k++)
                {
                    if (__instance.bossMapIdx[k] < 0 || c.mapIdx != __instance.bossMapIdx[k]) continue;
                    __instance.bossCharIdx[k] = j;
                    __instance.active = true;
                }
            }
        }

        /// <summary>A guest leaving the session leaves the fight.</summary>
        public static void OnPlayerLeft(byte id)
        {
            RescueTickets.Remove(id);
            if (!State.IsFighting) return;
            State.PlayerLeft(id);
            if (State.Outcome == BossFightOutcome.Wiped) End(BossFightKind.Wiped);
        }

        /// <summary>The session ended: nothing is being fought here any more.</summary>
        public static void Reset()
        {
            RescueTickets.Clear();
            _start = null;
            _localDead = false;
            _fightSeen = false;
            _watching = null;
            _noStartUntil = -1;
            State.Clear();
            _bosses.Clear();
            _parts.Clear();
            _announced.Clear();
            ClearGuestBosses();
            _guestArena = -1;
        }

        private static void Log(BossFight m, string side, byte? by) =>
            CoopRuntime.Log.Event("boss_fight", new { side, kind = m.Kind.ToString(), arena = (int)m.Arena, boss = (int)m.BossNetId, x = m.X, y = m.Y, by = by.HasValue ? (int)by.Value : -1 });
    }
}
