using System.Linq;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class WorldFlagsTests
    {
        [Fact]
        public void CharacterFlags_AreRecognisedByPrefix()
        {
            Assert.True(WorldFlagRules.IsCharacterFlag("ch@n_3_1"));
            Assert.True(WorldFlagRules.IsCharacterFlag("_#_DED4EVAR_#_"));
            Assert.True(WorldFlagRules.IsCharacterFlag("#wi#_2_x"));
            Assert.False(WorldFlagRules.IsCharacterFlag("dragon"));
            Assert.False(WorldFlagRules.IsCharacterFlag("chest_12"));
            Assert.False(WorldFlagRules.IsCharacterFlag("chest_12_pkp"));
            Assert.False(WorldFlagRules.IsCharacterFlag("4_desp_talk_3"));
            Assert.Equal(new[] { "dragon" }, WorldFlagRules.WorldPart(new[] { "ch@n_1_1", "dragon", "#wi#_1" }));
            Assert.Equal(new[] { "ch@n_1_1", "#wi#_1" }, WorldFlagRules.CharacterPart(new[] { "ch@n_1_1", "dragon", "#wi#_1" }));
        }

        [Fact]
        public void MergeForSave_KeepsHomeWorldAndRuntimeCharacterFlags()
        {
            var merged = WorldFlagRules.MergeForSave(new[] { "a", "ch@n_1_1" }, new[] { "b", "ch@n_2_2", "a" });
            Assert.Equal(new[] { "a", "ch@n_2_2" }, merged);
        }

        [Fact]
        public void MergeForSave_NeverContainsAHostOnlyWorldFlag()
        {
            var merged = WorldFlagRules.MergeForSave(new[] { "home_lever" }, new[] { "home_lever", "dragon", "chest_9_pkp" });
            Assert.DoesNotContain("dragon", merged);
            Assert.DoesNotContain("chest_9_pkp", merged);
            Assert.Equal(new[] { "home_lever" }, merged);
        }

        [Fact]
        public void PersonalChoices_AreCharacterFlags()
        {
            // Joining a creed is each player's own: the old man's "chose a creed" and the dark gatekeeper's answer are not
            // world progress (2026-11-14, decision N1). Choices that steer a quest line stay the world's.
            foreach (var f in new[] { "chose_creed", "dark_talk_good", "dark_talk_bad" }) Assert.True(WorldFlagRules.IsCharacterFlag(f), f);
            foreach (var f in new[] { "dark_talk_goodbye", "3_desp_talk_3_no", "choppy_prison_no", "dragon" }) Assert.False(WorldFlagRules.IsCharacterFlag(f), f);
            var merged = WorldFlagRules.MergeForSave(new[] { "w1", "chose_creed" }, new[] { "w2", "dark_talk_bad", "chose_creed" });
            Assert.Equal(new[] { "w1", "dark_talk_bad", "chose_creed" }, merged);
        }

        [Fact]
        public void SaltToSave_AddsSaltTiedUpInTheHostWorld()
        {
            Assert.Equal(350, WorldFlagRules.SaltToSave(100, 250));
            Assert.Equal(100, WorldFlagRules.SaltToSave(100, 0));
        }

        [Fact]
        public void Tracker_ReportsEachNewWorldFlagOnce()
        {
            var t = new WorldFlagTracker(new[] { "a" });
            Assert.Equal(new[] { "b" }, t.TakeNew(new[] { "a", "b", "ch@n_1_1" }));
            Assert.Empty(t.TakeNew(new[] { "a", "b", "ch@n_1_1" }));
        }

        [Fact]
        public void Tracker_ReportsAFlagAgain_AfterItWasForgotten()
        {
            var t = new WorldFlagTracker(new[] { "door" });
            t.Forget(new[] { "door" });
            Assert.Empty(t.TakeNew(new string[0]));
            Assert.Equal(new[] { "door" }, t.TakeNew(new[] { "door" }));
        }

        [Fact]
        public void Tracker_DoesNotEchoFlagsMarkedKnown()
        {
            var t = new WorldFlagTracker(new[] { "a" });
            t.MarkKnown(new[] { "c" });
            Assert.Empty(t.TakeNew(new[] { "a", "c" }));
        }

        [Fact]
        public void Tracker_SeesAFlagAddedAgainAfterItWasRemoved_OnlyOnce()
        {
            var t = new WorldFlagTracker(new string[0]);
            Assert.Equal(new[] { "x" }, t.TakeNew(new[] { "x" }));
            Assert.Empty(t.TakeNew(new string[0]));
            Assert.Empty(t.TakeNew(new[] { "x" }));
        }

        [Fact]
        public void Store_AddFlags_IgnoresDuplicates()
        {
            var store = new WorldSnapshotStore();
            store.Set(PacketCodecTests.Snapshot("a"));
            store.AddFlags(new[] { "b", "a", "b" });
            Assert.Equal(new[] { "a", "b" }, store.Current.Flags);
        }

        [Fact]
        public void Store_SetSanctuary_ReplacesThatIndexOnly()
        {
            var store = new WorldSnapshotStore();
            var before = PacketCodecTests.Snapshot();
            store.Set(before);
            var claim = new SanctuaryState(7, 2, 9, new[] { 1, 1, 1, 1 });
            store.SetSanctuary(claim);
            Assert.Equal(claim, store.Current.Sanctuaries[7]);
            Assert.Equal(before.Sanctuaries.Where((s, i) => i != 7), store.Current.Sanctuaries.Where((s, i) => i != 7));
        }

        [Fact]
        public void Store_WithoutASnapshot_IgnoresChanges()
        {
            var store = new WorldSnapshotStore();
            store.AddFlags(new[] { "a" });
            store.SetSanctuary(new SanctuaryState(1, 1, 1, new int[4]));
            Assert.Null(store.Current);
        }
    }
}
