using System.Linq;
using HarmonyLib;
using MapEdit.map.sequence;
using ProjectTower.gamestate;
using ProjectTower.map;
using ProjectTower.menu;
using ProjectTower.player;
using ProjectTower.storage;
using SaltCoop.Game;

namespace SaltCoop.Patches
{
    /// <summary>World and save handling: a guest's save opens in the host's world and keeps its own world on disk.</summary>
    internal static class WorldPatches
    {
        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(CharSaveChar), "Load"),
                postfix: new HarmonyMethod(typeof(WorldPatches), nameof(SaveLoadPostfix)));
            harmony.Patch(AccessTools.Method(typeof(NewGameManager), "LoadGame"),
                postfix: new HarmonyMethod(typeof(WorldPatches), nameof(LoadGamePostfix)));
            harmony.Patch(AccessTools.Method(typeof(Player), "RepairCoopChar"),
                new HarmonyMethod(typeof(WorldPatches), nameof(RepairCoopCharPrefix)));
            harmony.Patch(AccessTools.Method(typeof(StorageJob), "Init"),
                postfix: new HarmonyMethod(typeof(WorldPatches), nameof(StorageJobInitPostfix)));
            harmony.Patch(AccessTools.Method(typeof(NewGameManager), "NewGame"),
                postfix: new HarmonyMethod(typeof(NewCharacterJoin), nameof(NewCharacterJoin.NewGamePostfix)));
            harmony.Patch(AccessTools.Method(typeof(NewGameManager), "ResetWorld"),
                new HarmonyMethod(typeof(WorldPatches), nameof(ResetWorldPrefix)));
            harmony.Patch(AccessTools.Method(typeof(Sequence), "SetToOn"),
                postfix: new HarmonyMethod(typeof(WorldPatches), nameof(SetToOnPostfix)));
            harmony.Patch(AccessTools.Method(typeof(Sequence), "SetToOff"),
                postfix: new HarmonyMethod(typeof(WorldPatches), nameof(SetToOffPostfix)));
            harmony.Patch(AccessTools.Method(typeof(MapMgr), "SanctuaryRefresh"),
                new HarmonyMethod(typeof(WorldPatches), nameof(SanctuaryRefreshPrefix)));
            harmony.Patch(AccessTools.Method(typeof(MapMgr), "CreateMonster"),
                new HarmonyMethod(typeof(WorldPatches), nameof(CreateMonsterPrefix)));
            harmony.Patch(AccessTools.Method(typeof(PlayerInv), "UpdateRunes"),
                postfix: new HarmonyMethod(typeof(WorldPatches), nameof(UpdateRunesPostfix)));
            harmony.Patch(AccessTools.Method(typeof(PlayerInv), "HasKey"),
                postfix: new HarmonyMethod(typeof(WorldPatches), nameof(HasKeyPostfix)));
            harmony.Patch(AccessTools.Method(typeof(Sequence), "Activate"),
                postfix: new HarmonyMethod(typeof(WorldPatches), nameof(ActivatePostfix)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.gamestate.GameStateManager), "SetWordsMode"),
                postfix: new HarmonyMethod(typeof(Prologue), nameof(Prologue.WordsPostfix)));
        }

        private static readonly System.Reflection.MethodInfo CanCoop = AccessTools.Method(typeof(ProjectTower.player.challenges.PlayerChallenges), "CanCoop");
        private static readonly AccessTools.FieldRef<StorageJob, Player> StoragePlayer =
            AccessTools.FieldRefAccess<StorageJob, Player>("storagePlayer");

        /// <summary>
        /// The game copied the running Player for a save. If it is the guest's own slot while in the host's world, the
        /// copy gets the home world back before it is written; the running Player keeps the host's world.
        /// </summary>
        private static void StorageJobInitPostfix(StorageJob __instance, int job, int dataIdx, Player player)
        {
            const int jobWriteCharSave = 0;
            if (job != jobWriteCharSave || player == null || !HomeWorld.Active || player.ID != GameStateManager.mainPlayerIdx
                || dataIdx != HomeWorld.Slot) return;
            var copy = StoragePlayer(__instance);
            if (copy == null) return;
            var leftBehind = HomeWorld.RestoreInto(copy);
            CoopRuntime.Log.Event("guest_save", new
            {
                slot = dataIdx,
                reason = GuestSaves.Reason,
                homeFingerprint = HomeWorld.HomeFingerprint,
                savedFingerprint = HomeWorld.Fingerprint(copy),
                salt = copy.salt,
                leftBehind,
            });
        }

        private static void ResetWorldPrefix()
        {
            DevConsole.OnWorldReset();
            // Every new or loaded game starts outside the host's world; loading a save into it sets it again.
            HomeWorld.End();
            WorldApply.ForgetSequences();
            WorldSync.Reset();
            SharedAbilities.OnWorldReset();
        }

        private static void ActivatePostfix(Sequence __instance) => WorldSync.OnActivated(__instance);

        private static bool SanctuaryRefreshPrefix() => !CoopRuntime.InSession || WorldRefresh.OnRefresh();

        private static bool CreateMonsterPrefix(int i) => WorldRefresh.BeforeCreateMonster(i);

        private static void UpdateRunesPostfix(PlayerInv __instance) => SharedAbilities.AfterUpdateRunes(__instance);

        private static void HasKeyPostfix(PlayerInv __instance, string key, ref bool __result)
        {
            if (!__result && SharedAbilities.HostHasKey(__instance, key)) __result = true;
        }

        private static void SetToOnPostfix(Sequence __instance) => WorldApply.NoteSetOn(__instance, true);

        private static void SetToOffPostfix(Sequence __instance) => WorldApply.NoteSetOn(__instance, false);

        /// <summary>
        /// The game has just copied a save into the running Player; the map is built from it next. A guest in a session
        /// swaps in the host's world here, after keeping its own world fields aside.
        /// </summary>
        private static void SaveLoadPostfix(CharSaveChar __instance, Player p)
        {
            if (p == null || p.ID != GameStateManager.mainPlayerIdx) return;
            var disk = __instance.p;
            WorldEntry.NoteOpened(__instance.ID);
            // Test builds: a save opened alone after taking the save-split test kit is checked against it.
            if (DevConsole.Enabled && CoopRuntime.Options.Role == SaltCoop.Core.SessionRole.Solo) DevKit.CheckOnLoad(disk, __instance.ID);
            CoopRuntime.Log.Event("world_fingerprint", new
            {
                slot = __instance.ID,
                fingerprint = HomeWorld.Fingerprint(disk),
                salt = disk.salt,
                flags = disk.flags.Count,
                claimed = Enumerable.Range(0, disk.sanctuaryCreed.Length).Where(i => disk.sanctuaryCreed[i] > 0).ToArray(),
                // Smoke runs ask whether a save holds given flags (comma-separated).
                checkFlags = CoopRuntime.Options.SmokeCheckFlag == null ? (bool?)null
                    : CoopRuntime.Options.SmokeCheckFlag.Split(',').All(f => disk.flags.Contains(f)),
                // ...and how many of given items it carries, in the same order.
                itemCounts = CoopRuntime.Options.SmokeCheckItem?.Split(',')
                    .Select(n => disk.playerInv.inventory.Count(l => l != null && l.name == n)).ToArray(),
            });
            LogKeys("before", p);

            var snapshot = CoopRuntime.HostWorld;
            if (snapshot == null)
            {
                HomeWorld.End();
                return;
            }
            if (disk.isEnhanced != snapshot.Enhanced || disk.IsRandomized() || snapshot.Randomized)
            {
                HomeWorld.End();
                CoopRuntime.LeaveSession("这个存档的模式和房主不同（增强版或随机模式），不能加入", "save_mode_mismatch");
                return;
            }

            // The game refuses its own co-op to a character with a challenge on (PlayerChallenges.CanCoop); so does this.
            if (!(bool)CanCoop.Invoke(disk.challenge, null))
            {
                HomeWorld.End();
                CoopRuntime.LeaveSession("这个存档开了挑战模式，不能联机", "save_challenge_mode");
                return;
            }

            HomeWorld.Capture(disk, __instance.ID);
            GuestSaves.Backup(__instance.ID);
            WorldApply.ApplySnapshot(p, snapshot);
            CoopRuntime.Log.Event("world_applied", new
            {
                slot = __instance.ID,
                hostFlags = snapshot.Flags.Length,
                homeFlags = HomeWorld.HomeFlagCount,
                homeFingerprint = HomeWorld.HomeFingerprint,
                saltTiedUp = p.saltTiedUp,
                saltOwnerX = p.saltOwnerVec.X,
                saltOwnerY = p.saltOwnerVec.Y,
            });
        }

        private static void LoadGamePostfix(Player p)
        {
            if (p != null && p.ID == GameStateManager.mainPlayerIdx) LogKeys("after", p);
        }

        /// <summary>
        /// The game hands out keys and runes that a save's flags imply but its inventory lacks. In the host's world those
        /// flags are the host's, so a guest would keep the host's keys for good; skip it while the home world is set aside.
        /// </summary>
        private static bool RepairCoopCharPrefix(Player __instance) => !(HomeWorld.Active && __instance.ID == GameStateManager.mainPlayerIdx);

        private static void LogKeys(string phase, Player p)
        {
            var (keys, runes) = WorldApply.KeysAndRunes(p);
            CoopRuntime.Log.Event("inv_keys", new { phase, keys, runes });
        }
    }
}
