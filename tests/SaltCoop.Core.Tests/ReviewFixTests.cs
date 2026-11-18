using System.Collections.Generic;
using System.Linq;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    /// <summary>Regression tests for findings of the phase 2 whole-branch review.</summary>
    public class ReviewFixTests
    {
        private static MonsterState M(ushort id, float x = 100) =>
            new MonsterState(id, 1, x, 100, 0, 0, 1, 0, 0, 0, 0, 10, 10, 0, MonsterState.NoPlayer);

        [Fact]
        public void MonsterSequence_KeepsRising_AfterAClientDropsOutOfThePositionsAndReturns()
        {
            var r = new MonsterReplicator();
            var here = new Dictionary<byte, (float, float)> { [1] = (100f, 100f) };
            uint last = 0;
            for (var i = 0; i < 5; i++) last = r.Update(new[] { M(1) }, here).Select(o => o.message).OfType<MonsterStates>().Last().Sequence;
            r.Update(new[] { M(1) }, new Dictionary<byte, (float, float)>());
            var after = r.Update(new[] { M(1) }, here).Select(o => o.message).OfType<MonsterStates>().First().Sequence;
            Assert.True(after > last, $"sequence went from {last} back to {after}");
        }

        [Fact]
        public void SlotReusedBySameKindFromAnotherMapEntity_IsANewMonster()
        {
            Assert.False(MonsterSlot.IsSameMonster(trackedMonsterIdx: 5, trackedMapIdx: 40, monsterIdx: 5, mapIdx: 41));
            Assert.False(MonsterSlot.IsSameMonster(5, 40, 5, -1));
            Assert.False(MonsterSlot.IsSameMonster(5, 40, 6, 40));
            Assert.True(MonsterSlot.IsSameMonster(5, 40, 5, 40));
            Assert.True(MonsterSlot.IsSameMonster(5, -1, 5, -1));
        }

        [Fact]
        public void ABossChangingFormOrMapNumber_IsTheSameMonster()
        {
            // The ruined knight throws its axe and becomes the flying axe; the arena renumbers the ghosts beside it.
            Assert.True(MonsterSlot.IsSameMonster(5, 40, 6, 40, trackedBoss: true, boss: true));
            Assert.True(MonsterSlot.IsSameMonster(5, 40, 5, 41, trackedBoss: true, boss: true));
            // A slot that held something else and now holds a boss, or held a boss and now holds something else, is new.
            Assert.False(MonsterSlot.IsSameMonster(5, 40, 6, 41, trackedBoss: false, boss: true));
            Assert.False(MonsterSlot.IsSameMonster(5, 40, 6, 41, trackedBoss: true, boss: false));
        }

        private static HitReport Hit(float[] damage = null, float poise = 0, short particleType = 5) =>
            new HitReport(1, 7, damage ?? new float[10], poise, 1, 0, 0, particleType, 0, 0, 0);

        [Fact]
        public void HitWithNonFiniteValues_IsRejected()
        {
            var v = new HitValidator(particleTypes: 200);
            var nan = new float[10];
            nan[3] = float.NaN;
            Assert.Equal(HitVerdict.BadValues, v.Check(Hit(damage: nan), true, true, (0, 0), (10, 0), 1.0));
            Assert.Equal(HitVerdict.BadValues, v.Check(Hit(poise: float.PositiveInfinity), true, true, (0, 0), (10, 0), 1.0));
        }

        [Fact]
        public void HitWithParticleTypeOutsideTheCatalog_IsRejected()
        {
            var v = new HitValidator(particleTypes: 200);
            Assert.Equal(HitVerdict.BadValues, v.Check(Hit(particleType: 200), true, true, (0, 0), (10, 0), 1.0));
            Assert.Equal(HitVerdict.BadValues, v.Check(Hit(particleType: -2), true, true, (0, 0), (10, 0), 1.0));
            Assert.Equal(HitVerdict.Accept, v.Check(Hit(particleType: 199), true, true, (0, 0), (10, 0), 1.0));
        }
    }
}
