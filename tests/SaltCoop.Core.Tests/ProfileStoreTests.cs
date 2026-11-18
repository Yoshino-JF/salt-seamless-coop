using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using SaltCoop.Core;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public sealed class ProfileStoreTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "saltcoop-test-" + Guid.NewGuid().ToString("N"));
        private readonly string _source;

        public ProfileStoreTests()
        {
            _source = Path.Combine(_root, "original", "savedata");
            Directory.CreateDirectory(_source);
        }

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private string Seed(string name, string text)
        {
            var path = Path.Combine(_source, name);
            File.WriteAllText(path, text);
            return path;
        }

        private static string Hash(string path)
        {
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(File.ReadAllBytes(path)));
        }

        [Fact]
        public void Directories_AreUnderProfilesFolder()
        {
            var p = new ProfileStore(_root, "a");
            Assert.Equal(Path.Combine(_root, "profiles", "a", "savedata"), p.SaveDir);
            Assert.Equal(Path.Combine(_root, "profiles", "a", "config"), p.ConfigDir);
            Assert.Equal(Path.Combine(_root, "profiles", "a", "logs"), p.LogDir);
        }

        [Fact]
        public void FirstRun_CopiesSlvOnly_AndLeavesSourceUntouched()
        {
            var slv = Seed("dat0.slv", "world");
            var vdf = Seed("steam_autocloud.vdf", "cloud");
            var hashes = new[] { Hash(slv), Hash(vdf) };
            var times = new[] { File.GetLastWriteTimeUtc(slv), File.GetLastWriteTimeUtc(vdf) };

            var p = new ProfileStore(_root, "a");
            p.EnsureInitialized(_source);

            Assert.Equal(new[] { "dat0.slv" }, Directory.GetFiles(p.SaveDir).Select(Path.GetFileName).ToArray());
            Assert.Equal("world", File.ReadAllText(Path.Combine(p.SaveDir, "dat0.slv")));
            Assert.Equal(hashes, new[] { Hash(slv), Hash(vdf) });
            Assert.Equal(times, new[] { File.GetLastWriteTimeUtc(slv), File.GetLastWriteTimeUtc(vdf) });
            Assert.Equal(2, Directory.GetFiles(_source).Length);
        }

        [Fact]
        public void InterruptedFirstRun_CanBeResumed_WithoutOverwritingWhatWasCopied()
        {
            Seed("dat0.slv", "world0");
            Seed("dat1.slv", "world1");
            var p = new ProfileStore(_root, "a");
            Directory.CreateDirectory(p.SaveDir);
            File.WriteAllText(Path.Combine(p.SaveDir, "dat0.slv"), "already copied");

            p.EnsureInitialized(_source);

            Assert.Equal("already copied", File.ReadAllText(Path.Combine(p.SaveDir, "dat0.slv")));
            Assert.Equal("world1", File.ReadAllText(Path.Combine(p.SaveDir, "dat1.slv")));
        }

        [Fact]
        public void FirstRun_AlsoCopiesRandomizerFiles()
        {
            Seed("dat0.slv", "world");
            Seed("dat0.rand", "randomizer");
            var p = new ProfileStore(_root, "a");
            p.EnsureInitialized(_source);
            Assert.Equal("randomizer", File.ReadAllText(Path.Combine(p.SaveDir, "dat0.rand")));
        }

        [Fact]
        public void SecondRun_DoesNotOverwriteProfileSaves()
        {
            Seed("dat0.slv", "world");
            var p = new ProfileStore(_root, "a");
            p.EnsureInitialized(_source);
            File.WriteAllText(Path.Combine(p.SaveDir, "dat0.slv"), "mod progress");
            Seed("dat0.slv", "newer original");
            Seed("dat1.slv", "another");

            p.EnsureInitialized(_source);

            Assert.Equal("mod progress", File.ReadAllText(Path.Combine(p.SaveDir, "dat0.slv")));
            Assert.False(File.Exists(Path.Combine(p.SaveDir, "dat1.slv")));
        }

        [Fact]
        public void DeletedSave_IsNotRestoredOnLaterRuns()
        {
            Seed("dat0.slv", "world");
            var p = new ProfileStore(_root, "a");
            p.EnsureInitialized(_source);
            File.Delete(Path.Combine(p.SaveDir, "dat0.slv"));
            p.EnsureInitialized(_source);
            Assert.Empty(Directory.GetFiles(p.SaveDir));
        }

        [Fact]
        public void Config_IsCopiedOnce_AndExistingProfileConfigWins()
        {
            var originalConfig = Path.Combine(_root, "original", "config");
            Directory.CreateDirectory(originalConfig);
            File.WriteAllText(Path.Combine(originalConfig, "config.ini"), "fullscreen=2");

            var fresh = new ProfileStore(_root, "fresh");
            fresh.EnsureInitialized(_source, originalConfig);
            Assert.Equal("fullscreen=2", File.ReadAllText(Path.Combine(fresh.ConfigDir, "config.ini")));

            var prepared = new ProfileStore(_root, "prepared");
            Directory.CreateDirectory(prepared.ConfigDir);
            File.WriteAllText(Path.Combine(prepared.ConfigDir, "config.ini"), "fullscreen=0");
            prepared.EnsureInitialized(_source, originalConfig);
            Assert.Equal("fullscreen=0", File.ReadAllText(Path.Combine(prepared.ConfigDir, "config.ini")));
        }

        [Fact]
        public void Profiles_AreIndependent()
        {
            Seed("dat0.slv", "world");
            var a = new ProfileStore(_root, "a");
            var b = new ProfileStore(_root, "b");
            a.EnsureInitialized(_source);
            b.EnsureInitialized(_source);
            File.WriteAllText(Path.Combine(a.SaveDir, "dat0.slv"), "a");
            Assert.Equal("world", File.ReadAllText(Path.Combine(b.SaveDir, "dat0.slv")));
        }

        [Fact]
        public void MissingSourceDir_CreatesEmptyProfile()
        {
            var p = new ProfileStore(_root, "a");
            p.EnsureInitialized(Path.Combine(_root, "does-not-exist"));
            Assert.True(Directory.Exists(p.SaveDir));
            Assert.Empty(Directory.GetFiles(p.SaveDir));
            Assert.False(Directory.Exists(Path.Combine(_root, "does-not-exist")));
        }

        [Theory]
        [InlineData(@"..\x")]
        [InlineData("../x")]
        [InlineData("a/b")]
        [InlineData("")]
        [InlineData("..")]
        [InlineData(@"C:\x")]
        public void ProfileName_WithPathTraversal_Rejected(string name)
        {
            Assert.Throws<ArgumentException>(() => new ProfileStore(_root, name));
        }

        [Fact]
        public void DiagLog_WritesOneJsonLinePerEvent_AndEscapes()
        {
            var path = Path.Combine(_root, "logs", "diag.jsonl");
            using (var log = new DiagLog(path))
            {
                log.Event("first");
                log.Event("second", new { x = 1.5f, name = "a\"b\n主人", ok = true });
                var lines = ReadShared(path);
                Assert.Equal(2, lines.Length);
                Assert.Contains("\"event\":\"first\"", lines[0]);
                Assert.Contains("\"x\":1.5", lines[1]);
                Assert.Contains("\"ok\":true", lines[1]);
                Assert.Contains("a\\\"b\\n主人", lines[1]);
            }
        }

        private static string[] ReadShared(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var r = new StreamReader(fs))
                return r.ReadToEnd().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
