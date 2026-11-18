using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SaltCoop.Core
{
    public static class GameFingerprint
    {
        /// <summary>SHA-256 of salt.exe, Steam buildid 22733741.</summary>
        public const string Supported = "ff5247d933b14190c62d3f1ee9a499b889a4851bb9a99cd8e5a829b1a5cd0c53";

        public static string Compute(string saltExePath)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(saltExePath))
            {
                var sb = new StringBuilder(64);
                foreach (var b in sha.ComputeHash(stream)) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
