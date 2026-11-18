using System;
using System.Collections.Generic;
using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class NetIdTableTests
    {
        [Fact]
        public void MapMonster_UsesMapIdx()
        {
            var t = new NetIdTable();
            Assert.Equal(17, t.GetOrAssign(17, 3, 1));
            Assert.Equal(17, t.GetOrAssign(17, 9, 4));
        }

        [Fact]
        public void MapIdxTooLarge_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new NetIdTable().GetOrAssign(0x8000, 1, 1));
        }

        [Fact]
        public void SpawnedMonster_GetsIdFrom0x8000_AndKeepsIt()
        {
            var t = new NetIdTable();
            var a = t.GetOrAssign(-1, 5, 1);
            var b = t.GetOrAssign(-1, 6, 1);
            Assert.Equal(0x8000, a);
            Assert.Equal(0x8001, b);
            Assert.Equal(a, t.GetOrAssign(-1, 5, 1));
        }

        [Fact]
        public void ReusedSlotWithNewGeneration_GetsNewId()
        {
            var t = new NetIdTable();
            var first = t.GetOrAssign(-1, 5, 1);
            t.Release(5, 1);
            Assert.NotEqual(first, t.GetOrAssign(-1, 5, 2));
        }

        [Fact]
        public void ReleasedId_IsNotReusedForAtLeast4096Assignments()
        {
            var t = new NetIdTable();
            var released = t.GetOrAssign(-1, 0, 0);
            t.Release(0, 0);
            for (var i = 1; i <= 4096; i++)
            {
                Assert.NotEqual(released, t.GetOrAssign(-1, 0, i));
                t.Release(0, i);
            }
        }

        [Fact]
        public void AfterWrapping_AnIdStillInUseIsSkipped()
        {
            var t = new NetIdTable();
            var kept = t.GetOrAssign(-1, 1, 0);
            var seen = new HashSet<ushort>();
            for (var i = 0; i < 0x8000 + 10; i++)
            {
                var id = t.GetOrAssign(-1, 2, i);
                Assert.NotEqual(kept, id);
                t.Release(2, i);
                seen.Add(id);
            }
            Assert.True(seen.Count > 0x7000);
        }
    }
}
