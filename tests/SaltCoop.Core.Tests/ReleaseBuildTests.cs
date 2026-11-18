using SaltCoop.Core;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class ReleaseBuildTests
    {
        [Theory]
        [InlineData(new string[0], false)]
        [InlineData(new[] { "--profile", "main" }, false)]
        [InlineData(new[] { "--profile", "host", "--host", "--transport", "steam", "--password", "x" }, false)]
        [InlineData(new[] { "--profile", "dev-host", "--host" }, true)]
        [InlineData(new[] { "--profile", "DEV-x" }, true)]
        [InlineData(new[] { "--profile", "smoke-boot" }, true)]
        [InlineData(new[] { "--smoke-input" }, true)]
        [InlineData(new[] { "--profile", "dev-host", "--host", "--dev-boss-blows", "10" }, true)]
        public void TestToolsAreAskedFor_ByATestProfileOrATestSwitch(string[] args, bool asked) =>
            Assert.Equal(asked, LaunchOptions.Parse(args).UsesTestTools);

        [Fact]
        public void WithoutTheDevelopersMark_TestToolsAreRefused() =>
            Assert.False(LaunchOptions.Parse(new[] { "--profile", "dev-host" }).MayRun(developerMark: false));

        [Fact]
        public void WithTheDevelopersMark_TestToolsRun() =>
            Assert.True(LaunchOptions.Parse(new[] { "--profile", "dev-host" }).MayRun(developerMark: true));

        [Fact]
        public void APlayersOwnStart_RunsWithoutTheMark() =>
            Assert.True(LaunchOptions.Parse(new string[0]).MayRun(developerMark: false));
    }
}
