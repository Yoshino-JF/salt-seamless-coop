using System;
using System.IO;
using SaltCoop.Core;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public sealed class GameLocatorFallbackTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "saltcoop-locator2-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private string Game(params string[] parts)
        {
            var dir = Path.Combine(_root, Path.Combine(parts));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "salt.exe"), "x");
            return dir;
        }

        private string Steam(string name)
        {
            var steam = Path.Combine(_root, name);
            Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
            return steam;
        }

        [Fact]
        public void AFolderGivenDirectly_IsTakenWhenTheGameIsThere()
        {
            var game = Game("anywhere", "salt");
            Assert.Equal(game, GameLocator.FindAmong(new[] { Path.Combine(_root, "empty"), game }, new string[0]));
        }

        [Fact]
        public void AFolderGivenDirectly_ComesBeforeSteam()
        {
            var direct = Game("picked");
            var steam = Steam("steam");
            Game("steam", "steamapps", "common", "Salt and Sanctuary");
            Assert.Equal(direct, GameLocator.FindAmong(new[] { direct }, new[] { steam }));
        }

        [Fact]
        public void TheSecondSteamFolder_IsLookedInWhenTheFirstHasNoGame()
        {
            var first = Steam("steam1");
            var second = Steam("steam2");
            var game = Game("steam2", "steamapps", "common", "Salt and Sanctuary");
            Assert.Equal(game, GameLocator.FindAmong(new string[0], new[] { null, first, second }));
        }

        [Fact]
        public void TheFolderSteamNamesForTheGame_IsUsedWhenItIsNotTheUsualOne()
        {
            var steam = Steam("steam");
            var game = Game("steam", "steamapps", "common", "SaltAndSanctuary");
            File.WriteAllText(Path.Combine(steam, "steamapps", "appmanifest_283640.acf"), "\"AppState\"\n{\n\t\"appid\"\t\t\"283640\"\n\t\"installdir\"\t\t\"SaltAndSanctuary\"\n}\n");
            Assert.Equal(game, GameLocator.FindAmong(new string[0], new[] { steam }));
        }

        [Fact]
        public void NothingAnywhere_IsNull() => Assert.Null(GameLocator.FindAmong(new[] { Path.Combine(_root, "a") }, new[] { Path.Combine(_root, "b") }));

        [Fact]
        public void ThePickedFolder_IsRemembered()
        {
            var game = Game("picked");
            GameLocator.Remember(_root, game);
            Assert.Equal(game, GameLocator.Remembered(_root));
        }

        [Fact]
        public void NothingRemembered_IsNull() => Assert.Null(GameLocator.Remembered(Path.Combine(_root, "none")));
    }
}
