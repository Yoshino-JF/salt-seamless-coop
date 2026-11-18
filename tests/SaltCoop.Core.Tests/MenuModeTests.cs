using System;
using System.IO;
using SaltCoop.Core;
using SaltCoop.Core.Session;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public sealed class MenuModeTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "saltcoop-menu-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Fact]
        public void NoArguments_IsTheMenuOnTheMainProfileOverSteam()
        {
            var o = LaunchOptions.Parse(new string[0]);
            Assert.True(o.MenuMode);
            Assert.False(o.ModeChosen);
            Assert.Equal("main", o.Profile);
            Assert.Equal(TransportKind.Steam, o.Transport);
            Assert.Equal(SessionRole.Solo, o.Role);
            Assert.False(o.NeedsPassword);
        }

        [Fact]
        public void ARoleOnTheCommandLine_IsNoMenu()
        {
            var o = LaunchOptions.Parse(new[] { "--profile", "host", "--host", "--transport", "steam" });
            Assert.False(o.MenuMode);
            Assert.True(o.ModeChosen);
            Assert.True(o.NeedsPassword);
        }

        [Fact]
        public void AProfileAlone_IsNoMenu()
        {
            var o = LaunchOptions.Parse(new[] { "--profile", "dev-solo" });
            Assert.False(o.MenuMode);
            Assert.Equal(TransportKind.Loopback, o.Transport);
        }

        [Fact]
        public void TheMenuFlag_KeepsTheProfileAndTransportGiven()
        {
            var o = LaunchOptions.Parse(new[] { "--menu", "--profile", "smoke-menu-host", "--transport", "loopback", "--port", "27700" });
            Assert.True(o.MenuMode);
            Assert.Equal("smoke-menu-host", o.Profile);
            Assert.Equal(TransportKind.Loopback, o.Transport);
        }

        [Fact]
        public void TheMenuFlag_DoesNotGoWithARole()
        {
            Assert.Throws<OptionsException>(() => LaunchOptions.Parse(new[] { "--menu", "--host" }));
        }

        [Fact]
        public void ChoosingInTheMenu_SetsTheRole()
        {
            var o = LaunchOptions.Parse(new[] { "--menu", "--transport", "loopback", "--port", "27700" });
            o.Choose(SessionRole.Join);
            Assert.True(o.ModeChosen);
            Assert.Equal(SessionRole.Join, o.Role);
            Assert.Equal("127.0.0.1", o.JoinAddress);
        }

        private string Profile(string name, params string[] saves)
        {
            var dir = Path.Combine(_root, "profiles", name);
            Directory.CreateDirectory(Path.Combine(dir, "savedata"));
            Directory.CreateDirectory(Path.Combine(dir, "config"));
            foreach (var s in saves) File.WriteAllText(Path.Combine(dir, "savedata", s), name + ":" + s);
            File.WriteAllText(Path.Combine(dir, "config", "config.ini"), name + " config");
            File.WriteAllText(Path.Combine(dir, "config", PasswordStore.FileName), name + "pw");
            return dir;
        }

        private string Original(params string[] saves)
        {
            var dir = Path.Combine(_root, "original", "savedata");
            Directory.CreateDirectory(dir);
            foreach (var s in saves) File.WriteAllText(Path.Combine(dir, s), "original:" + s);
            return dir;
        }

        private ProfileStore Main(string original)
        {
            var store = new ProfileStore(_root, "main");
            store.EnsureInitialized(original, null, ProfileStore.EarlierFor(_root, "main"));
            return store;
        }

        [Fact]
        public void TheMainProfile_StartsFromTheHostProfile()
        {
            Profile("host", "dat0.slv", "dat0.rand");
            Profile("guest", "dat0.slv", "dat1.slv");
            var store = Main(Original("dat0.slv"));
            Assert.Equal("host:dat0.slv", File.ReadAllText(Path.Combine(store.SaveDir, "dat0.slv")));
            Assert.Equal("host:dat0.rand", File.ReadAllText(Path.Combine(store.SaveDir, "dat0.rand")));
            Assert.False(File.Exists(Path.Combine(store.SaveDir, "dat1.slv")));
            Assert.Equal("host config", File.ReadAllText(Path.Combine(store.ConfigDir, "config.ini")));
            Assert.Equal("hostpw", PasswordStore.Load(store.ConfigDir));
        }

        [Fact]
        public void WithoutAHostProfile_ItStartsFromTheGuestProfile()
        {
            Profile("guest", "dat2.slv");
            var store = Main(Original("dat0.slv"));
            Assert.Equal("guest:dat2.slv", File.ReadAllText(Path.Combine(store.SaveDir, "dat2.slv")));
            Assert.False(File.Exists(Path.Combine(store.SaveDir, "dat0.slv")));
        }

        [Fact]
        public void AnEarlierProfileWithoutSaves_IsPassedOver()
        {
            Profile("host");
            var store = Main(Original("dat0.slv"));
            Assert.Equal("original:dat0.slv", File.ReadAllText(Path.Combine(store.SaveDir, "dat0.slv")));
        }

        [Fact]
        public void TheEarlierProfile_IsOnlyRead()
        {
            var host = Profile("host", "dat0.slv");
            Main(Original());
            Assert.Equal("host:dat0.slv", File.ReadAllText(Path.Combine(host, "savedata", "dat0.slv")));
            Assert.Single(Directory.GetFiles(Path.Combine(host, "savedata")));
        }

        [Fact]
        public void OtherProfiles_HaveNoEarlierOnes() => Assert.Empty(ProfileStore.EarlierFor(_root, "host"));

        [Fact]
        public void TheRoomsOwnHash_GoesOutInPlaceOfATypedCode()
        {
            var config = new SessionConfig { Password = "", PasswordHash = SessionConfig.HashPassword("482913") };
            Assert.Equal(SessionConfig.HashPassword("482913"), config.HashToSend);
        }

        [Fact]
        public void WithoutARoomsHash_TheTypedCodeIsHashed()
        {
            var config = new SessionConfig { Password = "482913" };
            Assert.Equal(SessionConfig.HashPassword("482913"), config.HashToSend);
        }
    }
}
