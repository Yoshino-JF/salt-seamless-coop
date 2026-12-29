using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.map;
using ProjectTower.player;

namespace SaltCoop.Game
{
    /// <summary>
    /// World test scenes for the smoke scripts, only under --smoke-input: pull a switch, check a flag, give salt or an item.
    /// Nothing here runs in normal play.
    /// </summary>
    internal static class SmokeWorld
    {
        private const int TypeSwitch = 3, FlagsRuneDevice = 3;
        private const double MarkDelaySeconds = 2, CheckDelaySeconds = 3;

        private static readonly MethodInfo SetMainPlayerFlag = AccessTools.Method(typeof(PlayerMgr), "SetMainPlayerFlag");
        private static readonly MethodInfo FireSequence = AccessTools.Method(typeof(MapMgr), "FireSequence");

        private static double _readyAt = -1, _now;
        private static bool _marked, _checked, _given;

        public static void Update(double now)
        {
            AirTrace(now);
            SmokeDuel.Tick(now);
            if (!WorldEntry.IsWorldReady) return;
            if (_readyAt < 0) _readyAt = now;
            _now = now;
            var o = CoopRuntime.Options;
            if (!_given)
            {
                _given = true;
                Give(o);
            }
            if (o.SmokeWorldMark && !_marked && now - _readyAt >= MarkDelaySeconds)
            {
                _marked = true;
                MarkNearestSwitch();
            }
            if (o.SmokeCheckFlag != null && !_checked && now - _readyAt >= CheckDelaySeconds)
            {
                _checked = true;
                CheckFlag(o.SmokeCheckFlag);
            }
            PollRequests();
            if (_useAt > 0 && _now >= _useAt) UseNow();
            if (_hopBackAt > 0 && _now >= _hopBackAt) HopBack();
            if (_watchUntil > 0) PuppetWatch();
        }

        private static void PollRequests()
        {
            foreach (var (name, action) in new (string, System.Action<string>)[]
                     {
                         ("world-mark", _ => MarkNearestSwitch()), ("world-mark-far", _ => GoToFarSwitch()), ("guest-save", _ => SaveRequest()),
                         ("quit-title", _ => QuitToTitle()), ("rest", _ => Rest()), ("sanctuary-set", _ => SetSanctuary()),
                         // flag-check holds the flag, optionally "|" and its sequences for a switch that is not loaded here.
                         ("flag-check", text =>
                         {
                             var parts = text.Split('|');
                             CheckFlag(parts[0], parts.Length > 1 ? parts[1].Split(',') : null);
                         }),
                         // key-check holds a key name to ask the inventory for, as a door would.
                         ("key-check", CheckKey),
                         ("hurt-near", HurtNear), ("kill-near", KillNear), ("kill-boss", BossFights.KillBossForTest), ("hurt-boss", text => BossFights.HurtBossesForTest(float.Parse(text, System.Globalization.CultureInfo.InvariantCulture))), ("spectate-step", SpectateStep), ("god-overkill", _ => GodOverkill()), ("god-on", _ => ProjectTower.debug.DebugMgr.godMode = true), ("attack-on", _ => AttackOn = true), ("stand", _ => Staged = true), ("jump-on", _ => { Staged = true; Jumping = true; }), ("pit-fall", _ => PitFall()), ("jump-off", _ => Jumping = false), ("god-off", _ => ProjectTower.debug.DebugMgr.godMode = false), ("kill-spawned", _ => KillSpawned()), ("remove-near", RemoveNear), ("probe", Probe), ("wallet", _ => Wallet()), ("owe-salt", OweSalt),
                         // dev-near holds a fixture kind, optionally "|sack": jump to the nearest one still to take.
                         // use-near opens the chest or sack beside the player, or picks up the pickup there, as Use does.
                         ("dev-near", DevNear), ("boss-list", _ => BossList()), ("monster-list", _ => MonsterList()), ("target-guest", _ => SmokeDriver.TargetGuest = true), ("use-near", _ => UseNear()), ("carry", Carry),
                         // npc-gift holds an item name: an NPC hands it over, as at the end of a dialog line.
                         ("npc-gift", NpcGift),
                         // fake-blow holds a melee particle's flags: the guest reports such a blow of its own on the nearest
                         // mirror (1 damage), as a launcher or an air attack would be. air-trace: ten times a second, where
                         // the test monster (host) or the nearest mirror (guest) is and what holds it.
                         ("fake-blow", FakeBlow), ("air-trace", _ => _airTrace = !_airTrace),
                         // The three seconds of flashing after a boss falls, in which the game runs at a tenth of its speed.
                         ("boss-flash", _ => { GameStateManager.flashingEndFrame = 3f; CoopRuntime.Log.Event("smoke_boss_flash", new { }); }),
                         // salt-set holds the salt the local player carries. salt-holder: whether whoever holds the salt
                         // a death took is here ("kill": and it dies by the local player's hand).
                         ("salt-set", text => { GameStateManager.GetMainPlayer().salt = int.Parse(text.Trim()); CoopRuntime.Log.Event("smoke_salt_set", new { salt = GameStateManager.GetMainPlayer().salt }); }),
                         ("salt-holder", SaltHolder),
                         ("test-threat", BossFights.TestThreat),
                         ("kill-bat", _ =>
                         {
                             var bat = CharMgr.character.First(c => c.exists && c.hp > 0 && c.monsterIdx >= 0 &&
                                 MonsterCatalog.catalog[c.monsterIdx].name == "saltbat");
                             bat.lastHitBy = GameStateManager.GetMainCharacter().ID;
                             bat.hp = 0;
                             CoopRuntime.Log.Event("test_bat_killed", new { idx = bat.ID });
                         }),
                         ("test-debt", _ =>
                         {
                             var player = GameStateManager.GetMainPlayer();
                             player.saltTiedUp = 47;
                             player.saltOwnerVec = GameStateManager.GetMainCharacter().loc + new Microsoft.Xna.Framework.Vector2(200, -80);
                         }),
                         ("duel-net", SmokeDuel.Network),
                         ("duel-button", SmokeDuel.Button),
                         ("duel-place", SmokeDuel.Place),
                         ("duel-probe", SmokeDuel.Begin),
                         ("test-egg", _ =>
                         {
                             var me = GameStateManager.GetMainCharacter();
                             var player = GameStateManager.GetMainPlayer();
                             var egg = LootEdit.loot.LootCatalog.category[4].loot.First(l => l != null && l.flags == 87);
                             var item = new InvLoot();
                             item.InitFromName(egg.name);
                             var slot = (int)InvAdd.Invoke(player.playerInv, new object[] { item, true, 1 });
                             me.equipment.consumable[0].SetFromInventory(slot, me);
                             me.equipment.selectedUseRow = 0;
                             me.equipment.selConsumable = 0;
                             me.update.items.StartUseItem();
                             CoopRuntime.Log.Event("test_egg", new { egg.name, anim = me.anim.animName, slot });
                         }),
                         ("test-swing", text =>
                         {
                             var me = GameStateManager.GetMainCharacter();
                             var target = PlayerChar(text);
                             me.update.hitSwipeCount = 0;
                             var point = target.loc - new Microsoft.Xna.Framework.Vector2(0, 40);
                             var p = new ProjectTower.particles.Particle(0, 0) { type = 5, flags = 0, loc = point, owner = me.ID,
                                 traj = new Microsoft.Xna.Framework.Vector2(point.X < me.loc.X ? -1 : 1, 0), exists = true };
                             var ok = ProjectTower.hit.HitManager.CheckHit(p);
                             CoopRuntime.Log.Event("test_swing", new { ok, target = target.ID, x = point.X, y = point.Y });
                         }),
                         ("test-catalog", text =>
                         {
                             var me = GameStateManager.GetMainCharacter();
                             var book = LootEdit.loot.LootCatalog.category[5].loot.Where(l => l != null && !string.IsNullOrEmpty(l.name)).ToList();
                             int start = int.Parse(text);
                             foreach (var spell in book.Skip(start).Take(8))
                             {
                                 int kind = spell.type == 5 ? 36 : spell.type == 1 || spell.type == 3 ? 35 :
                                     spell.type == 2 && spell.flags != 41 ? 25 :
                                     spell.flags == 30 ? 78 : spell.flags == 31 || spell.flags == 38 ? 128 : 24;
                                 var pt = new ProjectTower.particles.Particle(0, kind == 25 ? 4 : 5);
                                 pt.Init(kind, me.loc, new Microsoft.Xna.Framework.Vector2(200, -10), 1f, 0f, spell.flags, me.ID);
                                 pt.exists = false; // synthetic samples are outside ParticleList and will not age out there
                                 CoopRuntime.Log.Event("catalog_entry", new { kind, flags = pt.flags, original = spell.flags, spell.name, spell.type });
                             }
                             CoopRuntime.Log.Event("catalog_page", new { start, count = book.Count });
                         }),
                         ("test-shot", text =>
                         {
                             var me = GameStateManager.GetMainCharacter();
                             for (int i = 0; i < 8; i++)
                             {
                                 var pt = new ProjectTower.particles.Particle(0, 0);
                                 pt.Init(int.Parse(text), me.loc, new Microsoft.Xna.Framework.Vector2(500, -100), 1f, 0f, 0, me.ID);
                                 pt.exists = false;
                             }
                         }),
                         // harm-spawned holds one of the game's harms and how much ("1|60": fire, "4|60": poison): it is
                         // set on the host's test monster as a burning or poisoned blow sets it.
                         ("harm-spawned", HarmSpawned),
                         // ring-wear holds a power's number (41: thorns): the local player wears the ring that has it, or
                         // the piece of armour (thorns are a coat's).
                         ("ring-wear", RingWear),
                         // The ending. ending-try: this player's game tries every way into one (as a guest's must not).
                         // ending-fall: the player is dropped past the edge where the good ending begins. ending-start
                         // holds "good" or "bad": the ending begins as the game begins it. ending-at holds the seconds the
                         // ending has run. ending-credits: the game's credits begin, cut short as its test switch does.
                         ("ending-try", _ => EndingTry()),
                         ("ending-fall", _ => { var me = GameStateManager.GetMainCharacter(); me.loc.Y = 48000f; CoopRuntime.Log.Event("smoke_ending_fall", new { x = me.loc.X }); }),
                         ("ending-start", text => { GameStateManager.GetMainPlayer().InitEndGame(text.Trim() != "bad"); EndingState("start"); }),
                         ("ending-at", text => { GameStateManager.endGameMusicFrame = float.Parse(text.Trim(), System.Globalization.CultureInfo.InvariantCulture); EndingState("at"); }),
                         ("ending-credits", _ => { ProjectTower.debug.DebugMgr.quickCreditsMode = true; ProjectTower.gamestate.Credits.Init(); EndingState("credits"); }),
                         ("ending-state", _ => EndingState("asked")),
                         // altar-travel: the altar menu is built and its first "go to a teammate" item is taken.
                         ("altar-travel", _ => AltarTravel()),
                         // pause-open: the inventory is opened at the game's system menu, as taking its cog does.
                         // pause-travel: that menu's first "go to a teammate" item is taken.
                         ("pause-open", _ => PauseOpen()), ("pause-travel", _ => PauseTravel()),
                         ("prayer", CastPrayer),
                         ("chant-rescue", _ => ChantRescue()),
                         // puppet-watch holds "seconds,floorY": for that long, how high and low each teammate's figure is
                         // drawn, and in how many frames it is drawn below that floor.
                         ("puppet-watch", text =>
                         {
                             var parts = text.Split(',');
                             var inv = System.Globalization.CultureInfo.InvariantCulture;
                             Watched.Clear();
                             _watchFloor = float.Parse(parts[1], inv);
                             _watchUntil = _now + double.Parse(parts[0], inv);
                         }),
                         // Story NPCs: npc-spawn holds a monster name (one of the game's NPCs) to put beside the player;
                         // npc-talk uses the nearest one as the Use key does; npc-end closes the dialog; npc-store holds a
                         // dialog's store script ("takehelm"); flag-set sets a flag as a dialog line does.
                         ("npc-spawn", NpcSpawn), ("npc-talk", _ => NpcTalk()), ("npc-stab", _ => NpcStab()), ("npc-near", _ => NpcNear()), ("npc-end", _ => NpcEnd()), ("npc-state", _ => NpcState()),
                         ("npc-store", NpcStoreScript), ("flag-set", flag => SetMainPlayerFlag.Invoke(null, new object[] { flag })),
                         // walk holds "left" or "right" and seconds: the player runs that way, as if holding the stick.
                         ("walk", Walk),
                         // hire-local asks for the game's couch co-op as the sellsword's "hire" line does.
                         ("hire-local", _ => HireLocal()),
                         // monsters-here counts this machine's own combat monsters (not mirrors), anywhere on the map.
                         ("monsters-here", _ => CoopRuntime.Log.Event("smoke_monsters_here", new { count = CharMgr.character.Count(c => c.exists && ActiveAreaDiagnostics.IsCombatMonster(c) && !(CoopRuntime.Mirrors != null && CoopRuntime.Mirrors.IsMirror(c))) })),
                         // net-blackout holds seconds: the link is dead that long, both ways. freeze holds seconds: the
                         // whole game stops that long, as a frozen machine does.
                         ("net-blackout", text => { if (CoopRuntime.SmokeLink != null) CoopRuntime.SmokeLink.DeadUntil = CoopRuntime.Now + double.Parse(text, System.Globalization.CultureInfo.InvariantCulture); CoopRuntime.Log.Event("smoke_blackout", new { seconds = text }); }),
                         ("freeze", text => { CoopRuntime.Log.Event("smoke_freeze", new { seconds = text }); System.Threading.Thread.Sleep((int)(1000 * double.Parse(text, System.Globalization.CultureInfo.InvariantCulture))); }),
                         // sanctuary-state holds an index: its creed, pilgrims and characters here. sanctuary-wreck holds
                         // "index|creed": this player's world gets that creed there and no pilgrims, as a conversion or
                         // a finished desecration leaves it.
                         ("sanctuary-state", SanctuaryStateOf), ("sanctuary-wreck", WreckSanctuary),
                         // creed-set holds "creed|level": this player follows that creed alone (level 0: none at all).
                         // creed-items lists the sanctuary supplies it carries; altar-menu builds the altar's menu.
                         ("creed-set", SetCreed), ("creed-items", _ => CreedItems()), ("altar-menu", _ => AltarMenu()),
                         // creed-standing holds "creed|value" (below 0: this player desecrated that creed once);
                         // corruption holds a value (100: the game desecrates any sanctuary of a creed not its own).
                         ("creed-standing", text => { var q = text.Split('|'); GameStateManager.GetMainPlayer().creedStanding[int.Parse(q[0])] = int.Parse(q[1]); CoopRuntime.Log.Event("smoke_creed_standing", new { creed = int.Parse(q[0]), value = int.Parse(q[1]) }); }),
                         ("corruption", text => { GameStateManager.GetMainPlayer().corruption = int.Parse(text); CoopRuntime.Log.Event("smoke_corruption", new { value = int.Parse(text) }); }),
                         // hop holds "dx,dy,seconds": the player is moved by that much, and back after the seconds (thrown out of an arena).
                         ("hop", Hop),
                         // sanctuary-rest rests at the nearest sanctuary, as choosing to rest there does.
                         ("sanctuary-rest", _ => SanctuaryRest()),
                         // door-open pushes the first closed door anywhere on the map; door-check names a door's sequence.
                         ("door-open", _ => OpenDoor()), ("door-check", CheckDoor),
                         // dev-key presses a test console key (F5..F8); dev-select holds "Kind:name" to jump to.
                         ("dev-key", DevConsole.Press), ("dev-take", _ => DevConsole.TakeCurrent()),
                         ("dev-kind", text =>
                         {
                             if (System.Enum.TryParse(text, out SaltCoop.Core.Dev.FixtureKind kind)) DevConsole.SelectKind(kind);
                         }),
                         ("dev-select", text =>
                         {
                             var parts = text.Split(new[] { ':' }, 2);
                             if (parts.Length == 2 && System.Enum.TryParse(parts[0], out SaltCoop.Core.Dev.FixtureKind kind)) DevConsole.Select(kind, parts[1]);
                         }),
                     })
            {
                if (TryTake(name, out var text)) action(text);
            }
            UpdateFarSwitch();
        }

        /// <summary>
        /// Reads and removes a request file. The smoke script may still be writing it, so a file that is in use is left
        /// for the next frame instead of failing the frame.
        /// </summary>
        private static bool TryTake(string name, out string text)
        {
            text = null;
            var file = Path.Combine(CoopRuntime.Profile.LogDir, name + ".request");
            if (!File.Exists(file)) return false;
            try
            {
                text = File.ReadAllText(file).Trim();
                File.Delete(file);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }

        private const int SmokeCreed = 2;

        private static readonly FieldInfo TriggerList = AccessTools.Field(typeof(ProjectTower.map.triggers.TriggerMgr), "trigger");
        private static readonly FieldInfo TriggerCount = AccessTools.Field(typeof(ProjectTower.map.triggers.TriggerMgr), "totalTriggers");
        private static readonly FieldInfo TriggerSequence = AccessTools.Field(typeof(ProjectTower.map.triggers.Trigger), "seq");
        private static readonly MethodInfo TriggerFire = AccessTools.Method(typeof(ProjectTower.map.triggers.Trigger), "Fire");

        /// <summary>Every door on the map (types 1 and 3) with the name of the sequence it opens.</summary>
        private static IEnumerable<(ProjectTower.map.triggers.Trigger door, string name)> Doors()
        {
            var mgr = MapMgr.map?.triggerMgr;
            var sequences = MapMgr.map?.sequenceMgr?.sequences;
            if (mgr == null || sequences == null) yield break;
            var list = (ProjectTower.map.triggers.Trigger[])TriggerList.GetValue(mgr);
            var count = (int)TriggerCount.GetValue(mgr);
            for (var i = 0; i < count && i < list.Length; i++)
            {
                var t = list[i];
                if (t == null || (t.type != 1 && t.type != 3)) continue;
                var seq = (int)TriggerSequence.GetValue(t);
                if (seq < 0 || seq >= sequences.Length || sequences[seq] == null) continue;
                yield return (t, sequences[seq].name);
            }
        }

        /// <summary>Pushes the first closed door that needs no key, as the player's use button would.</summary>
        private static void OpenDoor()
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null) return;
            foreach (var (door, name) in Doors())
            {
                if (!door.firable || door.key != null || name == null || p.flags.Contains(name)) continue;
                TriggerFire.Invoke(door, new object[] { p });
                CoopRuntime.Log.Event("smoke_door_opened", new { name, firable = door.firable });
                return;
            }
            CoopRuntime.Log.Event("smoke_door_none");
        }

        /// <summary>Whether the doors opening a sequence can still be pushed here.</summary>
        private static void CheckDoor(string name)
        {
            name = name.Trim();
            var doors = Doors().Where(d => d.name == name).ToList();
            CoopRuntime.Log.Event("smoke_door_state", new { name, doors = doors.Count, firable = doors.Any(d => d.door.firable) });
        }

        /// <summary>
        /// Claims the first unclaimed sanctuary for a creed straight in the world record, as a claim would leave it, so
        /// that the sanctuary sync can be checked without walking to one.
        /// </summary>
        private static void SetSanctuary()
        {
            var p = GameStateManager.GetMainPlayer();
            var sanctuaries = MapMgr.sanctuaryMgr?.sanctuaries;
            if (p == null || sanctuaries == null) return;
            for (var i = 0; i < p.sanctuaryCreed.Length && i < sanctuaries.Length; i++)
            {
                if (sanctuaries[i] == null || p.sanctuaryCreed[i] > 0) continue;
                p.sanctuaryCreed[i] = SmokeCreed;
                p.sanctuaryVisitCount[i]++;
                CoopRuntime.Log.Event("smoke_sanctuary_set", new { index = i, creed = SmokeCreed });
                return;
            }
            CoopRuntime.Log.Event("smoke_sanctuary_none");
        }

        private static readonly MethodInfo Refresh = AccessTools.Method(typeof(MapMgr), "SanctuaryRefresh");

        /// <summary>The refresh a rest at a sanctuary does, without walking to one.</summary>
        private static void Rest()
        {
            CoopRuntime.Log.Event("smoke_rest");
            Refresh.Invoke(null, null);
        }

        private const float NearPx = 3200f;

        /// <summary>A player's position: 0 is the host's own character on the host, otherwise a puppet.</summary>
        private static Character PlayerChar(string id)
        {
            var n = byte.Parse(id);
            if (n == CoopRuntime.LocalPlayerId) return GameStateManager.GetMainCharacter();
            return CoopRuntime.Puppets.LiveCharactersById.Where(t => t.id == n).Select(t => t.c).FirstOrDefault();
        }

        private static Character NearestMonster(Character to) => to == null ? null : CharMgr.character
            .Where(c => c != null && c.exists && c.hp > 0f && c.mapIdx > -1 && c.monsterIdx > -1 && c.monsterIdx < MonsterCatalog.catalog.Length)
            .Where(c => MonsterCatalog.catalog[c.monsterIdx].type == 1)
            .Where(c => (c.loc - to.loc).Length() <= NearPx)
            .OrderBy(c => (c.loc - to.loc).LengthSquared())
            .FirstOrDefault();

        /// <summary>Host: half the health of the monster nearest a player, so a later refresh shows whether it was kept.</summary>
        private static void HurtNear(string id)
        {
            var c = NearestMonster(PlayerChar(id));
            if (c == null)
            {
                CoopRuntime.Log.Event("smoke_hurt_none", new { player = id });
                return;
            }
            c.hp = c.stats.GetMaxHP() * 0.5f;
            CoopRuntime.Log.Event("smoke_hurt", new { player = id, mapIdx = c.mapIdx, charIdx = c.ID, hp = c.hp, maxHp = c.stats.GetMaxHP() });
        }

        /// <summary>
        /// Host: the monster nearest a player dies as a trap would kill it (health to zero, the game's own death follows),
        /// credited to that player, so a death far from the host does not hang on how well the test fights.
        /// </summary>
        private static void KillNear(string id)
        {
            var player = PlayerChar(id);
            var c = NearestMonster(player);
            if (c == null)
            {
                CoopRuntime.Log.Event("smoke_killed_none", new { player = id });
                return;
            }
            c.lastHitBy = player.ID;
            c.hp = 0f;
            CoopRuntime.Log.Event("smoke_killed", new { player = id, mapIdx = c.mapIdx, charIdx = c.ID, name = MonsterCatalog.catalog[c.monsterIdx].name });
        }

        /// <summary>Host: the test monster dies the same way, credited to the host.</summary>
        private static void KillSpawned()
        {
            var c = SmokeDriver.Spawned;
            var me = GameStateManager.GetMainCharacter();
            if (c == null || !c.exists || c.hp <= 0f || me == null)
            {
                CoopRuntime.Log.Event("smoke_killed_none", new { player = "spawned" });
                return;
            }
            c.lastHitBy = me.ID;
            c.hp = 0f;
            CoopRuntime.Log.Event("smoke_killed", new { player = "spawned", mapIdx = c.mapIdx, charIdx = c.ID, name = MonsterCatalog.catalog[c.monsterIdx].name });
        }

        /// <summary>Host: removes the monster nearest a player, so a later refresh shows whether it came back.</summary>
        private static void RemoveNear(string id)
        {
            var c = NearestMonster(PlayerChar(id));
            if (c == null)
            {
                CoopRuntime.Log.Event("smoke_removed_none", new { player = id });
                return;
            }
            c.exists = false;
            CoopRuntime.Log.Event("smoke_removed", new { player = id, mapIdx = c.mapIdx, charIdx = c.ID });
        }

        /// <summary>Host: what stands for each map entity now (comma-separated map indices).</summary>
        private static void Probe(string list)
        {
            foreach (var part in list.Split(','))
            {
                var mapIdx = int.Parse(part);
                var live = CharMgr.character.Where(c => c != null && c.exists && c.mapIdx == mapIdx).ToArray();
                var first = live.FirstOrDefault();
                CoopRuntime.Log.Event("smoke_probe", new
                {
                    mapIdx,
                    alive = live.Length,
                    charIdx = first?.ID ?? -1,
                    hp = first?.hp ?? 0f,
                    maxHp = first?.stats.GetMaxHP() ?? 0f,
                });
            }
        }

        private const float FarSwitchMinPx = 2500f, FarSwitchReachPx = 800f;
        private const double FarSwitchWaitSeconds = 10;
        private static double _farUntil = -1;

        /// <summary>Moves the local character to the nearest switch that is not loaded here, then pulls it once it appears.</summary>
        private static void GoToFarSwitch()
        {
            var me = GameStateManager.GetMainCharacter();
            if (me == null) return;
            var segs = MapMgr.map.layer[MapEntityLayer].seg;
            var target = Enumerable.Range(0, segs.Length)
                .Where(i => segs[i] != null && !PulledAlready(i))
                .Select(i => (seg: segs[i], idx: MonsterCatalog.GetIdxFromString(segs[i].texture)))
                .Where(t => t.idx > -1 && MonsterCatalog.catalog[t.idx].type == TypeSwitch && MonsterCatalog.catalog[t.idx].flags != FlagsRuneDevice)
                .Select(t => t.seg.loc)
                .Where(loc => (loc - me.loc).Length() > FarSwitchMinPx)
                .OrderBy(loc => (loc - me.loc).LengthSquared())
                .Cast<Microsoft.Xna.Framework.Vector2?>()
                .FirstOrDefault();
            if (target == null)
            {
                CoopRuntime.Log.Event("smoke_world_mark_none");
                return;
            }
            me.loc = target.Value;
            me.traj = Microsoft.Xna.Framework.Vector2.Zero;
            _farUntil = _now + FarSwitchWaitSeconds;
            CoopRuntime.Log.Event("smoke_far_switch", new { x = target.Value.X, y = target.Value.Y });
        }

        /// <summary>A map entity whose script names a flag the world already has (its switch was pulled).</summary>
        private static bool PulledAlready(int i)
        {
            var p = GameStateManager.GetMainPlayer();
            var script = MapMgr.entityScript != null && i < MapMgr.entityScript.Length ? MapMgr.entityScript[i].script : null;
            return p != null && script != null && script.Any(line => line != null && line.Length > 1 && p.flags.Contains(line[1]));
        }

        private static void UpdateFarSwitch()
        {
            if (_farUntil < 0) return;
            var me = GameStateManager.GetMainCharacter();
            var s = PullableSwitches().FirstOrDefault();
            if (me != null && s != null && (s.loc - me.loc).Length() <= FarSwitchReachPx)
            {
                _farUntil = -1;
                MarkNearestSwitch();
            }
            else if (_now > _farUntil)
            {
                _farUntil = -1;
                CoopRuntime.Log.Event("smoke_world_mark_none");
            }
        }

        private const int MapEntityLayer = 19;

        private static void Give(SaltCoop.Core.LaunchOptions o)
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null) return;
            if (o.SmokeGiveSalt != null)
            {
                p.salt += o.SmokeGiveSalt.Value;
                CoopRuntime.Log.Event("smoke_salt_given", new { amount = o.SmokeGiveSalt.Value, salt = p.salt });
            }
            if (o.SmokeGiveItem != null) GiveItems(p, o.SmokeGiveItem);
        }

        private static readonly MethodInfo InvAdd = AccessTools.Method(typeof(PlayerInv), "Add");
        private static readonly MethodInfo HasKey = AccessTools.Method(typeof(PlayerInv), "HasKey");

        private static void GiveItems(Player p, string names)
        {
            foreach (var name in names.Split(','))
            {
                var loot = new InvLoot();
                loot.InitFromName(name);
                var slot = (int)InvAdd.Invoke(p.playerInv, new object[] { loot, true, 1 });
                CoopRuntime.Log.Event("smoke_item_given", new { name, slot });
            }
        }

        private static readonly MethodInfo CheckInteraction = AccessTools.Method(typeof(CharCols), "CheckInteraction");

        /// <summary>A request placed the player for a scene (dev-near, use-near): the unattended patrol stops.</summary>
        public static bool Staged { get; private set; }

        /// <summary>Test builds (smoke request jump-on): the local player jumps on the spot, again as soon as it lands.</summary>
        public static bool Jumping { get; private set; }

        /// <summary>The animations of a monster whose frames fire any of these triggers (a part's index is 1000 + trigger).</summary>
        private static string[] AnimsWithTrigs(MonsterDef def, params int[] trigs)
        {
            var cd = ProjectTower.character.def.CharDefMgr.charDefList[def.defIdx];
            var found = new List<string>();
            foreach (var a in cd.animation)
            {
                if (a?.keyFrame == null) continue;
                foreach (var k in a.keyFrame)
                {
                    if (k == null || k.frameRef < 0 || k.frameRef >= cd.frame.Length || cd.frame[k.frameRef]?.part == null) continue;
                    if (cd.frame[k.frameRef].part.Any(part => trigs.Contains(part.idx - 1000)))
                    {
                        found.Add(a.name + ":" + string.Join(",", cd.frame[k.frameRef].part.Select(part => part.idx - 1000).Where(trigs.Contains).Distinct()));
                        break;
                    }
                }
            }
            return found.ToArray();
        }

        /// <summary>
        /// Every kind of monster placed on this map: how many, its kind, whether the host sends it to guests, and what its
        /// frames can do (grab, summon); and which map sequences carry a boss's flag (a door opened by its death).
        /// </summary>
        private static void MonsterList()
        {
            var segs = MapMgr.map?.layer?[19]?.seg;
            if (segs == null) return;
            var placed = new Dictionary<int, int>();
            foreach (var seg in segs)
            {
                var idx = seg == null ? -1 : MonsterCatalog.GetIdxFromString(seg.texture);
                if (idx >= 0) placed[idx] = placed.TryGetValue(idx, out var n) ? n + 1 : 1;
            }
            for (var i = 0; i < MonsterCatalog.catalog.Length; i++)
            {
                var d = MonsterCatalog.catalog[i];
                if (d == null) continue;
                placed.TryGetValue(i, out var count);
                CoopRuntime.Log.Event("monster_kind", new
                {
                    name = d.name, placed = count, type = d.type, flags = d.flags, ai = d.ai, giant = d.giant, hp = d.hp,
                    replicated = SaltCoop.Patches.MirrorPatches.IsReplicatedType(d),
                    grabs = AnimsWithTrigs(d, 186, 199, 200), summons = AnimsWithTrigs(d, 98, 99, 100, 101, 102, 103, 117, 174, 179, 202),
                });
            }
            var seqs = MapMgr.map?.sequenceMgr?.sequences;
            var bossFlags = DevFixtures.Read().Where(f => f.fixture.Kind == SaltCoop.Core.Dev.FixtureKind.Boss).Select(f => f.fixture.Name.Split(' ').Last()).ToList();
            CoopRuntime.Log.Event("boss_sequences", new { names = seqs == null ? null : seqs.Where(q => q != null && bossFlags.Contains(q.name)).Select(q => q.name).ToArray() });
        }

        /// <summary>Every boss on the map: where it stands, whether it is beaten, what its monster can do; and every arena.</summary>
        private const int DeadlyGround = 4;

        /// <summary>The map's deadly ground cells (a pit's floor: landing on one kills) around a point, as cell tops.</summary>
        private static List<Microsoft.Xna.Framework.Vector2> DeadlyCells(Microsoft.Xna.Framework.Vector2 at, float halfW, float halfH)
        {
            var found = new List<Microsoft.Xna.Framework.Vector2>();
            var map = MapMgr.map;
            if (map?.col == null) return found;
            for (var cx = System.Math.Max(0, (int)((at.X - halfW) / 64f)); cx <= (int)((at.X + halfW) / 64f) && cx < map.xUnits; cx++)
            {
                for (var cy = System.Math.Max(1, (int)((at.Y - halfH) / 32f)); cy <= (int)((at.Y + halfH) / 32f) && cy < map.yUnits; cy++)
                {
                    if (map.col[cx, cy].col == DeadlyGround && map.col[cx, cy - 1].col == 0) found.Add(new Microsoft.Xna.Framework.Vector2(cx * 64f + 32f, cy * 32f));
                }
            }
            return found;
        }

        /// <summary>
        /// Test builds (smoke request pit-fall): the local player is put a little above the nearest pit floor and falls
        /// onto it, as a player knocked or stepping into a pit does; the game kills it there.
        /// </summary>
        private static void PitFall()
        {
            var me = GameStateManager.GetMainCharacter();
            if (me == null) return;
            var pits = DeadlyCells(me.loc, 4000f, 2500f);
            if (pits.Count == 0)
            {
                CoopRuntime.Log.Event("smoke_pit", new { found = false });
                return;
            }
            var pit = pits.OrderBy(v => Microsoft.Xna.Framework.Vector2.Distance(v, me.loc)).First();
            var from = me.loc;
            me.loc = pit + new Microsoft.Xna.Framework.Vector2(0f, -200f);
            me.traj = new Microsoft.Xna.Framework.Vector2(0f, 600f);
            me.state = 1;
            Staged = true;
            CoopRuntime.Log.Event("smoke_pit", new { found = true, x = pit.X, y = pit.Y, fromX = from.X, fromY = from.Y, arena = MapMgr.map.triggerMgr.GetActiveArenaIdx(pit, false) });
        }

        private static void BossList()
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null) return;
            foreach (var f in DevFixtures.Read().Where(f => f.fixture.Kind == SaltCoop.Core.Dev.FixtureKind.Boss))
            {
                var texture = f.fixture.Name.Split(' ')[0];
                var idx = MonsterCatalog.GetIdxFromString(texture);
                var def = idx >= 0 ? MonsterCatalog.catalog[idx] : null;
                var anims = def == null ? null : ProjectTower.character.def.CharDefMgr.charDefList[def.defIdx].animation
                    .Where(a => a != null).Select(a => a.name).Where(n => n == "stagger" || n == "downed" || n == "impaled" || n == "crushedin" || n == "devour").ToArray();
                CoopRuntime.Log.Event("boss_fixture", new
                {
                    name = f.fixture.Name, x = f.fixture.X, y = f.fixture.Y, beaten = p.flags.Contains(f.fixture.Name.Split(' ').Last()),
                    ai = def?.ai, type = def?.type, defFlags = def?.flags, giant = def?.giant, hp = def?.hp, anims,
                    grabs = def == null ? null : AnimsWithTrigs(def, 186, 199, 200),
                    summons = def == null ? null : AnimsWithTrigs(def, 98, 99, 100, 101, 102, 103, 117, 174, 179, 202),
                });
            }
            var arenas = MapMgr.map?.triggerMgr?.arena;
            for (var i = 0; arenas != null && i < arenas.Length; i++)
            {
                var a = arenas[i];
                if (a == null) continue;
                CoopRuntime.Log.Event("boss_arena", new
                {
                    idx = i, x = a.GetLoc().X, y = a.GetLoc().Y, bossCount = a.bossCount, flags = a.bossFlag.Take(a.bossCount).ToArray(),
                    halfW = a.GetScale().X, halfH = a.GetScale().Y, deadly = DeadlyCells(a.GetLoc(), a.GetScale().X + 640f, a.GetScale().Y + 1600f).Count,
                    monsters = a.bossMonsterIdx.Take(a.bossCount).Select(m => m >= 0 && m < MonsterCatalog.catalog.Length ? MonsterCatalog.catalog[m].name : null).ToArray(),
                });
            }
        }

        private static void DevNear(string text)
        {
            Staged = true;
            var parts = text.Split('|');
            if (!System.Enum.TryParse(parts[0], out SaltCoop.Core.Dev.FixtureKind kind)) return;
            var sackOnly = parts.Length > 1 && parts[1] == "sack";
            var me = GameStateManager.GetMainCharacter();
            var p = GameStateManager.GetMainPlayer();
            if (me == null || p == null) return;
            // A boss has no reset flags; its name ends with its flag, set once it is beaten.
            string FlagOf((SaltCoop.Core.Dev.Fixture fixture, string[] resetFlags) f) =>
                f.resetFlags?[0] ?? (f.fixture.Kind == SaltCoop.Core.Dev.FixtureKind.Boss ? f.fixture.Name.Split(' ').Last() : null);
            var best = DevFixtures.Read()
                .Where(f => f.fixture.Kind == kind && FlagOf(f) != null && !p.flags.Contains(FlagOf(f))
                    && (f.resetFlags == null || !f.resetFlags.Any(p.flags.Contains))
                    && (!sackOnly || DevFixtures.SackItems.Contains(f.fixture.Name)))
                .OrderBy(f => (new Microsoft.Xna.Framework.Vector2(f.fixture.X, f.fixture.Y) - me.loc).Length())
                .FirstOrDefault();
            if (best.fixture == null)
            {
                CoopRuntime.Log.Event("smoke_dev_near", new { kind = kind.ToString(), found = false });
                return;
            }
            DevConsole.Select(kind, best.fixture.Name);
            CoopRuntime.Log.Event("smoke_dev_near", new { kind = kind.ToString(), found = true, name = best.fixture.Name, flag = FlagOf(best), x = best.fixture.X, y = best.fixture.Y });
        }

        // The player is put beside the chest or onto the pickup first and presses Use once landed: the game only lets a
        // player who stands on the ground open or pick up.
        private const double LandSeconds = 0.5;
        private static double _useAt = -1;
        private static string _useTarget;

        private static void UseNear()
        {
            Staged = true;
            var me = GameStateManager.GetMainCharacter();
            if (me == null) return;
            Character box = null;
            var bestBox = 600f;
            foreach (var c in CharMgr.character)
            {
                if (c == null || !c.exists || c.monsterIdx < 0 || c.monsterIdx >= MonsterCatalog.catalog.Length) continue;
                // A chest or sack (type 2), or a monster hiding as a chest (type 8, a mimic).
                var boxType = MonsterCatalog.catalog[c.monsterIdx].type;
                if ((boxType != 2 && boxType != 8) || c.anim.animName != "chest") continue;
                var d = (c.loc - me.loc).Length();
                if (d < bestBox)
                {
                    bestBox = d;
                    box = c;
                }
            }
            string target;
            if (box != null)
            {
                // A chest opens only from the side it faces; a sack from either side; a mimic (type 8) the other way round,
                // as PlayerPrompts.CheckOpenChest has it.
                var boxDef = MonsterCatalog.catalog[box.monsterIdx];
                var fromLeft = boxDef.flags == 4 || box.face == (boxDef.type == 8 ? 0 : 1);
                Place(me, new Microsoft.Xna.Framework.Vector2(box.loc.X + (fromLeft ? -60f : 60f), box.loc.Y));
                target = "box:" + (box.flag ?? MonsterCatalog.catalog[box.monsterIdx].name);
            }
            else
            {
                // Nothing to open: walk over to the nearest pickup, a flagged (fixed) one first.
                var pickups = MapMgr.pickupMgr?.pickup;
                ProjectTower.map.pickups.Pickup near = null;
                var bestPickup = 600f;
                foreach (var pk in pickups ?? new ProjectTower.map.pickups.Pickup[0])
                {
                    if (pk == null || !pk.exists) continue;
                    var d = (pk.loc - me.loc).Length() - (pk.flag != null ? 1000f : 0f);
                    if (d < bestPickup)
                    {
                        bestPickup = d;
                        near = pk;
                    }
                }
                if (near != null) Place(me, new Microsoft.Xna.Framework.Vector2(near.loc.X, CharCols.GetGround(near.loc)));
                target = near == null ? null : "pickup:" + (near.flag ?? "-");
            }
            _useTarget = target;
            _useAt = _now + LandSeconds;
        }

        private static void UseNow()
        {
            _useAt = -1;
            var me = GameStateManager.GetMainCharacter();
            if (me == null) return;
            // What the game's own reach test (PickupMgr.GetPickup) sees, in the order it looks.
            var reach = (MapMgr.pickupMgr?.pickup ?? new ProjectTower.map.pickups.Pickup[0])
                .Where(pk => pk != null && pk.exists && pk.loc.Y < me.loc.Y + 64f && pk.loc.Y > me.loc.Y - 64f && System.Math.Abs(pk.loc.X - me.loc.X) < 120f)
                .Select(pk => pk.flag ?? "-").ToArray();
            var used = (bool)CheckInteraction.Invoke(null, new object[] { me });
            CoopRuntime.Log.Event("smoke_use", new { target = _useTarget, used, x = me.loc.X, y = me.loc.Y, state = me.state, anim = me.anim.animName, grabbing = me.grabbing, reach });
        }

        private static void Place(Character me, Microsoft.Xna.Framework.Vector2 at)
        {
            me.loc = at;
            me.traj = Microsoft.Xna.Framework.Vector2.Zero;
            me.update.lastGroundedLoc = at;
        }

        private static readonly MethodInfo RefreshChar = AccessTools.Method(typeof(ProjectTower.sanctuary.Sanctuary), "RefreshChar");

        private static void SanctuaryRest()
        {
            var p = GameStateManager.GetMainPlayer();
            var me = GameStateManager.GetMainCharacter();
            var all = MapMgr.sanctuaryMgr?.sanctuaries;
            if (p == null || me == null || all == null) return;
            var nearest = all.Where(s => s != null).OrderBy(s => (s.loc - me.loc).Length()).FirstOrDefault();
            if (nearest == null) return;
            CoopRuntime.Log.Event("smoke_sanctuary_rest", new { x = nearest.loc.X, y = nearest.loc.Y });
            RefreshChar.Invoke(nearest, new object[] { p });
        }

        private static int _spectateStep;

        private static bool _overkill;

        /// <summary>attack-on: from now on the test input attacks, as --smoke-attack does from the start.</summary>
        public static bool AttackOn { get; private set; }

        /// <summary>
        /// god-overkill: the game's god mode on, and the local player takes one blow far above its full health, as a big
        /// boss blow does: dealt after the player's own update (where god mode fills its health) and filled again on the next.
        /// </summary>
        private static void GodOverkill()
        {
            ProjectTower.debug.DebugMgr.godMode = true;
            _overkill = true;
        }

        /// <summary>CharUpdate.Update postfix (smoke tests): the pending overkill lands on the local player.</summary>
        public static void OverkillPostfix(Character ___c)
        {
            if (!_overkill || !ReferenceEquals(___c, GameStateManager.GetMainCharacter())) return;
            _overkill = false;
            ___c.hp -= ___c.stats.GetMaxHP() * 3f;
            CoopRuntime.Log.Event("smoke_overkill", new { hp = ___c.hp, god = ProjectTower.debug.DebugMgr.godMode });
        }

        /// <summary>spectate-step holds "left" or "right": a dead player in a boss fight steps to the teammate before or after.</summary>
        private static void SpectateStep(string text) => _spectateStep = text == "left" ? -1 : 1;

        public static bool TakeSpectateStep(int direction)
        {
            if (_spectateStep != direction) return false;
            _spectateStep = 0;
            return true;
        }

        private static double _walkUntil = -1;
        private static bool _walkRight;

        private static void Walk(string text)
        {
            var parts = text.Split(' ');
            if (parts.Length != 2 || !double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds)) return;
            Staged = true;
            _walkRight = parts[0] == "right";
            _walkUntil = _now + seconds;
            CoopRuntime.Log.Event("smoke_walk", new { right = _walkRight, seconds });
        }

        private static void SetCreed(string text)
        {
            var p = GameStateManager.GetMainPlayer();
            var q = text.Split('|');
            if (p == null || q.Length != 2) return;
            for (var i = 0; i < p.creedLevel.Length; i++) p.creedLevel[i] = 0;
            var creed = int.Parse(q[0]);
            p.creedLevel[creed] = int.Parse(q[1]);
            CoopRuntime.Log.Event("smoke_creed_set", new { creed, level = p.creedLevel[creed] });
        }

        private static void CreedItems()
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null) return;
            var items = p.playerInv.inventory.Where(i => i != null && i.sanctuaryConsumableCreed > 0).ToList();
            CoopRuntime.Log.Event("smoke_creed_items", new
            {
                names = items.Select(i => i.name).ToArray(), counts = items.Select(i => i.count).ToArray(),
                creeds = items.Select(i => i.sanctuaryConsumableCreed).ToArray(),
            });
        }

        private static void AltarMenu()
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null) return;
            var menu = (ProjectTower.player.dialog.levels.IconMain)p.dialog.menuMgr.menuLevel[4];
            menu.Init(p);
            CoopRuntime.Log.Event("smoke_altar_menu", new
            {
                items = menu.item.Length,
                joinCreed = (bool)AccessTools.Field(typeof(ProjectTower.player.dialog.levels.IconMain), "longMenu").GetValue(menu),
                apostate = (bool)AccessTools.Field(typeof(ProjectTower.player.dialog.levels.IconMain), "aposMenu").GetValue(menu),
            });
        }

        private static readonly MethodInfo SanctuaryIn = AccessTools.Method(typeof(ProjectTower.sanctuary.SanctuaryMgr), "GetSanctuaryIn", new[] { typeof(Character) });
        private static readonly MethodInfo SanctuaryBuy = AccessTools.Method(typeof(ProjectTower.sanctuary.SanctuaryMgr), "GetSanctuaryBuy");

        private static void SanctuaryStateOf(string text)
        {
            var p = GameStateManager.GetMainPlayer();
            var index = int.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            var sanctuary = MapMgr.sanctuaryMgr?.sanctuaries?[index];
            if (p == null || sanctuary == null) return;
            int chars = 0, orphans = 0, visitors = 0;
            for (var i = 0; i < CharMgr.maxChars; i++)
            {
                var c = CharMgr.character[i];
                if (!c.exists || c.sanctuaryIdx != index || c.playerIdx > -1) continue;
                // With Steam running the game itself sends in visitors: other players' characters from the
                // leaderboards (SteamServiceMgr), who pray, talk and leave. Each machine has its own.
                if (MonsterCatalog.catalog[c.monsterIdx].name == "hero")
                {
                    visitors++;
                    continue;
                }
                chars++;
                var slotted = false;
                foreach (var slot in sanctuary.sanctuaryChar) slotted |= slot.charIdx == c.ID;
                if (!slotted) orphans++;
            }
            CoopRuntime.Log.Event("smoke_sanctuary_state", new
            {
                index, creed = p.sanctuaryCreed[index], live = sanctuary.creed, visits = p.sanctuaryVisitCount[index],
                pilgrims = new[] { p.sanctuaryPilgrim[index, 0], p.sanctuaryPilgrim[index, 1], p.sanctuaryPilgrim[index, 2], p.sanctuaryPilgrim[index, 3] },
                chars, orphans, visitors, desecration = sanctuary.desecrationFrame,
                inside = (int)SanctuaryIn.Invoke(MapMgr.sanctuaryMgr, new object[] { GameStateManager.GetMainCharacter() }),
                altarX = sanctuary.loc.X, altarY = sanctuary.loc.Y,
                // What the altar offers this player right now (8: rest and the altar menu).
                buy = (int)SanctuaryBuy.Invoke(MapMgr.sanctuaryMgr, new object[] { p, index }),
                standing = sanctuary.creed >= 0 && sanctuary.creed < p.creedStanding.Length ? p.creedStanding[sanctuary.creed] : 0,
                corruption = p.corruption,
            });
        }

        private static void WreckSanctuary(string text)
        {
            var p = GameStateManager.GetMainPlayer();
            var parts = text.Split('|');
            if (p == null || parts.Length != 2) return;
            var index = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
            p.sanctuaryCreed[index] = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            for (var k = 0; k < 4; k++) p.sanctuaryPilgrim[index, k] = 0;
            CoopRuntime.Log.Event("smoke_sanctuary_wrecked", new { index, creed = p.sanctuaryCreed[index] });
        }

        /// <summary>At the title screen: title-load holds a slot to open, as picking it in the menu does.</summary>
        public static void PollTitleRequests()
        {
            // A new character on request, for runs that time a guest's coming in against what the host is doing.
            var make = Path.Combine(CoopRuntime.Profile.LogDir, "new-character.request");
            if (File.Exists(make))
            {
                File.Delete(make);
                NewCharacterJoin.SmokeAsked = true;
            }
            var file = Path.Combine(CoopRuntime.Profile.LogDir, "title-load.request");
            if (!File.Exists(file)) return;
            var text = File.ReadAllText(file).Trim();
            File.Delete(file);
            // "N alone": a guest opens the slot with no host about, as a player picking a save at the title may.
            var parts = text.Split(' ');
            LoadAlone = parts.Length > 1 && parts[1] == "alone";
            WorldEntry.RequestAutoload(int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture));
        }

        /// <summary>Test builds: the save asked for at the title is opened even without a host's world.</summary>
        public static bool LoadAlone { get; private set; }

        private static void HireLocal()
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null) return;
            // NPCStore "hire": open the hire menu (dialog menu level 19) and start it.
            p.dialog.menuMgr.DoLevelTrans(19);
            if (p.dialog.menuMgr.curLev == 19 || p.dialog.menuMgr.transLevel == 19)
                ((ProjectTower.player.dialog.levels.HireMenu)p.dialog.menuMgr.menuLevel[19]).Init(p);
            CoopRuntime.Log.Event("smoke_hire_local", new { menuLevel = p.dialog.menuMgr.transLevel == 19 ? 19 : p.dialog.menuMgr.curLev, coopIdx = GameStateManager.coopPlayerIdx });
        }

        private static double _hopBackAt = -1;
        private static Microsoft.Xna.Framework.Vector2 _hopFrom;

        private static void Hop(string text)
        {
            var me = GameStateManager.GetMainCharacter();
            var parts = text.Split(',');
            if (me == null || parts.Length != 3) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            _hopFrom = me.loc;
            me.loc += new Microsoft.Xna.Framework.Vector2(float.Parse(parts[0], inv), float.Parse(parts[1], inv));
            me.traj = Microsoft.Xna.Framework.Vector2.Zero;
            _hopBackAt = _now + double.Parse(parts[2], inv);
            CoopRuntime.Log.Event("smoke_hop", new { x = me.loc.X, y = me.loc.Y, back = false });
        }

        private static void HopBack()
        {
            _hopBackAt = -1;
            var me = GameStateManager.GetMainCharacter();
            if (me == null) return;
            me.loc = _hopFrom;
            me.traj = Microsoft.Xna.Framework.Vector2.Zero;
            CoopRuntime.Log.Event("smoke_hop", new { x = me.loc.X, y = me.loc.Y, back = true });
        }

        /// <summary>True while a walk request runs; right is its direction.</summary>
        public static bool Walking(out bool right)
        {
            right = _walkRight;
            return _now < _walkUntil;
        }

        private static readonly MethodInfo GiveItem = AccessTools.Method(typeof(ProjectTower.player.dialog.NPCDialogCatalog), "GiveItem");

        private static void NpcGift(string item)
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null || string.IsNullOrEmpty(item)) return;
            GiveItem.Invoke(null, new object[] { p, item });
            CoopRuntime.Log.Event("smoke_npc_gift", new { item, dialog = p.dialog?.dialogCatIdx ?? -1, node = p.dialog?.dialogCatNodeIdx ?? -1 });
        }

        private static bool _airTrace;
        private static double _airTraceAt;

        private static Character NearestMirror()
        {
            var me = GameStateManager.GetMainCharacter();
            var mirrors = CoopRuntime.Mirrors;
            if (me == null || mirrors == null) return null;
            return mirrors.LiveCharacters.OrderBy(c => (c.loc - me.loc).LengthSquared()).FirstOrDefault();
        }

        private static void FakeBlow(string text)
        {
            var c = NearestMirror();
            if (c == null || !CoopRuntime.Mirrors.TryGetNetId(c, out var netId)) return;
            var parts = text.Split(',');
            var flags = int.Parse(parts[0]);
            var damage = new float[SaltCoop.Core.Protocol.HitReport.DamageCount];
            damage[0] = parts.Length > 1 ? float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) : 1f;
            var me = GameStateManager.GetMainCharacter();
            CoopRuntime.SendHit(new SaltCoop.Core.Protocol.HitReport(CoopRuntime.LocalPlayerId, netId, damage, 999f, (sbyte)(c.loc.X >= me.loc.X ? 1 : -1), 0f, 0, 5, flags, c.loc.X, c.loc.Y - 50f));
            CoopRuntime.Log.Event("smoke_fake_blow", new { netId, flags });
        }

        private static void AirTrace(double now)
        {
            if (!_airTrace || now - _airTraceAt < 0.1) return;
            _airTraceAt = now;
            var c = CoopRuntime.IsHost ? SmokeDriver.Spawned : NearestMirror();
            if (c == null) return;
            CoopRuntime.Log.Event("smoke_air", new
            {
                y = c.loc.Y, x = c.loc.X, trajY = c.traj.Y, c.state, anim = c.anim.animName, juggle = c.update.airJuggleFrame, c.grabbedBy, c.floating, c.hp, c.exists,
            });
        }

        private static readonly MethodInfo AddNamedCharacter = AccessTools.Method(typeof(CharMgr), "AddCharacter",
            new[] { typeof(string), typeof(Microsoft.Xna.Framework.Vector2), typeof(int), typeof(int), typeof(int) });
        private static readonly MethodInfo NpcActivate = AccessTools.Method(typeof(ProjectTower.player.dialog.NPCDialogCatalog), "Activate");

        private static void NpcSpawn(string monster)
        {
            var c = GameStateManager.GetMainCharacter();
            if (c == null || string.IsNullOrEmpty(monster)) return;
            var idx = (int)AddNamedCharacter.Invoke(null, new object[] { monster, c.loc + new Microsoft.Xna.Framework.Vector2(120f, 0f), 0, -1, 0 });
            var made = idx > -1 ? CharMgr.character[idx] : null;
            CoopRuntime.Log.Event("smoke_npc_spawned", new { monster, npc = made?.npcIdx ?? -1, dialog = made != null ? NpcTalks.DialogOf(made) : -1, charIdx = idx });
        }

        private static Character NearestStoryNpc()
        {
            var me = GameStateManager.GetMainCharacter();
            if (me == null) return null;
            return CharMgr.character.Where(c => c != null && c.exists && c.npcIdx > -1 && c.sanctuaryIdx < 0)
                .OrderBy(c => (c.loc - me.loc).LengthSquared()).FirstOrDefault();
        }

        private static void NpcTalk()
        {
            var p = GameStateManager.GetMainPlayer();
            var npc = NearestStoryNpc();
            if (p != null && npc != null) NpcActivate.Invoke(null, new object[] { p, npc.ID });
            CoopRuntime.Log.Event("smoke_npc_talk", new { charIdx = npc?.ID ?? -1 });
        }

        private static void NpcStab()
        {
            var p = GameStateManager.GetMainPlayer();
            if (p != null) ProjectTower.player.dialog.NPCStore.DoCaptainStabbing(p);
        }

        private static void NpcNear()
        {
            var npc = NearestStoryNpc();
            CoopRuntime.Log.Event("smoke_npc_near", new
            {
                charIdx = npc?.ID ?? -1,
                dialog = NpcTalks.DialogOf(npc),
                x = npc?.loc.X ?? 0f,
                y = npc?.loc.Y ?? 0f,
                hp = npc?.hp ?? 0f,
                dying = npc?.dyingFrame ?? 0f,
                grabbedBy = npc?.grabbedBy ?? -1,
                ethereal = npc?.ethereal ?? false,
                marauders = CharMgr.character.Count(c => c != null && c.exists && MonsterEdit.monsters.MonsterCatalog.catalog[c.monsterIdx].name == "marauder"),
            });
        }

        private static void NpcEnd()
        {
            var p = GameStateManager.GetMainPlayer();
            if (p != null) ProjectTower.player.dialog.NPCDialogCatalog.KillDialog(p);
        }

        private static void NpcState()
        {
            var p = GameStateManager.GetMainPlayer();
            CoopRuntime.Log.Event("smoke_npc_state", new
            {
                talking = p != null && (p.dialog.active || p.dialog.menuMgr.active),
                dialog = p?.dialog.dialogCatIdx ?? -1,
                ending = GameStateManager.endGameMusicFrame > 0f,
            });
        }

        private static void NpcStoreScript(string script)
        {
            var p = GameStateManager.GetMainPlayer();
            if (p != null) ProjectTower.player.dialog.NPCStore.DoStore(p, new[] { script });
        }

        /// <summary>Host: the test monster carries this item under this flag, as a named enemy of the map does.</summary>
        private static void Carry(string text)
        {
            var parts = text.Split('|');
            var c = SmokeDriver.Spawned;
            if (parts.Length != 2 || c == null || !c.exists) return;
            c.drops = new[] { parts[0] };
            c.flag = parts[1];
            var check = new InvLoot();
            check.InitFromName(parts[0]);
            CoopRuntime.Log.Event("smoke_carry", new { item = parts[0], flag = parts[1], known = check.catalogIdx > -1 });
        }

        private static readonly AccessTools.FieldRef<Player, Player.SaltAdd[]> SaltAdds = AccessTools.FieldRefAccess<Player, Player.SaltAdd[]>("saltAdd");

        private static void AltarTravel()
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null) return;
            var menu = (ProjectTower.player.dialog.levels.IconMain)p.dialog.menuMgr.menuLevel[4];
            menu.Init(p);
            var texts = menu.item.Select(i => i.str[0].ToString()).ToArray();
            var at = System.Array.FindIndex(texts, t => t.StartsWith("Travel to ") || t.StartsWith("\u4f20\u9001\u5230 "));
            CoopRuntime.Log.Event("smoke_altar_travel", new { items = texts, at });
            if (at < 0) return;
            menu.selected = at;
            menu.Select(p);
        }

        // Exercise the original method and its network postfix without requiring a particular character build.
        private static void CastPrayer(string text)
        {
            var me = GameStateManager.GetMainCharacter();
            var aura = AccessTools.TypeByName("ProjectTower.particles.particles.magic.HealAura");
            var particle = new ProjectTower.particles.Particle(0, 0) { flags = int.Parse(text), owner = me.ID, loc = me.loc };
            AccessTools.Method(aura, "CastPrayer").Invoke(System.Activator.CreateInstance(aura, true),
                new object[] { particle, GameStateManager.GetMainPlayer() });
        }

        // Test profile only. Equip the game's actual prayer and start its normal chant, including the slot gate.
        internal static void EquipProbeSword(Character me)
        {
            var p = GameStateManager.GetMainPlayer();
            var sword = LootEdit.loot.LootCatalog.category[0].loot.First(l => l?.name?.StartsWith("sword_") == true && (int)AccessTools.Method(typeof(PlayerStats), "Equippable").Invoke(p.stats, new object[] { l, -1 }) == 2);
            var eq = me.equipment;
            if (eq.loadout[eq.loadoutIdx, 0].catalogIdx != System.Array.IndexOf(LootEdit.loot.LootCatalog.category[0].loot, sword))
            {
                var item = new InvLoot();
                item.InitFromName(sword.name);
                var slot = (int)InvAdd.Invoke(p.playerInv, new object[] { item, true, 1 });
                eq.loadout[eq.loadoutIdx, 0].SetFromInventory(slot, me);
            }
            eq.twoHanded[eq.loadoutIdx] = false;
            CoopRuntime.Log.Event("probe_weapon", new { sword.name });
        }

        private static void ChantRescue()
        {
            var me = GameStateManager.GetMainCharacter();
            var p = GameStateManager.GetMainPlayer();
            var spell = LootEdit.loot.LootCatalog.category[5].loot.First(l => l != null && l.type == 5 && l.flags == 42);
            var item = new InvLoot();
            item.InitFromName(spell.name);
            var slot = (int)InvAdd.Invoke(p.playerInv, new object[] { item, true, 1 });
            var equipment = me.equipment;
            equipment.incantation[0].SetFromInventory(slot, me);
            equipment.selectedUseRow = 1;
            equipment.selIncantation = 0;
            var original = p.stats.itemClass[25];
            try
            {
                // Keep attack stagger out of the staged chant check.
                me.etherealFrame = 2f;
                p.stats.itemClass[25] = (int)spell.values[0];
                me.update.items.StartUseItem();
                CoopRuntime.Log.Event("smoke_rescue_chant", new { anim = me.anim.animName, eligible = BossFights.CanRescue });
            }
            finally { p.stats.itemClass[25] = original; }
        }

        private static double _watchUntil = -1;
        private static float _watchFloor;
        private static readonly Dictionary<byte, (int frames, int below, float lowest, float highest)> Watched = new Dictionary<byte, (int, int, float, float)>();

        private static void PuppetWatch()
        {
            if (CoopRuntime.Puppets == null) return;
            foreach (var (id, c) in CoopRuntime.Puppets.LiveCharactersById)
            {
                var w = Watched.TryGetValue(id, out var known) ? known : (0, 0, float.MinValue, float.MaxValue);
                // Down is the bigger number.
                Watched[id] = (w.Item1 + 1, w.Item2 + (c.loc.Y > _watchFloor + 2f ? 1 : 0), System.Math.Max(w.Item3, c.loc.Y), System.Math.Min(w.Item4, c.loc.Y));
            }
            if (_now < _watchUntil) return;
            _watchUntil = -1;
            foreach (var w in Watched)
                CoopRuntime.Log.Event("puppet_watch", new { id = (int)w.Key, w.Value.frames, w.Value.below, w.Value.lowest, w.Value.highest, floor = _watchFloor });
        }

        private static void PauseOpen()
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null) return;
            p.playerInv.active = true;
            p.playerInv.pickMode = 0;
            p.playerInv.selCategory = 9;
            p.playerInv.invPicker.Activate(26, null);
            p.menuMgr.curLev = 17;
            p.menuMgr.transMode = 2;
            p.menuMgr.transFrame = 0.1f;
            p.menuMgr.menuLevel[17].alpha = 0f;
            CoopRuntime.Log.Event("smoke_pause_open");
        }

        private static void PauseTravel()
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null) return;
            var menu = p.menuMgr.menuLevel[17];
            var texts = menu.item.Select(i => i.str[0].ToString()).ToArray();
            var at = System.Array.FindIndex(texts, t => t.StartsWith("Travel to ") || t.StartsWith("\u4f20\u9001\u5230 "));
            CoopRuntime.Log.Event("smoke_pause_travel", new { items = texts, at, open = p.playerInv.active });
            if (at < 0) return;
            menu.selected = at;
            menu.Select(p, 0);
            CoopRuntime.Log.Event("smoke_pause_closed", new { open = p.playerInv.active });
        }

        private static void EndingTry()
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null) return;
            p.InitEndGame(true);
            p.InitEndGame(false);
            p.InitNamelessEndGame();
            ProjectTower.gamestate.Credits.Init();
            EndingState("try");
        }

        private static void EndingState(string why)
        {
            var p = GameStateManager.GetMainPlayer();
            var me = GameStateManager.GetMainCharacter();
            if (p == null) return;
            CoopRuntime.Log.Event("smoke_ending_state", new
            {
                why, music = GameStateManager.endGameMusicFrame, gameState = GameStateManager.gameState, nameless = p.namelessEndFrame, flags = p.flags.Count,
                keys = p.playerInv.inventory.Count(l => l != null && l.category == 6), playthrough = p.playthroughNumber, x = me?.loc.X ?? 0f, y = me?.loc.Y ?? 0f,
            });
        }

        private static int _forcedPower = -1;

        /// <summary>CharStats.GetRingFlag postfix (test builds): the local player has the power ring-wear named.</summary>
        public static void RingFlagPostfix(Character ___c, int flag, ref bool __result)
        {
            if (flag == _forcedPower && ___c != null && ___c == GameStateManager.GetMainCharacter()) __result = true;
        }

        private static void RingWear(string text)
        {
            var me = GameStateManager.GetMainCharacter();
            if (me == null) return;
            var flag = int.Parse(text.Trim());
            var rings = LootEdit.loot.LootCatalog.category[3].loot;
            var at = System.Array.FindIndex(rings, l => l != null && l.flags == flag);
            if (at >= 0) me.equipment.ring[0].catalogIdx = at;
            // The same power can sit on a piece of armour; said for a test that finds no ring.
            var pieces = LootEdit.loot.LootCatalog.category[2].loot;
            var piece = at >= 0 ? -1 : System.Array.FindIndex(pieces, l => l != null && l.special == flag);
            if (piece >= 0) me.equipment.armor.catalogIdx = piece;
            // A character that cannot wear the piece (its class) has the power all the same, for the test.
            _forcedPower = flag;
            CoopRuntime.Log.Event("smoke_ring", new
            {
                flag, ring = at < 0 ? null : rings[at].name, armour = piece < 0 ? null : pieces[piece].name,
                worn = me.stats.GetRingFlag(flag),
            });
        }

        private static readonly MethodInfo SetBuffBuilt = AccessTools.Method(typeof(CharBuffs), "SetBuff", new[] { typeof(int), typeof(float), typeof(float) });

        private static void HarmSpawned(string text)
        {
            var c = SmokeDriver.Spawned;
            if (c == null || !c.exists) return;
            var parts = text.Trim().Split('|');
            var kind = int.Parse(parts[0]);
            var amount = float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            // Poison bites only once enough has built up: the build-up is given whole.
            SetBuffBuilt.Invoke(c.buffs, new object[] { kind, amount, 1000f });
            CoopRuntime.Log.Event("smoke_harm", new { kind, amount, hp = c.hp, ticks = MonsterDebuffs.Read(c) ?? new float[0] });
        }

        private static void SaltHolder(string text)
        {
            var p = GameStateManager.GetMainPlayer();
            var me = GameStateManager.GetMainCharacter();
            if (p == null) return;
            Character holder = null;
            if (p.saltOwnerVec != Microsoft.Xna.Framework.Vector2.Zero)
                foreach (var c in CharMgr.character)
                    if (c.exists && c.hp > 0f && c.playerIdx < 0 && c.origVec == p.saltOwnerVec) { holder = c; break; }
            var kill = holder != null && me != null && text.Trim() == "kill";
            if (kill)
            {
                holder.lastHitBy = me.ID;
                holder.hp = 0f;
            }
            CoopRuntime.Log.Event("smoke_salt_holder", new
            {
                found = holder != null, name = holder == null ? null : MonsterCatalog.catalog[holder.monsterIdx].name, x = holder?.loc.X ?? 0f, y = holder?.loc.Y ?? 0f,
                mirror = holder != null && CoopRuntime.Mirrors != null && CoopRuntime.Mirrors.IsMirror(holder), killed = kill, ownerX = p.saltOwnerVec.X, ownerY = p.saltOwnerVec.Y,
            });
        }

        /// <summary>The local player's salt and gold; salt a kill gave that the game has not counted in yet is pending.</summary>
        /// <summary>owe-salt holds an amount: salt still owed from an earlier death, held by a monster that is not here.</summary>
        private static void OweSalt(string text)
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null) return;
            p.saltTiedUp = int.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            p.saltOwnerVec = new Microsoft.Xna.Framework.Vector2(1234f, 5678f);
            CoopRuntime.Log.Event("salt_owed", new { owed = p.saltTiedUp, ownerX = p.saltOwnerVec.X });
        }

        private static void Wallet()
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null) return;
            var pending = 0;
            var adds = SaltAdds(p);
            if (adds != null) foreach (var add in adds) if (add.frame > 0f) pending += add.count;
            var me = GameStateManager.GetMainCharacter();
            CoopRuntime.Log.Event("wallet", new
            {
                salt = p.salt, pendingSalt = pending, owed = p.saltTiedUp, ownerX = p.saltOwnerVec.X, gold = p.gold, x = me?.loc.X ?? 0f, y = me?.loc.Y ?? 0f,
                arena = me == null ? -1 : MapMgr.map.triggerMgr.GetActiveArenaIdx(me.loc), hp = me?.hp ?? 0f,
                will = me?.buffs.GetWillBuff() ?? 0f,
                // Where it stands in the map's collision grid: the cell at its feet, the cell its body is in (solid = buried),
                // and the ground below.
                state = me?.state ?? -1, anim = me?.anim.animName, velY = me?.traj.Y ?? 0f,
                feet = me == null ? -1 : ProjectTower.character.CharCols.GetCol(me.loc),
                body = me == null ? -1 : ProjectTower.character.CharCols.GetCol(me.loc + new Microsoft.Xna.Framework.Vector2(0f, -48f)),
                ground = me == null ? 0f : ProjectTower.character.CharCols.GetGround(me.loc + new Microsoft.Xna.Framework.Vector2(0f, -48f)),
                mates = CoopRuntime.Puppets?.Teammates.Select(t => new { t.id, t.x, t.y, live = t.c != null }).ToArray(),
            });
        }

        private static void CheckKey(string key)
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null) return;
            CoopRuntime.Log.Event("has_key", new { key, value = (bool)HasKey.Invoke(p.playerInv, new object[] { key }) });
        }

        private static void SaveRequest() => CoopRuntime.Log.Event("smoke_save_requested", new { saved = GuestSaves.SaveNow("request", _now) });

        /// <summary>Chooses "yes" on the game's quit-to-title menu, which saves the character and returns to the title.</summary>
        private static void QuitToTitle()
        {
            CoopRuntime.Log.Event(WorldEntry.QuitToTitle() ? "smoke_quit_title" : "smoke_quit_failed");
        }

        /// <summary>Switches that can still be pulled, nearest to the local character first.</summary>
        private static IEnumerable<Character> PullableSwitches()
        {
            var me = GameStateManager.GetMainCharacter();
            var p = GameStateManager.GetMainPlayer();
            if (me == null || p == null) return Enumerable.Empty<Character>();
            return CharMgr.character
                .Where(c => c != null && c.exists && c.monsterIdx > -1 && c.monsterIdx < MonsterCatalog.catalog.Length)
                .Where(c => MonsterCatalog.catalog[c.monsterIdx].type == TypeSwitch && MonsterCatalog.catalog[c.monsterIdx].flags != FlagsRuneDevice)
                .Where(c => c.anim.animName == "open" && !string.IsNullOrEmpty(c.flag) && !p.flags.Contains(c.flag))
                .OrderBy(c => (c.loc - me.loc).LengthSquared());
        }

        /// <summary>Does what the switch's pull animation does: set its flag and fire its sequences.</summary>
        public static void MarkNearestSwitch()
        {
            var s = PullableSwitches().FirstOrDefault();
            if (s == null)
            {
                CoopRuntime.Log.Event("smoke_world_mark_none");
                return;
            }
            SetMainPlayerFlag.Invoke(null, new object[] { s.flag });
            if (s.drops != null) FireSequence.Invoke(null, new object[] { s.drops });
            if (s.anim.CheckAnim("fired") >= 0) s.anim.SetAnimation("fired");
            CoopRuntime.Log.Event("smoke_world_mark", new { flag = s.flag, sequences = s.drops, x = s.loc.X, y = s.loc.Y });
        }

        private static void CheckFlag(string flag) => CheckFlag(flag, null);

        private static void CheckFlag(string flag, string[] sequenceNames)
        {
            var p = GameStateManager.GetMainPlayer();
            var present = p != null && p.flags.Contains(flag);
            var sw = CharMgr.character.FirstOrDefault(c => c != null && c.exists && c.flag == flag);
            var names = sw?.drops ?? sequenceNames ?? new string[0];
            var sequences = MapMgr.map.sequenceMgr.sequences.Where(q => q != null && names.Contains(q.name)).ToArray();
            var states = sequences.Select(q => q.playState).ToArray();
            // A switch with no named door only moves platforms; then the switch's own pose tells whether it was pulled.
            var on = sequences.Length > 0 ? sequences.All(WorldApply.IsSequenceOn) : sw != null && sw.anim.animName != "open";
            CoopRuntime.Log.Event("smoke_flag_check", new { flag, present, sequenceOn = on, playStates = states, switchAnim = sw?.anim.animName });
        }
    }
}
