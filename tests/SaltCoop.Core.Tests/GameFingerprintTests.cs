using System.IO;
using SaltCoop.Core;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class GameFingerprintTests
    {
        [Fact]
        public void Fingerprint_MatchesKnownBytes()
        {
            var p = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(p, new byte[] { (byte)'a', (byte)'b', (byte)'c' });
                Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", GameFingerprint.Compute(p));
            }
            finally { File.Delete(p); }
        }

        [Fact]
        public void Supported_IsTheTestedBuild()
        {
            Assert.Equal("ff5247d933b14190c62d3f1ee9a499b889a4851bb9a99cd8e5a829b1a5cd0c53", GameFingerprint.Supported);
        }
    }
}
