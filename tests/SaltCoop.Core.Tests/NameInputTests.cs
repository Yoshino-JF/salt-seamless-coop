using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class NameInputTests
    {
        [Fact]
        public void ChineseTyped_IsAdded() => Assert.Equal("\u76d0\u4e0e", NameInput.Apply("\u76d0", "\u4e0e", 16));

        [Fact]
        public void LatinTyped_KeepsItsCase() => Assert.Equal("Ab", NameInput.Apply("", "Ab", 16));

        [Theory]
        [InlineData("a b", "a b")]
        [InlineData("o'neil", "o'neil")]
        [InlineData("a-b", "a-b")]
        [InlineData("r2", "r2")]
        public void WhatANameMayHold_IsKept(string typed, string expected) => Assert.Equal(expected, NameInput.Apply("", typed, 16));

        [Theory]
        [InlineData("\b")]
        [InlineData("\r")]
        [InlineData("\u0016")]
        [InlineData("\t")]
        [InlineData("[")]
        [InlineData("\ud83d\ude00")]
        public void KeysThatAreNoLetters_AddNothing(string typed) => Assert.Equal("x", NameInput.Apply("x", typed, 16));

        [Fact]
        public void ANameIsNoLongerThanTheGameAllows() => Assert.Equal("1234567890123456", NameInput.Apply("123456789012345", "678", 16));

        [Fact]
        public void NothingTyped_LeavesTheName() => Assert.Equal("x", NameInput.Apply("x", null, 16));

        [Fact]
        public void PastedText_IsOneLineOfIt() => Assert.Equal("\u5927\u80a5\u9c7c", NameInput.Apply("", "\u5927\u80a5\u9c7c\r\nmore", 16, paste: true));
    }
}
