using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class KeyItemsTests
    {
        [Fact]
        public void KeysAndRunes_AreKeyItems_WeaponsPrayersAndArmorAreNot()
        {
            Assert.True(KeyItemRules.IsKeyItem(6, 0));
            Assert.True(KeyItemRules.IsKeyItem(6, 3));
            Assert.True(KeyItemRules.IsKeyItem(3, 2));
            Assert.False(KeyItemRules.IsKeyItem(3, 0));
            Assert.False(KeyItemRules.IsKeyItem(0, 2));
            Assert.False(KeyItemRules.IsKeyItem(1, 2));
            Assert.False(KeyItemRules.IsKeyItem(2, 2));
            Assert.False(KeyItemRules.IsKeyItem(4, 0));
        }

        [Fact]
        public void KeyItemGainedInTheHostsWorld_IsDropped()
        {
            var owned = KeyItemRules.Owned(new[] { (6, 0, "rustykey") });
            Assert.True(KeyItemRules.ShouldDrop(6, 0, "lighthousekey", owned));
            Assert.True(KeyItemRules.ShouldDrop(3, 2, "rune_wall", owned));
        }

        [Fact]
        public void KeyItemOwnedBeforeTheSession_IsKept()
        {
            var owned = KeyItemRules.Owned(new[] { (6, 0, "rustykey"), (3, 2, "rune_wall"), (4, 0, "sword") });
            Assert.False(KeyItemRules.ShouldDrop(6, 0, "rustykey", owned));
            Assert.False(KeyItemRules.ShouldDrop(3, 2, "rune_wall", owned));
        }

        [Fact]
        public void OtherItems_AreNeverDropped()
        {
            var owned = KeyItemRules.Owned(new (int, int, string)[0]);
            Assert.False(KeyItemRules.ShouldDrop(4, 0, "sword", owned));
            Assert.False(KeyItemRules.ShouldDrop(2, 1, "prayer", owned));
            Assert.False(KeyItemRules.ShouldDrop(3, 0, "helm", owned));
            Assert.False(KeyItemRules.ShouldDrop(1, 0, "redflask", owned));
        }

        [Fact]
        public void SameName_InAnotherCategory_IsNotTheSameItem()
        {
            var owned = KeyItemRules.Owned(new[] { (3, 2, "x") });
            Assert.True(KeyItemRules.ShouldDrop(6, 0, "x", owned));
        }

        [Fact]
        public void NullName_IsHandled()
        {
            var owned = KeyItemRules.Owned(new[] { (6, 0, (string)null) });
            Assert.False(KeyItemRules.ShouldDrop(6, 0, null, owned));
            Assert.True(KeyItemRules.ShouldDrop(6, 0, "a", owned));
        }
    }
}
