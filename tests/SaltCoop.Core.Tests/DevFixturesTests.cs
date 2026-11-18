using SaltCoop.Core.Dev;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class DevFixturesTests
    {
        private static FixtureCursor Cursor() => new FixtureCursor(new[]
        {
            new Fixture(FixtureKind.Door, "d_far", 9000, 0),
            new Fixture(FixtureKind.Door, "d_left", 100, 0),
            new Fixture(FixtureKind.Door, "d_mid", 5000, 0),
            new Fixture(FixtureKind.Chest, "c_one", 4000, 0),
            new Fixture(FixtureKind.Sanctuary, "s_one", 200, 0),
        });

        [Fact]
        public void StartsOnDoors_AndStepsLeftToRight_Wrapping()
        {
            var c = Cursor();
            Assert.Equal(FixtureKind.Door, c.Kind);
            Assert.Equal(3, c.Count);
            Assert.Equal("d_left", c.Step(0).Name);
            Assert.Equal("d_mid", c.Step(1).Name);
            Assert.Equal("d_far", c.Step(1).Name);
            Assert.Equal("d_left", c.Step(1).Name);
            Assert.Equal("d_far", c.Step(-1).Name);
            Assert.Equal(1, c.Step(-1) == null ? -1 : c.Index);
        }

        [Fact]
        public void NextKind_SkipsEmptyKinds_AndSelectsTheNearestOne()
        {
            var c = Cursor();
            c.NextKind(4800, 0);
            Assert.Equal(FixtureKind.Chest, c.Kind);
            Assert.Equal("c_one", c.Current.Name);
            c.NextKind(0, 0);
            Assert.Equal(FixtureKind.Sanctuary, c.Kind);
            c.NextKind(5100, 0);
            Assert.Equal(FixtureKind.Door, c.Kind);
            Assert.Equal("d_mid", c.Current.Name);
        }

        [Fact]
        public void MimicsAreAKindOfTheirOwn_AfterBosses()
        {
            var c = new FixtureCursor(new[]
            {
                new Fixture(FixtureKind.Boss, "b_one", 100, 0),
                new Fixture(FixtureKind.Mimic, "m_one", 300, 0),
                new Fixture(FixtureKind.Mimic, "m_two", 200, 0),
            });
            c.NextKind(0, 0);
            Assert.Equal(FixtureKind.Boss, c.Kind);
            c.NextKind(310, 0);
            Assert.Equal(FixtureKind.Mimic, c.Kind);
            Assert.Equal(2, c.Count);
            Assert.Equal("m_one", c.Current.Name);
            Assert.Equal("m_two", c.Step(1).Name);
        }

        [Fact]
        public void NoFixtures_HasNoCurrent()
        {
            var c = new FixtureCursor(new Fixture[0]);
            Assert.Equal(0, c.Count);
            Assert.Null(c.Current);
            Assert.Null(c.Step(1));
            c.NextKind(0, 0);
            Assert.Null(c.Current);
        }

        [Fact]
        public void TestProfiles_AreTheDevAndSmokeOnes()
        {
            Assert.True(DevProfiles.IsTestProfile("dev-host"));
            Assert.True(DevProfiles.IsTestProfile("DEV-guest"));
            Assert.True(DevProfiles.IsTestProfile("smoke-wlive-host"));
            Assert.False(DevProfiles.IsTestProfile("host"));
            Assert.False(DevProfiles.IsTestProfile("guest"));
            Assert.False(DevProfiles.IsTestProfile("default"));
            Assert.False(DevProfiles.IsTestProfile(null));
            Assert.False(DevProfiles.IsTestProfile("developer"));
        }
    }
}
