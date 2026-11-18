using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using SaltCoop.Core;

namespace SaltCoop
{
    /// <summary>
    /// Entry point. Prepares the process so the unmodified game can run from the mod's folder. This class must not touch
    /// any game type: those assemblies only become loadable once the resolver below is registered.
    /// </summary>
    internal static class Program
    {
        private const string SteamAppId = "283640";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string path);

        [STAThread]
        private static int Main(string[] args)
        {
            // A window program (phase 7A): there is no console unless the output is redirected (the test scripts do).
            try { Console.OutputEncoding = Encoding.UTF8; }
            catch (IOException) { }
            Notify.Quiet = Array.IndexOf(args, "--smoke-input") >= 0;

            LaunchOptions options;
            try
            {
                options = LaunchOptions.Parse(args);
            }
            catch (OptionsException e)
            {
                return Fail(ExitCodes.BadOptions, e.Message);
            }

            if (!options.MayRun(File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, LaunchOptions.DeveloperMarkFile))))
                return Fail(ExitCodes.BadOptions, "这是发布版，不带测试工具：测试档（dev-*、smoke-*）和测试开关不能使用。请直接双击 SaltCoop.exe。");

            var gameDir = options.GameDir ?? FindGame();
            if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir))
                return Fail(ExitCodes.BadPath, "找不到《盐与避难所》的安装位置。请确认游戏已经通过 Steam 安装；也可以重新启动本程序，在弹出的窗口里选择游戏所在的文件夹（里面有 salt.exe）。");

            var saltExe = Path.Combine(gameDir, "salt.exe");
            if (!File.Exists(saltExe))
                return Fail(ExitCodes.BadPath, "游戏目录里没有 salt.exe：" + gameDir);

            var fingerprint = GameFingerprint.Compute(saltExe);
            if (fingerprint != GameFingerprint.Supported)
                return Fail(ExitCodes.BadVersion, "这个游戏版本还不受支持，请确认游戏已更新到最新版本，或等待 MOD 更新。\n文件指纹：" + fingerprint);

            Environment.SetEnvironmentVariable("SteamAppId", SteamAppId);
            Environment.SetEnvironmentVariable("SteamGameId", SteamAppId);
            SetDllDirectory(gameDir);
            Directory.SetCurrentDirectory(gameDir);
            RegisterResolver(gameDir);

            int code;
            try
            {
                code = Start(options, gameDir, fingerprint);
            }
            catch (Exception e)
            {
                code = Fail(ExitCodes.BootFailed, "运行出错：" + ExceptionText.Describe(e));
            }

            // The game leaves foreground threads running (Steam refresh), which would keep a failed process alive forever.
            Environment.Exit(code);
            return code;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Start(LaunchOptions options, string gameDir, string fingerprint) => Boot.Run(options, gameDir, fingerprint);

        private static void RegisterResolver(string gameDir)
        {
            var modDir = AppDomain.CurrentDomain.BaseDirectory;
            AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
            {
                var name = new AssemblyName(e.Name).Name;
                foreach (var dir in new[] { gameDir, modDir })
                {
                    foreach (var ext in new[] { ".dll", ".exe" })
                    {
                        var path = Path.Combine(dir, name + ext);
                        if (File.Exists(path)) return Assembly.UnsafeLoadFrom(path);
                    }
                }
                return null;
            };
        }

        private static string ModRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), "Salt and Sanctuary Seamless");

        /// <summary>
        /// Where the game is, on any player's machine: the folder pointed at last time, the mod's own folder and the one
        /// above it (unpacked into the game's), every place Steam records itself at; and when it is in none of them, a
        /// window to point at it once, which is remembered.
        /// </summary>
        private static string FindGame()
        {
            var own = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            var direct = new[] { GameLocator.Remembered(ModRoot), own, Path.GetDirectoryName(own) };
            var found = GameLocator.FindAmong(direct, SteamPaths());
            if (found != null || Notify.Quiet || Notify.OutputIsRead) return found;
            return AskForGame();
        }

        private static string[] SteamPaths()
        {
            var paths = new System.Collections.Generic.List<string>();
            void Add(RegistryKey root, string key, string value)
            {
                try
                {
                    using (var steam = root.OpenSubKey(key)) paths.Add(steam?.GetValue(value) as string);
                }
                catch (Exception e) when (e is System.Security.SecurityException || e is UnauthorizedAccessException || e is IOException) { }
            }
            Add(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath");
            Add(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
            Add(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath");
            return paths.ToArray();
        }

        private static string AskForGame()
        {
            while (true)
            {
                using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
                {
                    dialog.Description = "没有自动找到《盐与避难所》。请选择游戏所在的文件夹（里面有 salt.exe）。在 Steam 里右键游戏 → 管理 → 浏览本地文件，可以看到它的位置。";
                    dialog.ShowNewFolderButton = false;
                    if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return null;
                    if (GameLocator.HasGame(dialog.SelectedPath))
                    {
                        GameLocator.Remember(ModRoot, dialog.SelectedPath);
                        return dialog.SelectedPath;
                    }
                    Notify.Error("这个文件夹里没有 salt.exe，请重新选择。");
                }
            }
        }

        private static int Fail(int code, string message)
        {
            Notify.Error(message);
            return code;
        }
    }

    /// <summary>
    /// Why the mod cannot start or must stop. There is no console window to read it in, so it is shown in a message
    /// box; test runs (which read the redirected output) get no box. Touches no game type.
    /// </summary>
    internal static class Notify
    {
        private const string Caption = "\u76d0\u4e0e\u907f\u96be\u6240 \u65e0\u7f1d\u8054\u673a";
        private const uint IconError = 0x10;

        public static bool Quiet;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetStdHandle(int which);

        private const int StandardError = -12;

        /// <summary>Somebody reads the error output (a script, a terminal that redirects it): no box, which would
        /// wait for a click nobody is there to make. A double click gives the program no output at all.</summary>
        public static bool OutputIsRead
        {
            get
            {
                var handle = GetStdHandle(StandardError);
                return handle != IntPtr.Zero && handle != new IntPtr(-1);
            }
        }

        public static void Error(string message)
        {
            try { Console.Error.WriteLine(message); }
            catch (IOException) { }
            if (!Quiet && !OutputIsRead) MessageBoxW(IntPtr.Zero, message, Caption, IconError);
        }
    }

    internal static class ExitCodes
    {
        public const int Ok = 0;
        public const int BadOptions = 2;
        public const int BadPath = 3;
        public const int BadVersion = 4;
        public const int SteamUnavailable = 5;
        public const int BootFailed = 6;
    }
}
