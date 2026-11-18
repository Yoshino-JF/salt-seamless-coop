using System;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.player;
using ProjectTower.storage;

namespace SaltCoop.Game
{
    /// <summary>
    /// Extra saves for a guest in the host's world (design 5.8): the game saves on rest, death and quitting; this adds a
    /// save every minute, two seconds after picking something up, and two seconds after the world gains flags (a boss
    /// falls, a door opens). Every save goes through the game's own WriteCharSave, so the home world is restored on it.
    /// </summary>
    internal static class GuestSaves
    {
        private const double TimerSeconds = 60, AfterChangeSeconds = 2;
        private const int GameStatePlaying = 1;

        private static readonly MethodInfo WriteCharSave = AccessTools.Method(typeof(Player), "WriteCharSave");

        private static double _nextTimer = -1, _dueAt = -1;
        private static string _dueReason;
        private static int _lastItems = -1, _lastFlags = -1;

        /// <summary>Why the save being written right now was made; "game" for the game's own saves.</summary>
        public static string Reason { get; private set; } = "game";

        public static void Update(double now)
        {
            var p = GameStateManager.GetMainPlayer();
            var c = GameStateManager.GetMainCharacter();
            if (!HomeWorld.Active || !WorldEntry.IsWorldReady || p == null || c == null)
            {
                _nextTimer = _dueAt = -1;
                _lastItems = _lastFlags = -1;
                return;
            }

            if (_nextTimer < 0) _nextTimer = now + TimerSeconds;
            var items = p.playerInv.inventory.Where(l => l != null).Sum(l => Math.Max(1, l.count));
            if (_lastItems >= 0 && items > _lastItems) Schedule(now + AfterChangeSeconds, "pickup");
            _lastItems = items;
            if (_lastFlags >= 0 && p.flags.Count > _lastFlags) Schedule(now + AfterChangeSeconds, "world");
            _lastFlags = p.flags.Count;
            if (now >= _nextTimer) Schedule(now, "timer");

            if (_dueAt >= 0 && now >= _dueAt && CanSave(c)) Save(p, c, _dueReason, now);
        }

        /// <summary>Saves at once (smoke requests); returns false while the character cannot be saved.</summary>
        public static bool SaveNow(string reason, double now)
        {
            var p = GameStateManager.GetMainPlayer();
            var c = GameStateManager.GetMainCharacter();
            if (!HomeWorld.Active || p == null || !CanSave(c)) return false;
            Save(p, c, reason, now);
            return true;
        }

        /// <summary>Keeps the save as it was before this session, once per load into the host's world.</summary>
        public static void Backup(int slot)
        {
            try
            {
                var file = Path.Combine(StorageJob.OSSaveDir, "dat" + slot + ".slv");
                if (!File.Exists(file)) return;
                File.Copy(file, file + ".coop-backup", true);
                CoopRuntime.Log.Event("save_backup", new { slot, bytes = new FileInfo(file).Length });
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                CoopRuntime.Log.Event("save_backup_failed", new { slot, message = e.Message });
            }
        }

        private static void Schedule(double at, string reason)
        {
            // Several pickups within the delay make one save.
            if (_dueAt >= 0 && _dueAt <= at) return;
            _dueAt = at;
            _dueReason = reason;
        }

        private static bool CanSave(Character c) =>
            c != null && c.hp > 0f && c.dyingFrame <= 0f && GameStateManager.gameState == GameStatePlaying;

        private static void Save(Player p, Character c, string reason, double now)
        {
            Reason = reason;
            try
            {
                WriteCharSave.Invoke(p, new object[] { c });
            }
            finally
            {
                Reason = "game";
            }
            _dueAt = -1;
            _nextTimer = now + TimerSeconds;
        }
    }
}
