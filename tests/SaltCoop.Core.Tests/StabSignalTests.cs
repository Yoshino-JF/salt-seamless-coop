using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class StabSignalTests
    {
        [Fact]
        public void TheDialogNamed_IsReadBack()
        {
            Assert.True(StabSignal.TryRead(StabSignal.NameOf(47), out var dialog));
            Assert.Equal(47, dialog);
        }

        [Theory]
        [InlineData("gate_3")]
        [InlineData("coop:stab:")]
        [InlineData("coop:stab:x")]
        [InlineData("coop:stab:-1")]
        [InlineData("coop:stab:47:1")]
        [InlineData(null)]
        public void AnythingElse_IsNotTheSignal(string name) => Assert.False(StabSignal.TryRead(name, out _));

        [Fact]
        public void AGuestsWord_CountsOnlyWhileItHoldsThatTalk()
        {
            Assert.True(StabSignal.HostTakes(holder: 2, fromPlayer: 2));
            Assert.False(StabSignal.HostTakes(holder: 1, fromPlayer: 2));
            Assert.False(StabSignal.HostTakes(holder: null, fromPlayer: 2));
        }
    }
}
