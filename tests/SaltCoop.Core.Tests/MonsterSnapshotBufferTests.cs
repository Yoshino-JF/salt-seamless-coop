using System.Linq;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.Sync;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class MonsterSnapshotBufferTests
    {
        private static MonsterState M(ushort id, float x, short anim = 0, byte key = 0, float hp = 10) =>
            new MonsterState(id, 1, x, 0, 0, 0, 1, 0, anim, key, 0, hp, 10, 0, MonsterState.NoPlayer);

        [Fact]
        public void InterpolatesPosition()
        {
            var b = new MonsterSnapshotBuffer();
            b.Add(M(7, 0), 1, 1.0);
            b.Add(M(7, 100), 2, 1.1);
            Assert.True(b.TrySample(7, 1.15, out var s));
            Assert.Equal(50f, s.X, 3);
        }

        [Fact]
        public void UnknownId_ReturnsFalse()
        {
            var b = new MonsterSnapshotBuffer();
            b.Add(M(7, 0), 1, 1.0);
            Assert.False(b.TrySample(8, 1.0, out _));
        }

        [Fact]
        public void IdNotUpdatedFor3Seconds_IsStale()
        {
            var b = new MonsterSnapshotBuffer();
            b.Add(M(7, 0), 1, 1.0);
            b.Add(M(8, 0), 2, 3.5);
            Assert.Empty(b.StaleIds(3.9, 3));
            Assert.Equal(new ushort[] { 7 }, b.StaleIds(4.1, 3).ToArray());
        }

        [Fact]
        public void ForgetUpToASequence_DropsLatePacketsSentBeforeIt_ButNotLaterOnes()
        {
            var b = new MonsterSnapshotBuffer();
            b.Add(M(7, 0), 4, 1.0);
            b.Forget(7, 5);
            // A packet sent before the monster was gone, read after the news of it.
            b.Add(M(7, 0), 5, 1.1);
            Assert.False(b.TrySample(7, 1.2, out _));
            Assert.Empty(b.Ids);
            // The same id alive again later, for example after a rest.
            b.Add(M(7, 50), 6, 1.3);
            Assert.True(b.TrySample(7, 1.4, out var s));
            Assert.Equal(50f, s.X, 3);
        }

        [Fact]
        public void Forget_RemovesTheId()
        {
            var b = new MonsterSnapshotBuffer();
            b.Add(M(7, 0), 1, 1.0);
            b.Forget(7);
            Assert.False(b.TrySample(7, 1.0, out _));
            Assert.Empty(b.StaleIds(100, 3));
        }

        [Fact]
        public void AnimFieldsComeFromTheNewerSnapshot_NotInterpolated()
        {
            var b = new MonsterSnapshotBuffer();
            b.Add(M(7, 0, anim: 3, key: 1, hp: 10), 1, 1.0);
            b.Add(M(7, 100, anim: 5, key: 9, hp: 4), 2, 1.1);
            Assert.True(b.TrySample(7, 1.15, out var s));
            Assert.Equal(5, s.AnimIdx);
            Assert.Equal(9, s.AnimKey);
            Assert.Equal(4f, s.Hp);
        }

        [Fact]
        public void OlderSequence_IsIgnored()
        {
            var b = new MonsterSnapshotBuffer();
            b.Add(M(7, 0), 5, 1.0);
            b.Add(M(7, 999), 4, 1.05);
            Assert.True(b.TrySample(7, 2.0, out var s));
            Assert.Equal(0f, s.X, 3);
        }

        [Fact]
        public void LargeJump_SnapsInsteadOfSliding()
        {
            var b = new MonsterSnapshotBuffer();
            b.Add(M(7, 0), 1, 1.0);
            b.Add(M(7, 5000), 2, 1.1);
            Assert.True(b.TrySample(7, 1.15, out var s));
            Assert.Equal(5000f, s.X, 3);
        }
    }
}
