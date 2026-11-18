using System;
using System.Text;

namespace SaltCoop.Core.Session
{
    /// <summary>
    /// The room's number (phase 7A): six digits, made once when a player first opens a room in the menu, and from then
    /// on the room password. Digits only, so it can be read out to a friend and set with a gamepad.
    /// </summary>
    public static class RoomCode
    {
        public const int Length = 6;

        public static string New(Random random)
        {
            var sb = new StringBuilder(Length);
            for (var i = 0; i < Length; i++) sb.Append((char)('0' + random.Next(10)));
            return sb.ToString();
        }

        public static bool IsValid(string text)
        {
            if (text == null || text.Length != Length) return false;
            foreach (var c in text)
            {
                if (c < '0' || c > '9') return false;
            }
            return true;
        }

        /// <summary>A key typed on the number page: a digit is added while there is room for it.</summary>
        public static string Type(string current, char c)
        {
            current = current ?? "";
            return c >= '0' && c <= '9' && current.Length < Length ? current + c : current;
        }

        public static string Erase(string current) => string.IsNullOrEmpty(current) ? "" : current.Substring(0, current.Length - 1);

        /// <summary>A gamepad's up or down at one place of the number: the digit there turns, 9 going on to 0. Places
        /// before it that were still empty become zeros.</summary>
        public static string Dial(string current, int position, int step)
        {
            current = current ?? "";
            if (position < 0 || position >= Length) return current;
            var digits = current.PadRight(position + 1, '0').ToCharArray();
            digits[position] = (char)('0' + (((digits[position] - '0' + step) % 10) + 10) % 10);
            return new string(digits);
        }
    }
}
