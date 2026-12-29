using System.Collections.Generic;
using System.Linq;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class MonsterReplicatorTests
    {
        [Fact]
        public void RemoteBossPrecedesNearbyMobsOnlyWhileFighting()
        {
            var r = new MonsterReplicator();
            var all = new[] { M(1, 100), M(2, 90000) };
            var clients = At((1, 100, 100), (2, 100, 100));
            var start = r.Update(all, clients, new HashSet<ushort> { 2 });
            Assert.Equal(new ushort[] { 2, 1 }, StatesFor(start, 2));
            Assert.Equal(new ushort[] { 1 }, StatesFor(r.Update(all, clients), 2));
        }

        private static MonsterState M(ushort id, float x, float y = 100) =>
            new MonsterState(id, 1, x, y, 0, 0, 1, 0, 0, 0, 0, 10, 10, 0, MonsterState.NoPlayer);

        private static Dictionary<byte, (float, float)> At(params (byte id, float x, float y)[] clients) =>
            clients.ToDictionary(c => c.id, c => (c.x, c.y));

        private static IEnumerable<ushort> StatesFor(IEnumerable<(byte player, IMessage message)> output, byte player) =>
            output.Where(o => o.player == player).Select(o => o.message).OfType<MonsterStates>().SelectMany(s => s.Monsters).Select(m => m.NetId);

        private static IEnumerable<MonsterGone> GoneFor(IEnumerable<(byte player, IMessage message)> output, byte player) =>
            output.Where(o => o.player == player).Select(o => o.message).OfType<MonsterGone>();

        [Fact]
        public void ClientSeesOnlyMonstersNearIt()
        {
            var r = new MonsterReplicator();
            var near = M(1, 3300);
            var far = M(2, 3200 * 5);
            var output = r.Update(new[] { near, far }, At((1, 100f, 100f)));
            Assert.Equal(new ushort[] { 1 }, StatesFor(output, 1));
        }

        [Fact]
        public void MonsterLeavingRange_SendsOutOfRangeOnce()
        {
            var r = new MonsterReplicator();
            r.Update(new[] { M(1, 100) }, At((1, 100f, 100f)));
            var moved = new[] { M(1, 3200 * 5) };
            var first = r.Update(moved, At((1, 100f, 100f)));
            var second = r.Update(moved, At((1, 100f, 100f)));
            Assert.Equal(new[] { new MonsterGone(1, GoneReason.OutOfRange, 1) }, GoneFor(first, 1));
            Assert.Empty(GoneFor(second, 1));
            Assert.Empty(StatesFor(second, 1));
        }

        [Fact]
        public void NewClient_GetsEveryMonsterInRangeOnFirstUpdate()
        {
            var r = new MonsterReplicator();
            var all = new[] { M(1, 100), M(2, 200), M(3, 300) };
            r.Update(all, At((1, 100f, 100f)));
            var output = r.Update(all, At((1, 100f, 100f), (2, 100f, 100f)));
            Assert.Equal(new ushort[] { 1, 2, 3 }, StatesFor(output, 2).OrderBy(i => i));
        }

        [Fact]
        public void RemovedMonster_SendsGoneToClientsThatKnewIt_Only()
        {
            var r = new MonsterReplicator();
            r.Update(new[] { M(1, 100) }, At((1, 100f, 100f), (2, 3200f * 9, 100f)));
            r.Remove(1, GoneReason.Died);
            var output = r.Update(new MonsterState[0], At((1, 100f, 100f), (2, 3200f * 9, 100f)));
            Assert.Equal(new[] { new MonsterGone(1, GoneReason.Died, 1) }, GoneFor(output, 1));
            Assert.Empty(GoneFor(output, 2));
        }

        [Fact]
        public void MonsterVanishingWithoutRemove_IsReportedAsRemoved()
        {
            var r = new MonsterReplicator();
            r.Update(new[] { M(1, 100) }, At((1, 100f, 100f)));
            var output = r.Update(new MonsterState[0], At((1, 100f, 100f)));
            Assert.Equal(new[] { new MonsterGone(1, GoneReason.Removed, 1) }, GoneFor(output, 1));
        }

        [Fact]
        public void Gone_CarriesTheSequenceOfTheLastStatesSentBeforeIt()
        {
            var r = new MonsterReplicator();
            r.Update(new[] { M(1, 100) }, At((1, 100f, 100f)));
            r.Update(new[] { M(1, 100) }, At((1, 100f, 100f)));
            r.Remove(1, GoneReason.Died);
            var output = r.Update(new[] { M(2, 100) }, At((1, 100f, 100f)));
            Assert.Equal(2u, GoneFor(output, 1).Single().LastSequence);
        }

        [Fact]
        public void FiftyMonstersInRange_SplitIntoThreePacketsOf24OrFewer_WithRisingSequences()
        {
            var r = new MonsterReplicator();
            var all = Enumerable.Range(0, 50).Select(i => M((ushort)i, 100 + i)).ToArray();
            var packets = r.Update(all, At((1, 100f, 100f))).Select(o => o.message).OfType<MonsterStates>().ToList();
            Assert.Equal(3, packets.Count);
            Assert.All(packets, p => Assert.True(p.Monsters.Length <= MonsterStates.MaxPerPacket));
            Assert.Equal(50, packets.Sum(p => p.Monsters.Length));
            Assert.Equal(packets.Select(p => p.Sequence).OrderBy(s => s), packets.Select(p => p.Sequence));
            Assert.Equal(3, packets.Select(p => p.Sequence).Distinct().Count());

            var next = r.Update(all, At((1, 100f, 100f))).Select(o => o.message).OfType<MonsterStates>().First();
            Assert.True(next.Sequence > packets.Last().Sequence);
        }

        [Fact]
        public void ClientWithNoPosition_GetsNothing()
        {
            var r = new MonsterReplicator();
            var output = r.Update(new[] { M(1, 100) }, At());
            Assert.Empty(output);
        }

        [Fact]
        public void ClientThatLeftAndCameBack_GetsEverythingAgain()
        {
            var r = new MonsterReplicator();
            var all = new[] { M(1, 100) };
            r.Update(all, At((1, 100f, 100f)));
            r.Update(all, At());
            var output = r.Update(all, At((1, 100f, 100f)));
            Assert.Equal(new ushort[] { 1 }, StatesFor(output, 1));
            Assert.Empty(GoneFor(output, 1));
        }
    }
}
