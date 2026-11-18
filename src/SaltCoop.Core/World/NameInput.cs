namespace SaltCoop.Core.World
{
    /// <summary>
    /// A character's name typed as text (0.7.2). The game reads the name from the keys A to Z alone, so what an input
    /// method composes (Chinese) never reached it. The mod listens to the window's text input instead and adds what a
    /// name may hold: letters of any script, digits, the space, the apostrophe and the hyphen.
    /// </summary>
    public static class NameInput
    {
        private static bool MayHold(char c) => !char.IsSurrogate(c) && (char.IsLetterOrDigit(c) || c == ' ' || c == '\'' || c == '-');

        /// <param name="paste">The text comes from the clipboard: only its first line is taken.</param>
        public static string Apply(string before, string typed, int max, bool paste = false)
        {
            var name = new System.Text.StringBuilder(before ?? "");
            foreach (var c in typed ?? "")
            {
                if (paste && (c == '\r' || c == '\n')) break;
                if (MayHold(c) && name.Length < max) name.Append(c);
            }
            return name.ToString();
        }
    }
}
