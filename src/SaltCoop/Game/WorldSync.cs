using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MapEdit.map.sequence;
using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.map;
using ProjectTower.player;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// Live world sync (design 5.7, 5.8). Every machine keeps interacting with chests, switches and doors locally; new world
    /// flags and sequences are gathered by the host, written into its world and sent to everyone. Flags are found by
    /// comparing the flag list, so flags the game adds without SetFlag are caught too.
    /// </summary>
    internal static class WorldSync
    {
        private const double FlagCheckSeconds = 0.25, SanctuaryCheckSeconds = 1;
        private const int TypeChest = 2, TypeSwitch = 3, TypeTrap = 6, FlagsRuneDevice = 3, AiTrapThatVanishes = 34;

        private static readonly MethodInfo ProcessFlagSet = AccessTools.Method(typeof(MapMgr), "ProcessFlagSet", new[] { typeof(Player) });
        private static readonly MethodInfo InitFromPlayerCreed =
            AccessTools.Method(typeof(ProjectTower.sanctuary.Sanctuary), "InitFromPlayerCreed");

        // ReserveChar is a struct: its pose must be written into the array element itself.
        private static readonly AccessTools.StructFieldRef<ReserveEntities.ReserveChar, int> ReserveAnim =
            AccessTools.StructFieldRefAccess<ReserveEntities.ReserveChar, int>("anim");

        private static WorldFlagTracker _tracker;
        private static SanctuaryState[] _sanctuaries;
        private static double _nextFlags, _nextSanctuaries;
        private static bool _applyingSequence;

        /// <summary>The host in its world, or a guest in the host's world and online; nobody else syncs world progress.</summary>
        private static bool CanSync => WorldEntry.IsWorldReady && (CoopRuntime.IsHost || CoopRuntime.GuestOnline);

        /// <summary>A new map was loaded: start tracking from its flags.</summary>
        public static void Reset()
        {
            _tracker = null;
            _sanctuaries = null;
        }

        public static void Update(double now)
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null || !CanSync) return;
            if (_tracker == null) _tracker = new WorldFlagTracker(p.flags);
            if (_sanctuaries == null) _sanctuaries = WorldCapture.Sanctuaries(p);

            if (now >= _nextFlags)
            {
                _nextFlags = now + FlagCheckSeconds;
                var added = _tracker.TakeNew(p.flags);
                if (added.Length > 0)
                {
                    CoopRuntime.SendWorldFlags(added);
                    CoopRuntime.Log.Event("world_flags_sent", new { flags = added });
                }
            }
            if (now >= _nextSanctuaries)
            {
                _nextSanctuaries = now + SanctuaryCheckSeconds;
                var current = WorldCapture.Sanctuaries(p);
                for (var i = 0; i < current.Length; i++)
                {
                    if (current[i].Equals(_sanctuaries[i])) continue;
                    _sanctuaries[i] = current[i];
                    CoopRuntime.SendSanctuary(current[i]);
                    CoopRuntime.Log.Event("sanctuary_sent", new { index = i, creed = current[i].Creed, visits = current[i].VisitCount });
                }
            }
        }

        /// <summary>Flags from another player: write the new ones and update the entities they name.</summary>
        public static void ApplyFlags(byte from, string[] flags)
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null || !CanSync) return;
            _tracker?.MarkKnown(flags);
            var added = flags.Where(f => f != null && !WorldFlagRules.IsCharacterFlag(f) && !p.flags.Contains(f)).Distinct().ToArray();
            if (added.Length == 0) return;
            p.flags.AddRange(added);
            ProcessFlagSet.Invoke(null, new object[] { p });
            // A door someone else opened can no longer be pushed here, as loading a save leaves it.
            MapMgr.map?.triggerMgr?.SetFromPlayer(p);
            var set = new HashSet<string>(added);
            foreach (var c in CharMgr.character)
            {
                if (c == null || !c.exists || c.flag == null || !set.Contains(c.flag)) continue;
                if (c.monsterIdx < 0 || c.monsterIdx >= MonsterCatalog.catalog.Length) continue;
                ApplyToEntity(c, MonsterCatalog.catalog[c.monsterIdx]);
            }
            CoopRuntime.Log.Event("world_flags_applied", new { from, flags = added });
        }

        /// <summary>The same states loading a save gives flagged entities, except that doors open with their animation.</summary>
        private static void ApplyToEntity(Character c, MonsterDef def)
        {
            switch (def.type)
            {
                case TypeChest:
                    if (c.anim.animName != "opened") c.anim.SetAnimation("opened", true, true);
                    break;
                case TypeSwitch:
                    if (def.flags == FlagsRuneDevice || c.anim.animName != "open") break;
                    c.anim.SetAnimation("fired", true, true);
                    if (c.drops != null) foreach (var name in c.drops) ApplySequence(name, false);
                    break;
                case TypeTrap:
                    if (def.ai != AiTrapThatVanishes) c.anim.SetAnimation("trap", true, true);
                    break;
            }
        }

        /// <summary>
        /// Test builds: takes world flags back and puts what they opened back as it was: chests closed, switches ready to
        /// pull, the doors and gates they name shut and pushable again. Sending is the caller's business.
        /// </summary>
        /// <summary>
        /// A reset from another machine: only taken in a test profile, and only into the shared world (a guest that fell
        /// back to its own world never has it touched). The handshake already keeps test and normal profiles apart.
        /// </summary>
        public static void ApplyRemoteReset(byte from, string[] flags)
        {
            if (!DevConsole.Enabled || !CanSync)
            {
                CoopRuntime.Log.Event("world_flags_reset_refused", new { from, testProfile = DevConsole.Enabled });
                return;
            }
            ApplyReset(from, flags);
        }

        public static void ApplyReset(byte from, string[] flags)
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null || flags == null || !WorldEntry.IsWorldReady) return;
            var set = new HashSet<string>(flags.Where(f => f != null && !WorldFlagRules.IsCharacterFlag(f)));
            if (set.Count == 0) return;
            p.flags.RemoveAll(set.Contains);
            _tracker?.Forget(set);
            SharedPickups.Forget(set);
            var closing = new HashSet<string>(set);
            foreach (var c in CharMgr.character)
            {
                if (c == null || !c.exists || c.flag == null || !set.Contains(c.flag)) continue;
                if (c.monsterIdx < 0 || c.monsterIdx >= MonsterCatalog.catalog.Length) continue;
                var def = MonsterCatalog.catalog[c.monsterIdx];
                if (def.type == TypeChest) c.anim.SetAnimation("chest", true, true);
                else if (def.type == TypeSwitch && def.flags != FlagsRuneDevice)
                {
                    c.anim.SetAnimation("open", true, true);
                    if (c.drops != null) closing.UnionWith(c.drops);
                }
            }
            // Far entities wait in the reserve with the pose they had; they come back in it, so give them the closed one.
            var reserve = MapMgr.reserveEntities?.reserveChar;
            for (var l = 0; reserve != null && l < reserve.Length; l++)
            {
                var r = reserve[l];
                if (!r.exists || r.flag == null || !set.Contains(r.flag) || r.monsterIdx < 0 || r.monsterIdx >= MonsterCatalog.catalog.Length) continue;
                var def = MonsterCatalog.catalog[r.monsterIdx];
                string pose = null;
                if (def.type == TypeChest) pose = "chest";
                else if (def.type == TypeSwitch && def.flags != FlagsRuneDevice)
                {
                    pose = "open";
                    if (r.drops != null) closing.UnionWith(r.drops);
                }
                if (pose == null) continue;
                var animations = ProjectTower.character.def.CharDefMgr.charDefList[def.defIdx].animation;
                for (var a = 0; a < animations.Length; a++)
                {
                    if (animations[a] != null && animations[a].name == pose) ReserveAnim(ref reserve[l]) = a;
                }
            }
            var sequences = MapMgr.map?.sequenceMgr?.sequences;
            if (sequences != null)
            {
                foreach (var q in sequences)
                {
                    if (q != null && closing.Contains(q.name)) q.SetToOff(MapMgr.map);
                }
            }
            // A switch may also have started a platform of the same name; an unpulled switch leaves it still.
            for (var k = 0; k < MapMgr.entityMgr.platformCount; k++)
            {
                if (closing.Contains(MapMgr.entityMgr.platform[k].platName)) MapMgr.entityMgr.platform[k].active = false;
            }
            foreach (var (door, name) in DevFixtures.Doors())
            {
                if (closing.Contains(name)) door.firable = true;
            }
            var recreated = DevFixtures.Recreate(set);
            CoopRuntime.Log.Event("world_flags_reset", new { from, flags = set.ToArray(), recreated });
        }

        /// <summary>Opens a named sequence (and starts a named platform) unless it is already open; never sent back out.</summary>
        public static void ApplySequence(string name, bool log = true)
        {
            if (name == null || !CanSync || MapMgr.map?.sequenceMgr?.sequences == null) return;
            var played = false;
            _applyingSequence = true;
            try
            {
                foreach (var q in MapMgr.map.sequenceMgr.sequences)
                {
                    if (q == null || q.name != name || WorldApply.IsSequenceOn(q)) continue;
                    q.Activate();
                    played = true;
                }
            }
            finally
            {
                _applyingSequence = false;
            }
            for (var k = 0; k < MapMgr.entityMgr.platformCount; k++)
            {
                if (MapMgr.entityMgr.platform[k].platName == name) MapMgr.entityMgr.platform[k].active = true;
            }
            if (log) CoopRuntime.Log.Event("sequence_applied", new { name, played });
        }

        /// <summary>A sequence started moving on this machine. Ones started from the network are not sent again.</summary>
        public static void OnActivated(Sequence q)
        {
            if (!CoopRuntime.InSession) return;
            CoopRuntime.Log.Event("sequence_activated", new { name = q.name, fromNetwork = _applyingSequence });
            if (_applyingSequence || q.name == null || !CanSync) return;
            CoopRuntime.SendSequence(q.name);
        }

        /// <summary>A sanctuary as this machine's world has it now; null outside the world.</summary>
        public static SanctuaryState CurrentSanctuary(byte index)
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null || !CanSync || index >= p.sanctuaryCreed.Length) return null;
            var pilgrims = new int[SanctuaryState.PilgrimCount];
            for (var k = 0; k < pilgrims.Length; k++) pilgrims[k] = p.sanctuaryPilgrim[index, k];
            return new SanctuaryState(index, p.sanctuaryCreed[index], p.sanctuaryVisitCount[index], pilgrims);
        }

        /// <summary>A sanctuary as another player (or the host) has it now: write it and refresh that sanctuary.</summary>
        public static bool ApplySanctuary(SanctuaryState s)
        {
            var p = GameStateManager.GetMainPlayer();
            // A guest at the title screen keeps the change in its copy of the host's world and gets it on loading.
            if (p == null || !CanSync || s.Index >= p.sanctuaryCreed.Length) return false;
            var before = CurrentSanctuary(s.Index);
            p.sanctuaryCreed[s.Index] = s.Creed;
            p.sanctuaryVisitCount[s.Index] = s.VisitCount;
            for (var k = 0; k < SanctuaryState.PilgrimCount; k++) p.sanctuaryPilgrim[s.Index, k] = s.Pilgrim[k];
            if (_sanctuaries != null) _sanctuaries[s.Index] = s;
            var sanctuary = MapMgr.sanctuaryMgr?.sanctuaries;
            var rebuilt = false;
            if (sanctuary != null && s.Index < sanctuary.Length && sanctuary[s.Index] != null)
            {
                var here = sanctuary[s.Index];
                if (SaltCoop.Core.World.SanctuaryRules.NeedsRebuild(before, s) || here.creed != s.Creed)
                {
                    // Its characters go first, as the game does when a sanctuary changes hands: making it again only
                    // empties its slots, and every slot then spawns a new character beside the old one (2026-11-14:
                    // another player's rest left a second and third sellsword here).
                    for (var j = 0; j < CharMgr.maxChars; j++)
                    {
                        var c = CharMgr.character[j];
                        if (c.exists && c.sanctuaryIdx == s.Index && c.playerIdx < 0) c.exists = false;
                    }
                    if (s.Creed == 0)
                    {
                        for (var k = 0; k < here.merchant.Length; k++) here.merchant[k] = 0;
                    }
                    InitFromPlayerCreed.Invoke(here, new object[] { p, (int)s.Index });
                    rebuilt = true;
                }
                else here.visitcount = s.VisitCount;
            }
            CoopRuntime.Log.Event("sanctuary_applied", new { index = s.Index, creed = s.Creed, visits = s.VisitCount, rebuilt });
            return true;
        }
    }
}
