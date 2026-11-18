using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using LootEdit.loot;
using ProjectTower.gamestate;
using ProjectTower.player;
using SaltCoop.Core.Dev;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// Test builds: the save-split test kit. In the host's world F9 gives the guest a weapon, a prayer, a key, a rune and
    /// salt and writes down what it had; F10 kills it once. When the same save is later opened alone, the kit is checked
    /// and the result shown in the window title.
    /// </summary>
    internal static class DevKit
    {
        private const string RecordFile = "dev-kit.txt";
        private static readonly MethodInfo InvAdd = AccessTools.Method(typeof(PlayerInv), "Add");

        /// <summary>The last check's line for the window title, or null.</summary>
        public static string LastResult { get; private set; }

        private static string RecordPath => Path.Combine(CoopRuntime.Profile.ConfigDir, RecordFile);

        public static string Give()
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null) return null;
            if (!HomeWorld.Active)
            {
                CoopRuntime.Log.Event("dev_kit_refused", new { reason = "not_in_host_world" });
                return "测试包只能在房主的世界里领";
            }
            var kept = new Dictionary<string, int>();
            var left = new Dictionary<string, int>();
            var given = new List<string>();
            var skipped = new List<string>();
            foreach (var name in DevKitRules.KeptItems)
            {
                kept[name] = Count(p, name);
                if (Add(p, name)) given.Add(name);
                else kept.Remove(name);
            }
            foreach (var name in DevKitRules.LeftItems)
            {
                // A key item the guest already had at home stays with it by design, so giving one more proves nothing.
                if (HomeWorld.OwnsKeyItem(name))
                {
                    skipped.Add(name);
                    continue;
                }
                left[name] = 0;
                if (Add(p, name)) given.Add(name);
                else left.Remove(name);
            }
            var saltBefore = p.salt;
            p.salt += DevKitRules.SaltGiven;
            var record = new KitRecord(HomeWorld.HomeFingerprint, saltBefore, DevKitRules.SaltGiven, kept, left, HomeWorld.Slot);
            KitRecordFile.Save(RecordPath, record);
            CoopRuntime.Log.Event("dev_kit_given", new { items = given, skipped, saltBefore, saltGiven = DevKitRules.SaltGiven });
            return "已领测试包（" + string.Join("、", given) + "，盐 +" + DevKitRules.SaltGiven + "），可按 F10 死一次，然后正常退出，用 dev-solo.cmd 核对";
        }

        public static string Die()
        {
            var main = GameStateManager.GetMainCharacter();
            if (main == null || main.hp <= 0f) return null;
            main.hp = 0f;
            CoopRuntime.Log.Event("dev_kit_died", new { x = main.loc.X, y = main.loc.Y });
            return "已死亡一次";
        }

        /// <summary>A save was opened alone: checks it against the kit record, if the guest took a kit.</summary>
        public static void CheckOnLoad(Player disk, int slot)
        {
            var record = KitRecordFile.Read(RecordPath);
            if (record == null || record.Slot != slot) return;
            // One check per kit: later solo play changes the save, and an old record would then read as a failure.
            KitRecordFile.MarkChecked(RecordPath);
            var names = record.Kept.Keys.Concat(record.LeftBehind.Keys).ToList();
            var counts = names.ToDictionary(n => n, n => Count(disk, n));
            var checks = DevKitRules.Judge(record, HomeWorld.Fingerprint(disk), disk.salt, counts);
            var ok = DevKitRules.AllOk(checks);
            // The log writes flat values only, so the checks go out as three parallel lists.
            CoopRuntime.Log.Event("dev_kit_check", new
            {
                ok, what = checks.Select(c => c.What).ToArray(), passed = checks.Select(c => c.Ok).ToArray(), detail = checks.Select(c => c.Detail).ToArray(),
            });
            // Plain words: the game's glyphs have no check or cross marks.
            var failed = checks.Where(c => !c.Ok).Select(c => Label(c.What)).ToArray();
            LastResult = ok
                ? "测试包核对全部通过：" + string.Join("、", checks.Select(c => Label(c.What)))
                : "测试包核对有问题，没通过：" + string.Join("、", failed);
        }

        private static string Label(string what)
        {
            switch (what)
            {
                case "world": return "世界未变";
                case "salt": return "盐都在";
                case "sword_dread": return "武器带回";
                case "rapid_fire": return "祷告带回";
                case "key_dungeon": return "钥匙没带回";
                case "rune_wall_jump": return "符文没带回";
                default:
                    return what;
            }
        }

        private static int Count(Player p, string name) => p.playerInv.inventory.Count(l => l != null && l.name == name);

        private static bool Add(Player p, string name)
        {
            var loot = new InvLoot();
            loot.InitFromName(name);
            if (loot.catalogIdx < 0) return false;
            var slot = (int)InvAdd.Invoke(p.playerInv, new object[] { loot, true, 1 });
            return slot > -1;
        }
    }
}
