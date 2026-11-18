using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Xna.Framework;
using ProjectTower;
using ProjectTower.menu.levels;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// Names typed with an input method, and pasted with Ctrl+V (NameInput). The game's own reading of the keys stays
    /// for erasing and confirming; the letters it adds from the keys are taken back, since the same letters come as
    /// text, in the right case, and the keys pressed while an input method composes are no letters of the name at all.
    /// </summary>
    internal static class NameTyping
    {
        private const int MaxLength = 16;
        private const char CtrlV = '\u0016';
        private const double StaleSeconds = 0.5;

        private static readonly List<(string text, bool paste, double at)> Typed = new List<(string, bool, double)>();
        private static bool _hooked, _heard, _composed;

        /// <summary>Once the game's window is there: its text input is heard.</summary>
        public static void Hook()
        {
            if (_hooked || Game1.game == null) return;
            _hooked = true;
            Game1.game.Window.TextInput += (sender, e) => OnChar(e.Character);
            CoopRuntime.Log.Event("name_typing_hooked");
        }

        private static void OnChar(char c)
        {
            _heard = true;
            if (c == CtrlV)
            {
                var text = Clipboard();
                if (!string.IsNullOrEmpty(text)) Typed.Add((text, true, CoopRuntime.Now));
                return;
            }
            Typed.Add((c.ToString(), false, CoopRuntime.Now));
        }

        /// <summary>Test builds: text as an input method would send it.</summary>
        public static void TypeForTest(string text)
        {
            foreach (var c in text) OnChar(c);
        }

        /// <summary>NameCharacter.UpdateName prefix: the name as it stands before the game reads the keys.</summary>
        public static void UpdatePrefix(out string __state) => __state = NameCharacter.NameBuffer?.ToString();

        /// <summary>NameCharacter.UpdateName postfix.</summary>
        public static void UpdatePostfix(bool selected, string __state)
        {
            var buffer = NameCharacter.NameBuffer;
            var now = CoopRuntime.Now;
            Typed.RemoveAll(t => now - t.at > StaleSeconds);
            if (!selected || buffer == null || __state == null)
            {
                Typed.Clear();
                return;
            }
            var composing = Composing();
            var name = buffer.ToString();
            // While an input method composes (and in the frame it ends), the keys belong to it: nothing the game did counts.
            if (composing || _composed) name = __state;
            // Else a letter the game added from a key is taken back once the window's text is known to arrive.
            else if (_heard && name.Length > __state.Length) name = __state;
            _composed = composing;

            var added = false;
            foreach (var (text, paste, _) in Typed)
            {
                var next = NameInput.Apply(name, text, MaxLength, paste);
                added |= next != name;
                name = next;
            }
            Typed.Clear();
            if (name == buffer.ToString()) return;
            buffer.Clear();
            buffer.Append(name);
            if (added && CoopRuntime.Options.SmokeInput) CoopRuntime.Log.Event("name_typed", new { name });
        }

        [DllImport("imm32.dll")]
        private static extern IntPtr ImmGetContext(IntPtr window);

        [DllImport("imm32.dll")]
        private static extern bool ImmReleaseContext(IntPtr window, IntPtr context);

        [DllImport("imm32.dll", CharSet = CharSet.Unicode)]
        private static extern int ImmGetCompositionStringW(IntPtr context, int index, IntPtr buffer, int length);

        private const int CompositionString = 0x8;

        private static bool Composing()
        {
            try
            {
                var window = Game1.game.Window.Handle;
                var context = ImmGetContext(window);
                if (context == IntPtr.Zero) return false;
                try { return ImmGetCompositionStringW(context, CompositionString, IntPtr.Zero, 0) > 0; }
                finally { ImmReleaseContext(window, context); }
            }
            catch (Exception)
            {
                return false;
            }
        }

        [DllImport("user32.dll")]
        private static extern bool OpenClipboard(IntPtr owner);

        [DllImport("user32.dll")]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll")]
        private static extern IntPtr GetClipboardData(uint format);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalLock(IntPtr memory);

        [DllImport("kernel32.dll")]
        private static extern bool GlobalUnlock(IntPtr memory);

        private const uint UnicodeText = 13;

        private static string Clipboard()
        {
            try
            {
                if (!OpenClipboard(IntPtr.Zero)) return null;
                try
                {
                    var handle = GetClipboardData(UnicodeText);
                    if (handle == IntPtr.Zero) return null;
                    var text = GlobalLock(handle);
                    if (text == IntPtr.Zero) return null;
                    try { return Marshal.PtrToStringUni(text); }
                    finally { GlobalUnlock(handle); }
                }
                finally
                {
                    CloseClipboard();
                }
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
