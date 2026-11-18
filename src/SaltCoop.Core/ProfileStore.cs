using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SaltCoop.Core
{
    /// <summary>
    /// The mod's own save, config and log folders. The original save folder is only ever read, and only once per profile,
    /// so later changes on either side never overwrite the other.
    /// </summary>
    public sealed class ProfileStore
    {
        private const string Marker = ".initialized";
        private readonly string _home;

        public ProfileStore(string rootDir, string profile)
        {
            if (string.IsNullOrWhiteSpace(profile) || profile == "." || profile == ".."
                || profile.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException("档案名不合法：" + profile, nameof(profile));

            _home = Path.Combine(rootDir, "profiles", profile);
            SaveDir = Path.Combine(_home, "savedata");
            ConfigDir = Path.Combine(_home, "config");
            LogDir = Path.Combine(_home, "logs");
        }

        public string SaveDir { get; }
        public string ConfigDir { get; }
        public string LogDir { get; }

        /// <summary>
        /// The profiles a player had before the one profile "main" (phase 7A): the host's, then the guest's. Other
        /// profiles have none.
        /// </summary>
        public static KeyValuePair<string, string>[] EarlierFor(string rootDir, string profile)
        {
            if (profile != "main") return new KeyValuePair<string, string>[0];
            return new[] { "host", "guest" }
                .Select(name => Path.Combine(rootDir, "profiles", name))
                .Select(home => new KeyValuePair<string, string>(Path.Combine(home, "savedata"), Path.Combine(home, "config")))
                .ToArray();
        }

        /// <summary>
        /// Makes the folders and, the first time only, fills them: from the first of the earlier profiles (save folder,
        /// config folder) that holds a save, whole and nothing from the others; with none, from the original game's.
        /// The sources are only read.
        /// </summary>
        public void EnsureInitialized(string originalSaveDir, string originalConfigDir = null, IEnumerable<KeyValuePair<string, string>> earlier = null)
        {
            Directory.CreateDirectory(SaveDir);
            Directory.CreateDirectory(ConfigDir);
            Directory.CreateDirectory(LogDir);

            var marker = Path.Combine(_home, Marker);
            if (File.Exists(marker)) return;

            foreach (var source in earlier ?? Enumerable.Empty<KeyValuePair<string, string>>())
            {
                if (!Directory.Exists(source.Key) || Directory.GetFiles(source.Key, "*.slv").Length == 0) continue;
                originalSaveDir = source.Key;
                originalConfigDir = source.Value;
                // The room password typed there goes along.
                var password = Path.Combine(source.Value, Session.PasswordStore.FileName);
                var kept = Path.Combine(ConfigDir, Session.PasswordStore.FileName);
                if (File.Exists(password) && !File.Exists(kept)) File.Copy(password, kept);
                break;
            }

            if (Directory.Exists(originalSaveDir))
            {
                // Each slot has a .slv and, for randomizer games, a .rand. Existing targets mean an earlier run was interrupted.
                foreach (var pattern in new[] { "*.slv", "*.rand" })
                {
                    foreach (var file in Directory.GetFiles(originalSaveDir, pattern))
                    {
                        var target = Path.Combine(SaveDir, Path.GetFileName(file));
                        if (!File.Exists(target)) File.Copy(file, target);
                    }
                }
            }

            if (originalConfigDir != null)
            {
                var source = Path.Combine(originalConfigDir, "config.ini");
                var target = Path.Combine(ConfigDir, "config.ini");
                if (File.Exists(source) && !File.Exists(target)) File.Copy(source, target);
            }

            File.WriteAllText(marker, DateTime.UtcNow.ToString("o"));
        }
    }
}
