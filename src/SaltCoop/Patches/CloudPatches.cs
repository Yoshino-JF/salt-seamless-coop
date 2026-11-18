using System.Collections.Generic;
using HarmonyLib;
using ProjectTower.steam;
using SaltCoop.Core;
using SaltCoop.Core.World;

namespace SaltCoop.Patches
{
    /// <summary>Nothing of a session, or of a test profile, is sent to Steam's leaderboards and counts (CloudRules).</summary>
    internal static class CloudPatches
    {
        private static readonly HashSet<string> Logged = new HashSet<string>();

        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(SteamServiceMgr), "GetLeaderboard"),
                new HarmonyMethod(typeof(CloudPatches), nameof(LeaderboardPrefix)));
            harmony.Patch(AccessTools.Method(typeof(SteamServiceMgr), "IncrementStat"),
                new HarmonyMethod(typeof(CloudPatches), nameof(StatPrefix)));
        }

        private static bool MayUpload =>
            CloudRules.MayUpload(CoopRuntime.Options.Role != SessionRole.Solo, CoopRuntime.Options.UsesTestTools);

        private static void Note(string what)
        {
            // Once for each kind: a boss's count is asked for on every blow of some fights.
            if (Logged.Add(what)) CoopRuntime.Log.Event("cloud_upload_skipped", new { what });
        }

        private static bool LeaderboardPrefix(string name, int state)
        {
            if (!CloudRules.IsUpload(state) || MayUpload) return true;
            Note("leaderboard:" + name);
            return false;
        }

        private static bool StatPrefix(string s)
        {
            if (MayUpload) return true;
            Note("stat:" + s);
            return false;
        }
    }
}
