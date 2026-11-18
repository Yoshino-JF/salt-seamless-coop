using SaltCoop.Core;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class LaunchOptionsTests
    {
        [Fact]
        public void Parse_Host_Defaults()
        {
            var o = LaunchOptions.Parse(new[] { "--game-dir", @"F:\G", "--profile", "a", "--host" });
            Assert.Equal(SessionRole.Host, o.Role);
            Assert.Equal(TransportKind.Loopback, o.Transport);
            Assert.Equal(27500, o.Port);
            Assert.Equal(@"F:\G", o.GameDir);
            Assert.Equal("a", o.Profile);
        }

        [Fact]
        public void Parse_NoRole_IsSolo()
        {
            Assert.Equal(SessionRole.Solo, LaunchOptions.Parse(new string[0]).Role);
        }

        [Fact]
        public void Parse_LoopbackJoin_KeepsAddress()
        {
            var o = LaunchOptions.Parse(new[] { "--join", "127.0.0.1:27500" });
            Assert.Equal(SessionRole.Join, o.Role);
            Assert.Equal("127.0.0.1:27500", o.JoinAddress);
        }

        [Fact]
        public void Parse_LoopbackJoinWithoutAddress_Rejected()
        {
            Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { "--join" }));
        }

        [Fact]
        public void Parse_SteamJoinWithoutAddress_Accepted()
        {
            var o = LaunchOptions.Parse(new[] { "--join", "--transport", "steam", "--password", "pw" });
            Assert.Equal(TransportKind.Steam, o.Transport);
            Assert.Null(o.JoinAddress);
            Assert.Equal("pw", o.Password);
        }

        [Theory]
        [InlineData("--host")]
        [InlineData("--join")]
        public void Parse_SteamWithoutPassword_WaitsForTheRememberedOne(string role)
        {
            // The launcher asks for a password only the first time; after that the one kept in the profile is used.
            var o = LaunchOptions.Parse(new[] { role, "--transport", "steam" });
            Assert.True(o.NeedsPassword);
            o.UsePassword("kept");
            Assert.Equal("kept", o.Password);
            Assert.False(o.NeedsPassword);
            Assert.False(LaunchOptions.Parse(new[] { role, "--transport", "steam", "--password", "pw" }).NeedsPassword);
            Assert.False(LaunchOptions.Parse(new string[0]).NeedsPassword);
        }

        [Fact]
        public void DevBossBlows_OnlyInATestProfile()
        {
            // The test console's quick boss fights: every blow takes at least a tenth of a boss. Never on a normal save.
            Assert.Equal(10, LaunchOptions.Parse(new[] { "--profile", "dev-host", "--dev-boss-blows", "10" }).BossBlows);
            Assert.Equal(6, LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-boss-blows", "6" }).BossBlows);
            Assert.Equal(0, LaunchOptions.Parse(new[] { "--profile", "host" }).BossBlows);
            Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { "--profile", "host", "--dev-boss-blows", "10" }));
        }

        [Fact]
        public void WaitSeconds_TheHostsSetting_ThirtyByDefault()
        {
            // How long a guest waits for a silent host (design 5.9): the host's to set, between the 10 s after which the
            // host itself lets a silent guest go and what one byte of the Welcome carries.
            Assert.Equal(30, LaunchOptions.Parse(new[] { "--host" }).WaitSeconds);
            Assert.Equal(60, LaunchOptions.Parse(new[] { "--host", "--wait-seconds", "60" }).WaitSeconds);
            Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { "--host", "--wait-seconds", "5" }));
            Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { "--host", "--wait-seconds", "300" }));
        }

        [Fact]
        public void Parse_HostAndJoin_Rejected()
        {
            Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { "--host", "--join", "127.0.0.1:27500" }));
        }

        [Theory]
        [InlineData("-0.1")]
        [InlineData("1.1")]
        public void Parse_LossOutOfRange_Rejected(string v)
        {
            Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { "--loss", v }));
        }

        [Fact]
        public void Parse_UnknownFlag_RejectedWithChineseMessage()
        {
            var e = Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { "--nope" }));
            Assert.Contains("未知参数", e.Message);
        }

        [Fact]
        public void Parse_MissingValue_Rejected()
        {
            Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { "--port" }));
        }

        [Fact]
        public void Parse_AllNumericAndFlagOptions()
        {
            var o = LaunchOptions.Parse(new[] { "--autoload", "2", "--smoke-input", "--delay-ms", "75", "--jitter-ms", "5", "--loss", "0.02", "--port", "1234" });
            Assert.Equal(2, o.AutoloadSlot);
            Assert.True(o.SmokeInput);
            Assert.Equal(75, o.DelayMs);
            Assert.Equal(5, o.JitterMs);
            Assert.Equal(0.02, o.LossRate);
            Assert.Equal(1234, o.Port);
        }
        [Fact]
        public void SmokeTeleportToHost_IsParsed()
        {
            Assert.True(LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-teleport-to-host" }).SmokeTeleportToHost);
            Assert.False(LaunchOptions.Parse(new[] { "--smoke-input" }).SmokeTeleportToHost);
        }

        [Fact]
        public void SmokeSpawn_TakesAMonsterName()
        {
            Assert.Equal("ghoul", LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-spawn", "ghoul" }).SmokeSpawn);
            Assert.Null(LaunchOptions.Parse(new[] { "--smoke-input" }).SmokeSpawn);
        }

        [Fact]
        public void SmokeAttack_IsParsed()
        {
            Assert.True(LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-attack" }).SmokeAttack);
        }

        [Fact]
        public void SmokeStagger_IsParsed()
        {
            Assert.True(LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-stagger" }).SmokeStagger);
        }

        [Theory]
        [InlineData("--smoke-teleport-to-host")]
        [InlineData("--smoke-attack")]
        [InlineData("--smoke-stagger")]
        public void SmokeSwitches_WithoutSmokeInput_AreRejected(string flag)
        {
            var e = Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { flag }));
            Assert.Contains("--smoke-input", e.Message);
        }

        [Fact]
        public void SmokeSpawn_WithoutSmokeInput_IsRejected()
        {
            Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { "--smoke-spawn", "ghoul" }));
        }
        [Fact]
        public void SmokeTeleport_TakesAPoint()
        {
            var o = LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-teleport", "17041.5,8626" });
            Assert.Equal((17041.5f, 8626f), o.SmokeTeleport);
            Assert.Null(LaunchOptions.Parse(new[] { "--smoke-input" }).SmokeTeleport);
        }

        [Theory]
        [InlineData("17041")]
        [InlineData("a,b")]
        [InlineData("1,2,3")]
        public void SmokeTeleport_BadPoint_IsRejected(string value)
        {
            Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-teleport", value }));
        }
        [Fact]
        public void SmokeLethalReplay_IsParsed_AndNeedsSmokeInput()
        {
            Assert.True(LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-lethal-replay" }).SmokeLethalReplay);
            Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { "--smoke-lethal-replay" }));
        }
        [Fact]
        public void SmokeDieAfter_TakesSeconds_AndNeedsSmokeInput()
        {
            Assert.Equal(5, LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-die-after", "5" }).SmokeDieAfter);
            Assert.Null(LaunchOptions.Parse(new[] { "--smoke-input" }).SmokeDieAfter);
            Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { "--smoke-die-after", "5" }));
        }
        [Fact]
        public void SmokeDown_IsParsed_AndNeedsSmokeInput()
        {
            Assert.True(LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-down" }).SmokeDown);
            Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { "--smoke-down" }));
        }
        [Fact]
        public void WorldSmokeSwitches_AreParsed_AndNeedSmokeInput()
        {
            var o = LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-world-mark", "--smoke-check-flag", "lever_3",
                "--smoke-give-salt", "1234", "--smoke-give-item", "key_fortress", "--smoke-check-item", "sword_dread,key_fortress" });
            Assert.True(o.SmokeWorldMark);
            Assert.Equal("lever_3", o.SmokeCheckFlag);
            Assert.Equal("sword_dread,key_fortress", o.SmokeCheckItem);
            Assert.Equal(1234, o.SmokeGiveSalt);
            Assert.Equal("key_fortress", o.SmokeGiveItem);
            Assert.True(LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-no-world" }).SmokeNoWorld);
            Assert.True(LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-sturdy" }).SmokeSturdy);
            Assert.True(LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-guard" }).SmokeGuard);
            Assert.True(LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-ward" }).SmokeWard);
            Assert.True(LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-guards-fight" }).SmokeGuardsFight);
            var pick = LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-pick-slot", "2", "--smoke-pick-after", "7.5" });
            Assert.Equal(2, pick.SmokePickSlot);
            Assert.Equal(7.5, pick.SmokePickAfter);
            Assert.Null(LaunchOptions.Parse(new[] { "--smoke-input" }).SmokePickSlot);
            Assert.True(LaunchOptions.Parse(new[] { "--smoke-input", "--smoke-new-character" }).SmokeNewCharacter);
            foreach (var args in new[]
            {
                new[] { "--smoke-world-mark" }, new[] { "--smoke-check-flag", "x" }, new[] { "--smoke-give-salt", "1" },
                new[] { "--smoke-give-item", "x" }, new[] { "--smoke-no-world" }, new[] { "--smoke-check-item", "x" },
                new[] { "--smoke-sturdy" }, new[] { "--smoke-guard" }, new[] { "--smoke-ward" }, new[] { "--smoke-guards-fight" }, new[] { "--smoke-pick-slot", "0" }, new[] { "--smoke-new-character" },
            })
                Assert.Throws<OptionsException>(() => LaunchOptions.Parse(args));
        }
    }
}
