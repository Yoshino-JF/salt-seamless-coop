using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SaltCoop.Core.Dev;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class DevKitTests
    {
        private static KitRecord Record() => new KitRecord("home123", 500, 1000,
            new Dictionary<string, int> { { "sword_dread", 1 }, { "rapid_fire", 0 } },
            new Dictionary<string, int> { { "key_dungeon", 0 }, { "rune_wall_jump", 0 } }, 2);

        private static Dictionary<string, int> Counts(int sword, int prayer, int key, int rune) => new Dictionary<string, int>
        {
            { "sword_dread", sword }, { "rapid_fire", prayer }, { "key_dungeon", key }, { "rune_wall_jump", rune },
        };

        [Fact]
        public void EverythingAsDesigned_Passes()
        {
            var checks = DevKitRules.Judge(Record(), "home123", 1500, Counts(2, 1, 0, 0));
            Assert.All(checks, c => Assert.True(c.Ok, c.What));
            Assert.Equal(6, checks.Count);
            Assert.True(DevKitRules.AllOk(checks));
        }

        [Fact]
        public void ChangedWorld_Fails()
        {
            var checks = DevKitRules.Judge(Record(), "other", 1500, Counts(2, 1, 0, 0));
            Assert.False(checks.Single(c => c.What == "world").Ok);
            Assert.False(DevKitRules.AllOk(checks));
        }

        [Fact]
        public void KeyOrRuneTakenHome_Fails_AndGearLeftBehind_Fails()
        {
            var checks = DevKitRules.Judge(Record(), "home123", 1500, Counts(1, 1, 1, 0));
            Assert.False(checks.Single(c => c.What == "sword_dread").Ok);
            Assert.False(checks.Single(c => c.What == "key_dungeon").Ok);
            Assert.True(checks.Single(c => c.What == "rune_wall_jump").Ok);
        }

        [Fact]
        public void SaltBelowWhatWasGiven_Fails_ButMoreIsFine()
        {
            Assert.False(DevKitRules.Judge(Record(), "home123", 1499, Counts(2, 1, 0, 0)).Single(c => c.What == "salt").Ok);
            Assert.True(DevKitRules.Judge(Record(), "home123", 2400, Counts(2, 1, 0, 0)).Single(c => c.What == "salt").Ok);
        }

        [Fact]
        public void Record_RoundTripsThroughText()
        {
            var back = KitRecord.Parse(Record().ToText());
            Assert.Equal("home123", back.HomeFingerprint);
            Assert.Equal(2, back.Slot);
            Assert.Equal(500, back.SaltBefore);
            Assert.Equal(1000, back.SaltGiven);
            Assert.Equal(1, back.Kept["sword_dread"]);
            Assert.Equal(0, back.LeftBehind["rune_wall_jump"]);
            Assert.Null(KitRecord.Parse("garbage"));
            Assert.Null(KitRecord.Parse(null));
        }

        [Fact]
        public void SecondKitOnTheSameProfile_CanBeCheckedToo()
        {
            var dir = Path.Combine(Path.GetTempPath(), "saltcoop-kit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var path = Path.Combine(dir, "dev-kit.txt");
                KitRecordFile.Save(path, Record());
                KitRecordFile.MarkChecked(path);
                Assert.Null(KitRecordFile.Read(path));

                var second = new KitRecord("home456", 700, 1000, new Dictionary<string, int>(), new Dictionary<string, int>(), 1);
                KitRecordFile.Save(path, second);
                Assert.Equal("home456", KitRecordFile.Read(path).HomeFingerprint);
                KitRecordFile.MarkChecked(path);

                Assert.Null(KitRecordFile.Read(path));
                Assert.Equal(second.ToText(), File.ReadAllText(path + ".checked"));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
