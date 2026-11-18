using System.Collections.Generic;
using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class HoldSignalTests
    {
        private static KeyValuePair<ushort, ushort> Pair(ushort holder, ushort held) => new KeyValuePair<ushort, ushort>(holder, held);

        [Fact]
        public void ThePairsNamed_AreReadBack()
        {
            var pairs = new[] { Pair(32768, 149), Pair(32769, 525) };
            Assert.True(HoldSignal.TryRead(HoldSignal.NameOf(pairs), out var read));
            Assert.Equal(pairs, read);
        }

        [Fact]
        public void NoPairs_IsAWordToo()
        {
            Assert.True(HoldSignal.TryRead(HoldSignal.NameOf(new KeyValuePair<ushort, ushort>[0]), out var read));
            Assert.Empty(read);
        }

        [Fact]
        public void ThePairsAreNamedInOneOrder_WhateverOrderTheyComeIn() =>
            Assert.Equal(HoldSignal.NameOf(new[] { Pair(2, 1), Pair(4, 3) }), HoldSignal.NameOf(new[] { Pair(4, 3), Pair(2, 1) }));

        [Theory]
        [InlineData("gate_3")]
        [InlineData("coop:holds:1")]
        [InlineData("coop:holds:1-x")]
        [InlineData("coop:holds:1-2-3")]
        [InlineData("coop:holds:70000-2")]
        [InlineData("coop:holds:5-5")]
        [InlineData(null)]
        public void AnythingElse_IsNotTheSignal(string name) => Assert.False(HoldSignal.TryRead(name, out _));
    }
}
