using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace SaltCoop.Core.Session
{
    /// <summary>
    /// What a player may set (design 5.10), in a text file in the profile's config folder. It is written with the
    /// defaults and a few words on each line the first time, and only read after that. The host's values count: the
    /// boss's health is the host's to keep, and the wait for a silent host reaches every guest in its welcome.
    /// </summary>
    public sealed class CoopConfig
    {
        public const string FileName = "coop.ini";
        private const string BossKey = "boss_health_bonus_percent", WaitKey = "host_wait_seconds";

        /// <summary>A boss has this much more health for every player in the fight beyond the first (design 5.4: 70).</summary>
        public int BossHealthBonusPercent { get; private set; } = 70;

        /// <summary>How long a guest waits for a silent host before it saves and goes back to its title (design 5.9: 30).</summary>
        public int HostWaitSeconds { get; private set; } = 30;

        public static string DefaultText =>
            "# \u76d0\u4e0e\u907f\u96be\u6240 \u65e0\u7f1d\u8054\u673a \u8bbe\u7f6e\uff08\u4ee5\u623f\u4e3b\u7684\u4e3a\u51c6\uff1b\u6539\u5b8c\u91cd\u65b0\u542f\u52a8\u6e38\u620f\u751f\u6548\uff09\r\n" +
            "\r\n" +
            "# Boss \u8840\u91cf\u52a0\u6210\uff1aBoss \u6218\u91cc\u6bcf\u591a\u4e00\u540d\u73a9\u5bb6\uff0cBoss \u7684\u8840\u91cf\u589e\u52a0\u767e\u5206\u4e4b\u591a\u5c11\u3002\r\n" +
            "# 70 \u662f\u9ed8\u8ba4\u503c\uff08\u4e24\u4e2a\u4eba\u6253\u5c31\u662f 170% \u7684\u8840\uff09\uff1b0 \u8868\u793a\u548c\u5355\u4eba\u4e00\u6837\uff1b\u8303\u56f4 0 \u5230 1000\u3002\r\n" +
            BossKey + " = 70\r\n" +
            "\r\n" +
            "# \u623f\u4e3b\u7684\u7f51\u7edc\u4e2d\u65ad\u65f6\uff0c\u5ba2\u673a\u7b49\u591a\u5c11\u79d2\u624d\u4fdd\u5b58\u5e76\u56de\u5230\u6807\u9898\u753b\u9762\u3002\u9ed8\u8ba4 30\uff1b\u8303\u56f4 10 \u5230 255\u3002\r\n" +
            WaitKey + " = 30\r\n";

        public static CoopConfig Parse(string text)
        {
            var c = new CoopConfig();
            foreach (var raw in (text ?? "").Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                var at = line.IndexOf('=');
                if (at < 0) continue;
                var key = line.Substring(0, at).Trim();
                if (!int.TryParse(line.Substring(at + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) continue;
                if (key == BossKey) c.BossHealthBonusPercent = Math.Max(0, Math.Min(1000, value));
                else if (key == WaitKey) c.HostWaitSeconds = Math.Max(10, Math.Min(255, value));
            }
            return c;
        }

        /// <summary>Reads the file; the first time, writes it with the defaults. A file that cannot be read or written gives the defaults.</summary>
        public static CoopConfig Load(string configDir)
        {
            try
            {
                var file = Path.Combine(configDir, FileName);
                if (File.Exists(file)) return Parse(File.ReadAllText(file, Encoding.UTF8));
                Directory.CreateDirectory(configDir);
                // With a byte order mark, so Notepad shows the Chinese notes as they are.
                File.WriteAllText(file, DefaultText, new UTF8Encoding(true));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
            }
            return new CoopConfig();
        }
    }
}
