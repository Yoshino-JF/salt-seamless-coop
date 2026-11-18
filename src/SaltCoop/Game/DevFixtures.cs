using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MonsterEdit.monsters;
using ProjectTower.map;
using ProjectTower.map.triggers;
using SaltCoop.Core.Dev;

namespace SaltCoop.Game
{
    /// <summary>
    /// Test builds: the real world's doors, switches, chests, traps, sanctuaries and bosses, read from the map data, and
    /// the world flags that taking each one back means.
    /// </summary>
    internal static class DevFixtures
    {
        private const int MapEntityLayer = 19;
        private const int TypeChest = 2, TypeSwitch = 3, TypeMimic = 8, FlagsRuneDevice = 3;

        private static readonly FieldInfo TriggerList = AccessTools.Field(typeof(TriggerMgr), "trigger");
        private static readonly FieldInfo TriggerCount = AccessTools.Field(typeof(TriggerMgr), "totalTriggers");
        private static readonly FieldInfo TriggerSequence = AccessTools.Field(typeof(Trigger), "seq");
        private static readonly FieldInfo TriggerLoc = AccessTools.Field(typeof(Trigger), "loc");
        private static readonly MethodInfo CreateMonster = AccessTools.Method(typeof(MapMgr), "CreateMonster");

        /// <summary>Every fixture, and for the ones that can be put back, the flags that undo them.</summary>
        /// <summary>Names of the map items Read found in a sack (which the game treats as a chest), as opposed to a body or enemy.</summary>
        public static readonly HashSet<string> SackItems = new HashSet<string>();

        public static List<(Fixture fixture, string[] resetFlags)> Read()
        {
            var list = new List<(Fixture, string[])>();
            SackItems.Clear();
            foreach (var (door, name) in Doors())
            {
                var loc = (Microsoft.Xna.Framework.Vector2)TriggerLoc.GetValue(door);
                list.Add((new Fixture(FixtureKind.Door, name, loc.X, loc.Y), new[] { name }));
            }

            var segs = MapMgr.map?.layer?[MapEntityLayer]?.seg;
            if (segs != null)
            {
                for (var i = 0; i < segs.Length; i++)
                {
                    var seg = segs[i];
                    if (seg == null) continue;
                    var idx = MonsterCatalog.GetIdxFromString(seg.texture);
                    if (idx < 0) continue;
                    var def = MonsterCatalog.catalog[idx];
                    var script = MapMgr.entityScript != null && i < MapMgr.entityScript.Length ? MapMgr.entityScript[i].script : null;
                    var flag = Line(script, "flag");
                    var boss = Line(script, "boss");
                    if (boss != null)
                    {
                        list.Add((new Fixture(FixtureKind.Boss, seg.texture + " " + boss, seg.loc.X, seg.loc.Y), null));
                        continue;
                    }
                    // A monster hiding as a chest: a kind of its own, to find one to open. Its drops stay a map item too.
                    if (def.type == TypeMimic) list.Add((new Fixture(FixtureKind.Mimic, seg.texture + (flag == null ? "" : " " + flag), seg.loc.X, seg.loc.Y), null));
                    // A map item: a sack (the game treats it as a chest), a mimic or a named enemy that drops loot once and
                    // remembers it with a flag. The game gathers "drop", "chest" and "switch" lines alike into its drops;
                    // its kind is that of its most telling drop. Real chests stay chests.
                    var drops = script?.Where(l => l != null && l.Length > 1 && (l[0] == "drop" || l[0] == "chest" || l[0] == "switch")).Select(l => l[1]).ToArray();
                    if (flag != null && drops != null && drops.Length > 0 && def.type != TypeSwitch && !(def.type == TypeChest && seg.texture == "chest"))
                    {
                        var (kind, item) = drops.Select(ItemKind).OrderBy(k => Array.IndexOf(ItemPriority, k.kind)).First();
                        list.Add((new Fixture(kind, item + " " + flag, seg.loc.X, seg.loc.Y), new[] { flag, flag + "_pkp" }));
                        if (def.type == TypeChest) SackItems.Add(item + " " + flag);
                        continue;
                    }
                    switch (def.type)
                    {
                        case TypeChest:
                            list.Add((new Fixture(FixtureKind.Chest, flag ?? seg.texture, seg.loc.X, seg.loc.Y),
                                flag == null ? null : new[] { flag, flag + "_pkp" }));
                            break;
                        case TypeSwitch when def.flags != FlagsRuneDevice:
                            // The switch's own flag, and the sequences it opened, which are closed again.
                            var opens = script?.Where(l => l != null && l.Length > 1 && l[0] == "switch").Select(l => l[1]) ?? Enumerable.Empty<string>();
                            list.Add((new Fixture(FixtureKind.Switch, flag ?? seg.texture, seg.loc.X, seg.loc.Y),
                                flag == null ? null : new[] { flag }.Concat(opens).ToArray()));
                            break;
                        case 4:
                        case 5:
                        case 6:
                            list.Add((new Fixture(FixtureKind.Trap, flag ?? seg.texture, seg.loc.X, seg.loc.Y), null));
                            break;
                    }
                }
            }

            var sanctuaries = MapMgr.sanctuaryMgr?.sanctuaries;
            if (sanctuaries != null)
            {
                for (var i = 0; i < sanctuaries.Length; i++)
                {
                    if (sanctuaries[i] != null) list.Add((new Fixture(FixtureKind.Sanctuary, "#" + i, sanctuaries[i].loc.X, sanctuaries[i].loc.Y), null));
                }
            }
            return list;
        }

        private static readonly FixtureKind[] ItemPriority =
        {
            FixtureKind.KeyItem, FixtureKind.RuneItem, FixtureKind.MagicItem, FixtureKind.GearItem, FixtureKind.ConsumableItem, FixtureKind.OtherItem,
        };

        /// <summary>A drop ("name" or "name/count") sorted by its loot category; runes are ring-category items of type 2.</summary>
        private static (FixtureKind kind, string item) ItemKind(string drop)
        {
            var name = drop.Split('/')[0];
            var catalog = LootEdit.loot.LootCatalog.category;
            for (var c = 0; catalog != null && c < catalog.Length; c++)
            {
                var loot = catalog[c]?.loot;
                if (loot == null) continue;
                for (var j = 0; j < loot.Length; j++)
                {
                    if (loot[j] == null || loot[j].name != name) continue;
                    switch (c)
                    {
                        case 6: return (FixtureKind.KeyItem, name);
                        case 3: return (loot[j].type == 2 ? FixtureKind.RuneItem : FixtureKind.GearItem, name);
                        case 5: return (FixtureKind.MagicItem, name);
                        case 0:
                        case 1:
                        case 2: return (FixtureKind.GearItem, name);
                        case 4: return (FixtureKind.ConsumableItem, name);
                        default: return (FixtureKind.OtherItem, name);
                    }
                }
            }
            return (FixtureKind.OtherItem, name);
        }

        /// <summary>
        /// Brings back the map entities (items, bodies, named enemies) whose flag was taken back, the way loading the map
        /// creates them. Ones still present are left alone; on a guest, combat monsters come from the host as usual.
        /// </summary>
        public static int Recreate(ICollection<string> flags)
        {
            var p = ProjectTower.gamestate.GameStateManager.GetMainPlayer();
            var segs = MapMgr.map?.layer?[MapEntityLayer]?.seg;
            if (p == null || segs == null || MapMgr.entityScript == null) return 0;
            var made = 0;
            for (var i = 0; i < segs.Length && i < MapMgr.entityScript.Length; i++)
            {
                var flag = Line(MapMgr.entityScript[i].script, "flag");
                if (flag == null || !flags.Contains(flag) || Present(i)) continue;
                CreateMonster.Invoke(null, new object[] { i, p, false, false });
                if (Present(i)) made++;
            }
            return made;
        }

        private static bool Present(int i)
        {
            var e = MapMgr.entityScript[i];
            if (e.charIdx > -1 && e.charIdx < ProjectTower.character.CharMgr.character.Length)
            {
                var c = ProjectTower.character.CharMgr.character[e.charIdx];
                if (c.exists && c.mapIdx == i) return true;
            }
            var reserve = MapMgr.reserveEntities?.reserveChar;
            return e.reserveCharIdx > -1 && reserve != null && e.reserveCharIdx < reserve.Length && reserve[e.reserveCharIdx].exists;
        }

        /// <summary>The map entity holding this flag, if it is present here.</summary>
        public static ProjectTower.character.Character Holder(string flag)
        {
            if (MapMgr.entityScript == null) return null;
            for (var i = 0; i < MapMgr.entityScript.Length; i++)
            {
                if (Line(MapMgr.entityScript[i].script, "flag") != flag || !Present(i)) continue;
                var idx = MapMgr.entityScript[i].charIdx;
                return idx > -1 ? ProjectTower.character.CharMgr.character[idx] : null;
            }
            return null;
        }

        private static string Line(string[][] script, string key) =>
            script?.FirstOrDefault(l => l != null && l.Length > 1 && l[0] == key)?[1];

        /// <summary>Every door, ladder to kick down and secret door, with the name of the sequence it opens.</summary>
        public static IEnumerable<(Trigger door, string name)> Doors()
        {
            var mgr = MapMgr.map?.triggerMgr;
            var sequences = MapMgr.map?.sequenceMgr?.sequences;
            if (mgr == null || sequences == null) yield break;
            var list = (Trigger[])TriggerList.GetValue(mgr);
            var count = (int)TriggerCount.GetValue(mgr);
            for (var i = 0; i < count && i < list.Length; i++)
            {
                var t = list[i];
                if (t == null || t.type < 1 || t.type > 3) continue;
                var seq = (int)TriggerSequence.GetValue(t);
                if (seq < 0 || seq >= sequences.Length || sequences[seq] == null) continue;
                yield return (t, sequences[seq].name);
            }
        }
    }
}
