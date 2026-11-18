using System;
using System.IO;
using System.Text;

namespace SaltCoop.Core.Session
{
    /// <summary>
    /// The room password a player typed last, kept in the profile's config folder so the launcher need not ask every
    /// time. Plain text on the player's own machine: it only finds the friends' room, it guards nothing else.
    /// </summary>
    public static class PasswordStore
    {
        public const string FileName = "coop-password.txt";

        /// <summary>The number of the room joined last through the menu (phase 7A), apart from the player's own room's.</summary>
        public const string LastJoinedFileName = "coop-last-room.txt";

        /// <summary>The remembered password; null when there is none.</summary>
        public static string Load(string configDir, string fileName = FileName)
        {
            try
            {
                var file = Path.Combine(configDir, fileName);
                if (!File.Exists(file)) return null;
                var text = File.ReadAllText(file, Encoding.UTF8).Trim();
                return text.Length == 0 ? null : text;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }

        public static void Save(string configDir, string password, string fileName = FileName)
        {
            if (string.IsNullOrWhiteSpace(password)) return;
            try
            {
                Directory.CreateDirectory(configDir);
                File.WriteAllText(Path.Combine(configDir, fileName), password.Trim(), new UTF8Encoding(false));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
            }
        }
    }
}
