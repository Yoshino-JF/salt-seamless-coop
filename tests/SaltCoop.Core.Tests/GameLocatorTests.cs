using System;
using System.IO;
using SaltCoop.Core;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public sealed class GameLocatorTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "saltcoop-locator-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private string Library(string name, bool withGame)
        {
            var library = Path.Combine(_root, name);
            Directory.CreateDirectory(Path.Combine(library, "steamapps"));
            if (withGame)
            {
                var game = Path.Combine(library, "steamapps", "common", "Salt and Sanctuary");
                Directory.CreateDirectory(game);
                File.WriteAllText(Path.Combine(game, "salt.exe"), "x");
            }
            return library;
        }

        private static string Vdf(params string[] libraries)
        {
            var text = "\"libraryfolders\"\n{\n";
            for (var i = 0; i < libraries.Length; i++)
                text += "\t\"" + i + "\"\n\t{\n\t\t\"path\"\t\t\"" + libraries[i].Replace("\\", "\\\\") + "\"\n\t\t\"label\"\t\t\"\"\n\t}\n";
            return text + "}\n";
        }

        [Fact]
        public void FindsGameInSecondaryLibrary()
        {
            var steam = Library("steam", false);
            var second = Library("second", true);
            File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), Vdf(steam, second));
            Assert.Equal(Path.Combine(second, "steamapps", "common", "Salt and Sanctuary"), GameLocator.Find(steam));
        }

        [Fact]
        public void FindsGameInMainLibrary_EvenIfNotListed()
        {
            var steam = Library("steam", true);
            File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), Vdf());
            Assert.Equal(Path.Combine(steam, "steamapps", "common", "Salt and Sanctuary"), GameLocator.Find(steam));
        }

        [Fact]
        public void ReturnsNull_WhenGameIsNotInstalled()
        {
            var steam = Library("steam", false);
            File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), Vdf(steam, Path.Combine(_root, "gone")));
            Assert.Null(GameLocator.Find(steam));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(@"Z:\no\such\steam")]
        public void ReturnsNull_WhenSteamPathIsUnusable(string steamPath)
        {
            Assert.Null(GameLocator.Find(steamPath));
        }

        [Fact]
        public void MalformedVdf_DoesNotThrow()
        {
            var steam = Library("steam", false);
            File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), "\"path\" \"unterminated");
            Assert.Null(GameLocator.Find(steam));
        }
    }
}
