using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using SaltCoop.Core;
using SaltCoop.Patches;

namespace SaltCoop
{
    /// <summary>Second stage of startup: the game's assemblies are resolvable here. Applies the patches, then runs the game.</summary>
    internal static class Boot
    {
        private static bool IsSteamRunning()
        {
            try { return Steamworks.SteamAPI.IsSteamRunning(); }
            catch (DllNotFoundException) { return false; }
        }

        public static int Run(LaunchOptions options, string gameDir, string fingerprint)
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            var original = Path.Combine(documents, "Salt and Sanctuary");

            ProfileStore profile;
            try
            {
                profile = new ProfileStore(Path.Combine(documents, "Salt and Sanctuary Seamless"), options.Profile);
            }
            catch (ArgumentException e)
            {
                Notify.Error(e.Message);
                return ExitCodes.BadOptions;
            }

            var modRoot = Path.Combine(documents, "Salt and Sanctuary Seamless");
            // The one profile "main" starts from the host or guest profile a player had before (phase 7A).
            profile.EnsureInitialized(Path.Combine(original, "savedata"), Path.Combine(original, "config"), ProfileStore.EarlierFor(modRoot, options.Profile));

            if (options.NeedsPassword)
            {
                // The launcher was given none: the one typed last time (kept once a room was opened or found with it).
                options.UsePassword(SaltCoop.Core.Session.PasswordStore.Load(profile.ConfigDir));
                if (options.NeedsPassword)
                {
                    Notify.Error("第一次联机请输入房间密码");
                    return ExitCodes.BadOptions;
                }
            }

            CoopRuntime.Profile = profile;
            CoopRuntime.Config = SaltCoop.Core.Session.CoopConfig.Load(profile.ConfigDir);
            CoopRuntime.Options = options;
            CoopRuntime.Fingerprint = fingerprint;
            CoopRuntime.Log = new DiagLog(Path.Combine(profile.LogDir, "saltcoop.jsonl"));
            CoopRuntime.Log.Event("boot", new { profile = options.Profile, gameDir, role = options.Role.ToString(), menu = options.MenuMode, version = ModInfo.Version, protocol = Core.Protocol.PacketCodec.ProtocolVersion, bossBonus = CoopRuntime.Config.BossHealthBonusPercent, hostWait = CoopRuntime.Config.HostWaitSeconds });
            // The game's own crash handler calls Exception.ToString(), which fails when the stack holds patched methods,
            // so it writes nothing. Record the crash here first.
            AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
            {
                try { CoopRuntime.Log.Event("unhandled_exception", new { description = ExceptionText.Describe(e.ExceptionObject as Exception) }); }
                catch (Exception) { }
            };

            var harmony = new Harmony("saltcoop");
            PathPatches.Apply(harmony);
            FramePatches.Apply(harmony);
            FramePatches.ApplyExit(harmony);
            PuppetPatches.Apply(harmony);
            Game.SharedPrayers.Install(harmony);
            ActiveAreaPatches.Apply(harmony);
            HitPatches.Apply(harmony);
            MirrorPatches.Apply(harmony);
            WorldPatches.Apply(harmony);
            DevOverlayPatches.Apply(harmony);
            KillPatches.Apply(harmony);
            LootPatches.Apply(harmony);
            BossPatches.Apply(harmony);
            SanctuaryPatches.Apply(harmony);
            NpcPatches.Apply(harmony);
            EndingPatches.Apply(harmony);
            MenuPatches.Apply(harmony);
            CloudPatches.Apply(harmony);

            if (!PathPatches.Verify(profile))
            {
                CoopRuntime.Log.Event("path_redirect_failed");
                Notify.Error("无法把存档重定向到 MOD 目录，为了保护原版存档，已停止启动。");
                return ExitCodes.BootFailed;
            }

            // MonoGame locates content from the application base, which is the mod's folder here.
            AccessTools.Property(typeof(Microsoft.Xna.Framework.TitleContainer), "Location").SetValue(null, gameDir, null);

            if (options.Role != SessionRole.Solo && options.Transport == TransportKind.Steam && !IsSteamRunning())
            {
                CoopRuntime.Log.Event("steam_unavailable");
                Notify.Error("Steam 没有运行，请先启动 Steam 并登录拥有《盐与避难所》的账号");
                return ExitCodes.SteamUnavailable;
            }

            var main = typeof(ProjectTower.Game1).Assembly.GetType("ProjectTower.Program")
                .GetMethod("Main", BindingFlags.NonPublic | BindingFlags.Static);
            main.Invoke(null, new object[] { new string[0] });
            CoopRuntime.OnExit();
            CoopRuntime.Log.Event("game_exited");
            return ExitCodes.Ok;
        }
    }
}
