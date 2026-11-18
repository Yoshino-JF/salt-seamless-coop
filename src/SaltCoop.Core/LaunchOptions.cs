using System;
using System.Globalization;

namespace SaltCoop.Core
{
    public enum SessionRole { Solo, Host, Join }

    public enum TransportKind { Loopback, Steam }

    public sealed class OptionsException : Exception
    {
        public OptionsException(string message) : base(message) { }
    }

    public sealed class LaunchOptions
    {
        public string GameDir { get; private set; }
        public string Profile { get; private set; } = "default";
        public SessionRole Role { get; private set; } = SessionRole.Solo;
        public TransportKind Transport { get; private set; } = TransportKind.Loopback;
        public string JoinAddress { get; private set; }
        public int Port { get; private set; } = 27500;
        public string Password { get; private set; } = "";

        /// <summary>A Steam session started without a password: the one remembered in the profile is to be used.</summary>
        public bool NeedsPassword => !MenuMode && Role != SessionRole.Solo && Transport == TransportKind.Steam && string.IsNullOrEmpty(Password);

        /// <summary>
        /// Started with no arguments at all (the player's double click), or with --menu: alone, opening a room or
        /// joining one is picked in the game's title menu (phase 7A), on the profile "main" over Steam unless told otherwise.
        /// </summary>
        public bool MenuMode { get; private set; }

        /// <summary>The name of the file beside the program that marks a developer's copy (release packages have none).</summary>
        public const string DeveloperMarkFile = "SaltCoop.dev";

        /// <summary>A test profile (dev-*, smoke-*) or a test switch: the test console, its keys, quick boss fights.</summary>
        public bool UsesTestTools => SaltCoop.Core.Dev.DevProfiles.IsTestProfile(Profile) || SmokeInput || DevBossBlows > 0;

        /// <summary>
        /// A released copy runs no test tools, whatever is typed on its command line: they change what a fight is, and
        /// a player must not get into them by accident (roadmap, phase 7). Only a copy with the developer's mark does.
        /// </summary>
        public bool MayRun(bool developerMark) => developerMark || !UsesTestTools;

        /// <summary>The way to play is known: at once with a role on the command line, in menu mode once picked.</summary>
        public bool ModeChosen { get; private set; } = true;

        /// <summary>Menu mode: the way to play picked in the title menu.</summary>
        public void Choose(SessionRole role)
        {
            Role = role;
            ModeChosen = true;
            if (role == SessionRole.Join && Transport == TransportKind.Loopback && string.IsNullOrEmpty(JoinAddress)) JoinAddress = "127.0.0.1";
        }

        public void UsePassword(string password) => Password = password ?? "";
        public int? AutoloadSlot { get; private set; }
        public bool SmokeInput { get; private set; }

        /// <summary>Test only: a guest moves its character next to the host's puppet once after joining.</summary>
        public bool SmokeTeleportToHost { get; private set; }

        /// <summary>Test only: the local character is moved to this point once after joining.</summary>
        public (float x, float y)? SmokeTeleport { get; private set; }

        /// <summary>Test only: the host spawns this monster beside itself after entering the world.</summary>
        public string SmokeSpawn { get; private set; }

        /// <summary>Test only: the local character walks to the nearest monster and keeps attacking.</summary>
        public bool SmokeAttack { get; private set; }

        /// <summary>
        /// Test only. Host: holds the spawned monster in its stagger animation five seconds out of every ten.
        /// Guest: walks to the nearest mirror and presses use whenever it is staggered, to execute it.
        /// </summary>
        public bool SmokeStagger { get; private set; }

        /// <summary>
        /// Test only, host: once a guest is in, replays one lethal guest hit on the spawned monster with a melee particle
        /// whose death check looks at the attacker (particle type 5, flags 36), as a real guest's sword did in the owner's test.
        /// </summary>
        public bool SmokeLethalReplay { get; private set; }

        /// <summary>Test only: the local character dies this many seconds after the session starts, to exercise death.</summary>
        public double? SmokeDieAfter { get; private set; }

        /// <summary>Test only, host: like --smoke-stagger but holds the spawned monster knocked down, ready to be stomped.</summary>
        public bool SmokeDown { get; private set; }

        /// <summary>Test only: once in the world, pull the nearest switch that is not pulled yet, as a player would.</summary>
        public bool SmokeWorldMark { get; private set; }

        /// <summary>Test only: a few seconds into the world, log whether this flag is set and its sequence is open.</summary>
        public string SmokeCheckFlag { get; private set; }

        /// <summary>Test only: once in the world, add this much salt to the local player.</summary>
        public int? SmokeGiveSalt { get; private set; }

        /// <summary>Test only: once in the world, add this loot item to the local player's inventory.</summary>
        public string SmokeGiveItem { get; private set; }

        /// <summary>Test only: when a save is opened, log which of these items (comma-separated) its inventory holds.</summary>
        public string SmokeCheckItem { get; private set; }

        /// <summary>Test only, guest: forget the host's world on arrival, to stage a save opened without it.</summary>
        public bool SmokeNoWorld { get; private set; }

        /// <summary>Test only: the local character's health is kept full, so small blows among monsters cannot end a scene in a death.</summary>
        public bool SmokeSturdy { get; private set; }

        /// <summary>Test only, host: the spawned test monster holds its guard and turns round every few seconds, so a guest's
        /// blows come at its shield and at its back in turn; it is kept alive.</summary>
        public bool SmokeGuard { get; private set; }

        /// <summary>Test only, host: an eyeball is spawned above the test monster and wards it in its own way; the test monster
        /// is kept alive.</summary>
        public bool SmokeWard { get; private set; }

        /// <summary>Test only, host: the sanctuary's own NPCs may fight the spawned test monster (other scenes keep them out).</summary>
        public bool SmokeGuardsFight { get; private set; }

        /// <summary>
        /// Test only, host: every blow on a boss or one of its parts takes at least this share of its full health (1/N), so
        /// a fight on a save with strong monsters ends in a few blows. 0: off.
        /// </summary>
        public int SmokeBossBlows { get; private set; }

        /// <summary>Test profiles (dev-*), host: the same for the owner's own test rounds, where a second-playthrough boss
        /// otherwise takes minutes (2026-11-14).</summary>
        public int DevBossBlows { get; private set; }

        /// <summary>Host: how long, in seconds, a guest waits for a silent host before it saves and goes back to its
        /// title (design 5.9; the host's setting reaches every guest).</summary>
        public int WaitSeconds { get; private set; } = 30;

        /// <summary>--wait-seconds was on the command line: it counts before the settings file.</summary>
        public bool WaitSecondsGiven { get; private set; }

        /// <summary>Every blow on a boss takes at least 1/N of its full health; 0: off.</summary>
        public int BossBlows => SmokeBossBlows > 0 ? SmokeBossBlows : DevBossBlows;

        /// <summary>Test only, guest without --autoload: once connected and holding the host's world, this save slot is
        /// opened as a player picking it in the game's menu would, SmokePickAfter seconds later.</summary>
        public int? SmokePickSlot { get; private set; }
        public double SmokePickAfter { get; private set; }

        /// <summary>Test only: at the title screen a new character is made in the first free slot with the game's default
        /// choices, as going through the creation menus and pressing "venture forth" does (a guest waits until it is
        /// connected and holds the host's world).</summary>
        public bool SmokeNewCharacter { get; private set; }
        public double DelayMs { get; private set; }
        public double JitterMs { get; private set; }
        public double LossRate { get; private set; }

        public static LaunchOptions Parse(string[] args)
        {
            var o = new LaunchOptions { GameDir = Environment.GetEnvironmentVariable("SALT_GAME_DIR") };
            var host = false;
            var join = false;
            var menu = args.Length == 0;
            var profileGiven = false;
            var transportGiven = false;

            for (var i = 0; i < args.Length; i++)
            {
                var a = args[i];
                switch (a)
                {
                    case "--host": host = true; break;
                    case "--menu": menu = true; break;
                    case "--smoke-input": o.SmokeInput = true; break;
                    case "--smoke-teleport-to-host": o.SmokeTeleportToHost = true; break;
                    case "--smoke-spawn": o.SmokeSpawn = Value(args, ref i); break;
                    case "--smoke-attack": o.SmokeAttack = true; break;
                    case "--smoke-teleport": o.SmokeTeleport = Point(args, ref i); break;
                    case "--smoke-stagger": o.SmokeStagger = true; break;
                    case "--smoke-lethal-replay": o.SmokeLethalReplay = true; break;
                    case "--smoke-die-after": o.SmokeDieAfter = NonNegative(args, ref i); break;
                    case "--smoke-down": o.SmokeDown = true; break;
                    case "--smoke-world-mark": o.SmokeWorldMark = true; break;
                    case "--smoke-check-flag": o.SmokeCheckFlag = Value(args, ref i); break;
                    case "--smoke-give-salt": o.SmokeGiveSalt = Int(args, ref i); break;
                    case "--smoke-give-item": o.SmokeGiveItem = Value(args, ref i); break;
                    case "--smoke-check-item": o.SmokeCheckItem = Value(args, ref i); break;
                    case "--smoke-no-world": o.SmokeNoWorld = true; break;
                    case "--smoke-sturdy": o.SmokeSturdy = true; break;
                    case "--smoke-guard": o.SmokeGuard = true; break;
                    case "--smoke-ward": o.SmokeWard = true; break;
                    case "--smoke-guards-fight": o.SmokeGuardsFight = true; break;
                    case "--smoke-boss-blows": o.SmokeBossBlows = Int(args, ref i); break;
                    case "--dev-boss-blows": o.DevBossBlows = Int(args, ref i); break;
                    case "--wait-seconds":
                        o.WaitSeconds = Int(args, ref i);
                        o.WaitSecondsGiven = true;
                        if (o.WaitSeconds < 10 || o.WaitSeconds > 255) throw new OptionsException("--wait-seconds 必须在 10 到 255 之间");
                        break;
                    case "--smoke-new-character": o.SmokeNewCharacter = true; break;
                    case "--smoke-pick-slot": o.SmokePickSlot = Int(args, ref i); break;
                    case "--smoke-pick-after": o.SmokePickAfter = NonNegative(args, ref i); break;
                    case "--join":
                        join = true;
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) o.JoinAddress = args[++i];
                        break;
                    case "--game-dir": o.GameDir = Value(args, ref i); break;
                    case "--profile": o.Profile = Value(args, ref i); profileGiven = true; break;
                    case "--password": o.Password = Value(args, ref i); break;
                    case "--port": o.Port = Int(args, ref i); break;
                    case "--autoload": o.AutoloadSlot = Int(args, ref i); break;
                    case "--delay-ms": o.DelayMs = NonNegative(args, ref i); break;
                    case "--jitter-ms": o.JitterMs = NonNegative(args, ref i); break;
                    case "--loss":
                        o.LossRate = Double(args, ref i);
                        if (o.LossRate < 0 || o.LossRate > 1) throw new OptionsException("--loss 必须在 0 到 1 之间");
                        break;
                    case "--transport":
                        var t = Value(args, ref i);
                        transportGiven = true;
                        if (t == "loopback") o.Transport = TransportKind.Loopback;
                        else if (t == "steam") o.Transport = TransportKind.Steam;
                        else throw new OptionsException("--transport 只能是 loopback 或 steam");
                        break;
                    default:
                        throw new OptionsException("未知参数：" + a);
                }
            }

            if (host && join) throw new OptionsException("--host 和 --join 不能同时使用");
            if (menu && (host || join)) throw new OptionsException("--menu 不能和 --host、--join 一起使用");
            if (menu)
            {
                o.MenuMode = true;
                o.ModeChosen = false;
                if (!profileGiven) o.Profile = "main";
                if (!transportGiven) o.Transport = TransportKind.Steam;
            }
            if (!o.SmokeInput && (o.SmokeTeleportToHost || o.SmokeTeleport != null || o.SmokeSpawn != null || o.SmokeAttack || o.SmokeStagger || o.SmokeLethalReplay || o.SmokeDieAfter != null || o.SmokeDown
                || o.SmokeWorldMark || o.SmokeCheckFlag != null || o.SmokeGiveSalt != null || o.SmokeGiveItem != null || o.SmokeCheckItem != null || o.SmokeNoWorld || o.SmokeSturdy || o.SmokeGuard || o.SmokeWard || o.SmokeGuardsFight || o.SmokeBossBlows > 0 || o.SmokePickSlot != null || o.SmokeNewCharacter))
                throw new OptionsException("测试开关只能和 --smoke-input 一起使用");
            if (o.DevBossBlows > 0 && !SaltCoop.Core.Dev.DevProfiles.IsTestProfile(o.Profile))
                throw new OptionsException("--dev-boss-blows 只能在测试档（dev-*）里使用");
            o.Role = host ? SessionRole.Host : join ? SessionRole.Join : SessionRole.Solo;
            if (join && o.Transport == TransportKind.Loopback && string.IsNullOrEmpty(o.JoinAddress))
                throw new OptionsException("回环传输下 --join 必须带地址，例如 --join 127.0.0.1:27500");
            return o;
        }

        private static (float, float) Point(string[] args, ref int i)
        {
            var name = args[i];
            var parts = Value(args, ref i).Split(',');
            if (parts.Length == 2
                && float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
                && float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y))
                return (x, y);
            throw new OptionsException("参数必须是 x,y 形式的坐标：" + name);
        }

        private static string Value(string[] args, ref int i)
        {
            if (i + 1 >= args.Length) throw new OptionsException("参数缺少取值：" + args[i]);
            return args[++i];
        }

        private static int Int(string[] args, ref int i)
        {
            var name = args[i];
            if (!int.TryParse(Value(args, ref i), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                throw new OptionsException("参数必须是整数：" + name);
            return v;
        }

        private static double Double(string[] args, ref int i)
        {
            var name = args[i];
            if (!double.TryParse(Value(args, ref i), NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                throw new OptionsException("参数必须是数字：" + name);
            return v;
        }

        private static double NonNegative(string[] args, ref int i)
        {
            var name = args[i];
            var v = Double(args, ref i);
            if (v < 0) throw new OptionsException("参数不能是负数：" + name);
            return v;
        }
    }
}
