using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SaltCoop.Core.Dev
{
    /// <summary>
    /// What the save-split test kit gave a guest in the host's world, and what the guest had before: enough to check, when
    /// its own save is opened alone, that only the right things came home (design 5.6, 5.8).
    /// </summary>
    public sealed class KitRecord
    {
        public readonly string HomeFingerprint;
        public readonly int Slot;
        public readonly int SaltBefore, SaltGiven;
        /// <summary>Items that must come home (one more than before): gear and prayers.</summary>
        public readonly Dictionary<string, int> Kept;
        /// <summary>Items that must stay behind (as many as before): keys and runes.</summary>
        public readonly Dictionary<string, int> LeftBehind;

        public KitRecord(string homeFingerprint, int saltBefore, int saltGiven, Dictionary<string, int> kept, Dictionary<string, int> leftBehind,
            int slot = -1)
        {
            HomeFingerprint = homeFingerprint;
            Slot = slot;
            SaltBefore = saltBefore;
            SaltGiven = saltGiven;
            Kept = kept;
            LeftBehind = leftBehind;
        }

        public string ToText() =>
            "home=" + HomeFingerprint + "\n" +
            "slot=" + Slot.ToString(CultureInfo.InvariantCulture) + "\n" +
            "salt=" + SaltBefore.ToString(CultureInfo.InvariantCulture) + "+" + SaltGiven.ToString(CultureInfo.InvariantCulture) + "\n" +
            "keep=" + Join(Kept) + "\n" +
            "leave=" + Join(LeftBehind) + "\n";

        private static string Join(Dictionary<string, int> d) => string.Join(",", d.Select(p => p.Key + ":" + p.Value.ToString(CultureInfo.InvariantCulture)));

        public static KitRecord Parse(string text)
        {
            if (text == null) return null;
            try
            {
                var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Contains("="))
                    .ToDictionary(l => l.Substring(0, l.IndexOf('=')), l => l.Substring(l.IndexOf('=') + 1));
                if (!lines.TryGetValue("home", out var home) || !lines.TryGetValue("salt", out var salt)
                    || !lines.TryGetValue("keep", out var keep) || !lines.TryGetValue("leave", out var leave)) return null;
                var parts = salt.Split('+');
                var slot = lines.TryGetValue("slot", out var s) ? int.Parse(s, CultureInfo.InvariantCulture) : -1;
                return new KitRecord(home, int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture),
                    Counts(keep), Counts(leave), slot);
            }
            catch (FormatException)
            {
                return null;
            }
            catch (IndexOutOfRangeException)
            {
                return null;
            }
        }

        private static Dictionary<string, int> Counts(string s) =>
            s.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(':'))
                .ToDictionary(p => p[0], p => int.Parse(p[1], CultureInfo.InvariantCulture));
    }

    /// <summary>The record's file: written when the kit is taken and put aside once it has been checked.</summary>
    public static class KitRecordFile
    {
        public static void Save(string path, KitRecord record) => File.WriteAllText(path, record.ToText());

        /// <summary>The record waiting to be checked, or null.</summary>
        public static KitRecord Read(string path) => File.Exists(path) ? KitRecord.Parse(File.ReadAllText(path)) : null;

        /// <summary>
        /// One check per kit: the record is renamed so later loads leave it alone. An earlier kit's checked record is
        /// replaced; a profile takes the kit again after every new build.
        /// </summary>
        public static void MarkChecked(string path)
        {
            var done = path + ".checked";
            if (File.Exists(done)) File.Delete(done);
            File.Move(path, done);
        }
    }

    public sealed class KitCheck
    {
        public readonly string What;
        public readonly bool Ok;
        public readonly string Detail;

        public KitCheck(string what, bool ok, string detail)
        {
            What = what;
            Ok = ok;
            Detail = detail;
        }
    }

    public static class DevKitRules
    {
        /// <summary>A weapon and a prayer come home; a key and a rune stay in the host's world.</summary>
        public static readonly string[] KeptItems = { "sword_dread", "rapid_fire" };
        public static readonly string[] LeftItems = { "key_dungeon", "rune_wall_jump" };
        public const int SaltGiven = 1000;

        /// <summary>
        /// Checks a save opened alone against the kit record: the world as it was, one more of each kept item, no more of
        /// each left-behind item, and at least the salt given (salt dropped by a death in the host's world counts back).
        /// </summary>
        public static List<KitCheck> Judge(KitRecord r, string fingerprint, int salt, IReadOnlyDictionary<string, int> counts)
        {
            int Count(string name) => counts.TryGetValue(name, out var n) ? n : 0;
            var checks = new List<KitCheck> { new KitCheck("world", fingerprint == r.HomeFingerprint, fingerprint == r.HomeFingerprint ? "same" : "changed") };
            foreach (var p in r.Kept) checks.Add(new KitCheck(p.Key, Count(p.Key) == p.Value + 1, p.Value + "->" + Count(p.Key)));
            foreach (var p in r.LeftBehind) checks.Add(new KitCheck(p.Key, Count(p.Key) == p.Value, p.Value + "->" + Count(p.Key)));
            checks.Add(new KitCheck("salt", salt >= r.SaltBefore + r.SaltGiven, r.SaltBefore + "+" + r.SaltGiven + "->" + salt));
            return checks;
        }

        public static bool AllOk(IEnumerable<KitCheck> checks) => checks.All(c => c.Ok);
    }
}
