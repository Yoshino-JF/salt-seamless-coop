using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using ProjectTower.config;
using ProjectTower.storage;
using SaltCoop.Core;

namespace SaltCoop.Patches
{
    /// <summary>
    /// Sends saves, config and logs to the mod's profile. StorageJob.OSSaveDir and ConfigMgr.OSConfigDir are static fields
    /// initialised from these methods, so patches must land before the types initialise; Verify checks that they did.
    /// </summary>
    internal static class PathPatches
    {
        public static void Apply(Harmony harmony)
        {
            var saveDir = new HarmonyMethod(typeof(PathPatches), nameof(SaveDirPrefix));
            harmony.Patch(AccessTools.Method(typeof(StorageJob), "GetSaveDir"), saveDir);
            harmony.Patch(AccessTools.Method(typeof(StorageJob), "GetNewSaveDir"), saveDir);

            var configDir = new HarmonyMethod(typeof(PathPatches), nameof(ConfigDirPrefix));
            harmony.Patch(AccessTools.Method(typeof(ConfigMgr), "GetNewDirectory"), configDir);
            harmony.Patch(AccessTools.Method(typeof(ConfigMgr), "GetConfigDir"), configDir);

            // MigrateSaves passes status text to GameLog.Init, which treats it as a folder and creates it in the game directory.
            // A profile never needs migrating, so skip it.
            harmony.Patch(AccessTools.Method(typeof(StorageJob), "MigrateSaves"), new HarmonyMethod(typeof(PathPatches), nameof(SkipPrefix)));

            var program = typeof(ProjectTower.Game1).Assembly.GetType("ProjectTower.Program");
            harmony.Patch(AccessTools.Method(program, "GetLogDir"), new HarmonyMethod(typeof(PathPatches), nameof(LogDirPrefix)));
        }

        /// <summary>Forces the static fields to initialise and confirms that they point into the profile.</summary>
        public static bool Verify(ProfileStore profile)
        {
            var saveField = AccessTools.Field(typeof(StorageJob), "OSSaveDir");
            var configField = AccessTools.Field(typeof(ConfigMgr), "OSConfigDir");
            var save = saveField?.GetValue(null) as string;
            var config = configField?.GetValue(null) as string;
            CoopRuntime.Log.Event("paths", new { save, config });
            return Same(save, profile.SaveDir) && Same(config, profile.ConfigDir);
        }

        private static bool Same(string a, string b) =>
            a != null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

        private static bool SkipPrefix() => false;

        private static bool SaveDirPrefix(ref string __result)
        {
            __result = CoopRuntime.Profile.SaveDir;
            return false;
        }

        private static bool ConfigDirPrefix(ref string __result)
        {
            __result = CoopRuntime.Profile.ConfigDir;
            return false;
        }

        private static bool LogDirPrefix(ref string __result)
        {
            __result = CoopRuntime.Profile.LogDir;
            return false;
        }
    }
}
