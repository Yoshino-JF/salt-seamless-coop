using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace SaltCoop.Core
{
    /// <summary>Finds the game through Steam's list of library folders, since it can live on any drive.</summary>
    public static class GameLocator
    {
        private static readonly Regex PathEntry = new Regex("\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled);

        private const string UsualFolder = "Salt and Sanctuary", Manifest = "appmanifest_283640.acf", RememberedFile = "game-dir.txt";
        private static readonly Regex InstallDir = new Regex("\"installdir\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled);

        public static string Find(string steamPath)
        {
            if (string.IsNullOrEmpty(steamPath)) return null;

            foreach (var library in Libraries(steamPath))
            {
                foreach (var folder in Folders(library))
                {
                    var game = Path.Combine(library, "steamapps", "common", folder);
                    if (HasGame(game)) return game;
                }
            }
            return null;
        }

        /// <summary>
        /// The game's folder, for a release that must start on any player's machine: folders given directly first (the
        /// one remembered from last time, the mod's own folder), then every place Steam may be recorded at. Null when
        /// it is in none of them: the player is then asked to point at it once.
        /// </summary>
        public static string FindAmong(IEnumerable<string> direct, IEnumerable<string> steamPaths)
        {
            foreach (var dir in direct)
            {
                if (HasGame(dir)) return dir;
            }
            foreach (var steam in steamPaths)
            {
                var game = Find(steam);
                if (game != null) return game;
            }
            return null;
        }

        public static bool HasGame(string dir)
        {
            try { return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "salt.exe")); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) { return false; }
        }

        /// <summary>The folder the player pointed at, kept in the mod's own folder under Documents.</summary>
        public static string Remembered(string modRoot)
        {
            try
            {
                var file = Path.Combine(modRoot, RememberedFile);
                return File.Exists(file) ? File.ReadAllText(file).Trim() : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        public static void Remember(string modRoot, string gameDir)
        {
            try
            {
                Directory.CreateDirectory(modRoot);
                File.WriteAllText(Path.Combine(modRoot, RememberedFile), gameDir);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        /// <summary>The folder Steam says the game is installed in (its manifest), then the usual one.</summary>
        private static IEnumerable<string> Folders(string library)
        {
            string text = null;
            try { text = File.ReadAllText(Path.Combine(library, "steamapps", Manifest)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            var named = text != null ? InstallDir.Match(text) : Match.Empty;
            if (named.Success && named.Groups[1].Value != UsualFolder) yield return named.Groups[1].Value.Replace("\\\\", "\\");
            yield return UsualFolder;
        }

        private static IEnumerable<string> Libraries(string steamPath)
        {
            yield return steamPath;

            string text;
            try
            {
                text = File.ReadAllText(Path.Combine(steamPath, "steamapps", "libraryfolders.vdf"));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                yield break;
            }

            foreach (Match match in PathEntry.Matches(text))
                yield return match.Groups[1].Value.Replace("\\\\", "\\");
        }
    }
}
