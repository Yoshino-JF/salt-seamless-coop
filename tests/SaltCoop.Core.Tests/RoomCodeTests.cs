using System;
using SaltCoop.Core.Session;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class RoomCodeTests
    {
        [Fact]
        public void ANewCode_IsSixDigits()
        {
            var random = new Random(7);
            for (var i = 0; i < 200; i++) Assert.True(RoomCode.IsValid(RoomCode.New(random)));
        }

        [Theory]
        [InlineData("482913", true)]
        [InlineData("000000", true)]
        [InlineData("48291", false)]
        [InlineData("4829134", false)]
        [InlineData("48291a", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void OnlySixDigits_AreACode(string text, bool valid) => Assert.Equal(valid, RoomCode.IsValid(text));

        [Fact]
        public void TypingADigit_AddsIt() => Assert.Equal("48", RoomCode.Type("4", '8'));

        [Fact]
        public void TypingALetter_AddsNothing() => Assert.Equal("4", RoomCode.Type("4", 'x'));

        [Fact]
        public void TypingPastSixDigits_AddsNothing() => Assert.Equal("482913", RoomCode.Type("482913", '5'));

        [Fact]
        public void Erasing_TakesTheLastDigit() => Assert.Equal("48", RoomCode.Erase("482"));

        [Fact]
        public void ErasingNothing_LeavesNothing() => Assert.Equal("", RoomCode.Erase(""));

        [Fact]
        public void DialingUp_RaisesTheDigitThere() => Assert.Equal("492", RoomCode.Dial("482", 1, 1));

        [Fact]
        public void DialingDownFromZero_WrapsToNine() => Assert.Equal("9", RoomCode.Dial("0", 0, -1));

        [Fact]
        public void DialingPastTheEnd_FillsWithZeros() => Assert.Equal("4001", RoomCode.Dial("4", 3, 1));

        [Fact]
        public void DialingOutsideTheCode_ChangesNothing() => Assert.Equal("4", RoomCode.Dial("4", 6, 1));
    }
}
