using System;
using System.IO;
using SaltCoop.Core.Session;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public sealed class CoopConfigTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "saltcoop-config-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        [Fact]
        public void NoText_GivesTheDesignsDefaults()
        {
            var c = CoopConfig.Parse(null);
            Assert.Equal(70, c.BossHealthBonusPercent);
            Assert.Equal(30, c.HostWaitSeconds);
        }

        [Fact]
        public void ValuesWritten_AreRead()
        {
            var c = CoopConfig.Parse("# note\r\nboss_health_bonus_percent = 120\r\nhost_wait_seconds=60\r\n");
            Assert.Equal(120, c.BossHealthBonusPercent);
            Assert.Equal(60, c.HostWaitSeconds);
        }

        [Fact]
        public void ZeroBonus_MeansABossAsInTheGameAlone() => Assert.Equal(0, CoopConfig.Parse("boss_health_bonus_percent=0").BossHealthBonusPercent);

        [Theory]
        [InlineData("boss_health_bonus_percent=-5", 0)]
        [InlineData("boss_health_bonus_percent=5000", 1000)]
        public void ABonusOutOfRange_IsBroughtIntoIt(string text, int expected) => Assert.Equal(expected, CoopConfig.Parse(text).BossHealthBonusPercent);

        [Theory]
        [InlineData("host_wait_seconds=3", 10)]
        [InlineData("host_wait_seconds=900", 255)]
        public void AWaitOutOfRange_IsBroughtIntoIt(string text, int expected) => Assert.Equal(expected, CoopConfig.Parse(text).HostWaitSeconds);

        [Theory]
        [InlineData("boss_health_bonus_percent=many")]
        [InlineData("boss_health_bonus_percent")]
        [InlineData("something_else=5")]
        [InlineData("; boss_health_bonus_percent=5")]
        public void LinesThatSayNothing_LeaveTheDefault(string text) => Assert.Equal(70, CoopConfig.Parse(text).BossHealthBonusPercent);

        [Fact]
        public void TheFirstLoad_WritesAFileThePlayerCanEdit()
        {
            var c = CoopConfig.Load(_dir);
            Assert.Equal(70, c.BossHealthBonusPercent);
            var file = Path.Combine(_dir, CoopConfig.FileName);
            Assert.True(File.Exists(file));
            Assert.Equal(70, CoopConfig.Parse(File.ReadAllText(file)).BossHealthBonusPercent);
        }

        [Fact]
        public void AnEditedFile_IsReadAndLeftAsItIs()
        {
            CoopConfig.Load(_dir);
            var file = Path.Combine(_dir, CoopConfig.FileName);
            File.WriteAllText(file, "boss_health_bonus_percent=150\n");
            Assert.Equal(150, CoopConfig.Load(_dir).BossHealthBonusPercent);
            Assert.Equal("boss_health_bonus_percent=150\n", File.ReadAllText(file));
        }
    }
}
