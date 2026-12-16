using System;
using System.IO;
using System.Linq;
using System.Text;
using MapEdit;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using ProjectTower;
using ProjectTower.config;
using ProjectTower.gamestate;
using ProjectTower.hud;
using ProjectTower.menu;
using ProjectTower.menu.levels;
using ProjectTower.player;
using ProjectTower.steam;
using SaltCoop.Core;
using SaltCoop.Core.Session;
using SaltCoop.Steam;

namespace SaltCoop.Game
{
    /// <summary>
    /// The way to play, picked in the game's own title menu (phase 7A, menu mode): three pages added after the game's
    /// forty-four, drawn and steered by the game's menu code. "Press start" leads to the first; the game's main menu
    /// (new game, load game) follows once a way is picked, and its cancel leads back here.
    /// </summary>
    internal static class CoopMenu
    {
        public const int ModeLevel = 44, JoinLevel = 45, CodeLevel = 46;
        private const int PressStartLevel = 0, MainLevel = 1;
        private const int GameStateMenu = 2;
        private const int SimplifiedChinese = 7, TraditionalChinese = 11;
        private const double RoomsRefreshSeconds = 5;

        private const string NoSteam = "Steam \u6ca1\u6709\u8fd0\u884c\uff0c\u73b0\u5728\u53ea\u80fd\u5355\u4eba\u6e38\u620f\uff1b\u542f\u52a8 Steam \u540e\u91cd\u65b0\u6253\u5f00\u6e38\u620f\u5373\u53ef\u8054\u673a";
        private const string BadCode = "\u623f\u95f4\u53f7\u662f 6 \u4f4d\u6570\u5b57";
        private const string CodeHint = "\u952e\u76d8\u76f4\u63a5\u8f93\u5165\u6570\u5b57\uff0c\u9000\u683c\u5220\u9664\uff1b\u624b\u67c4\u7528\u4e0a\u4e0b\u6539\u6570\u5b57\u3001\u5de6\u53f3\u6362\u4f4d";
        private const string CodeHintEnglish = "Type the digits, Backspace erases; on a gamepad up/down turn a digit, left/right move";
        private const string BadCodeEnglish = "A room number has 6 digits";
        private const string HintKey = "codehint";

        public static bool Active => CoopRuntime.Options != null && CoopRuntime.Options.MenuMode;

        /// <summary>The pages speak Chinese in a Chinese game and English in any other (owner, 2026-11-17).</summary>
        private static bool English => ConfigMgr.language != SimplifiedChinese && ConfigMgr.language != TraditionalChinese;

        private static string Say(string chinese, string english) => English ? english : chinese;

        private static bool IsPage(int level) => level == ModeLevel || level == JoinLevel || level == CodeLevel;

        /// <summary>
        /// LogoRender.Update postfix: the game's title picture (the astrolabe with the game's name) stays behind the
        /// mod's pages as it does behind the game's main menu; the game fades it out behind any page it does not know.
        /// </summary>
        public static void LogoPostfix(Player p)
        {
            if (!Active || p == null) return;
            var menu = p.menuMgr;
            var shown = IsPage(menu.curLev) && !(menu.transMode == 1 && !IsPage(menu.transLevel) && menu.transLevel != MainLevel && menu.transLevel != PressStartLevel);
            var coming = menu.transMode == 1 && IsPage(menu.transLevel);
            if (!shown && !coming) return;
            // The game has just taken one step towards "gone" (or held it there): take that back and one towards "shown".
            LogoRender.logoAlpha = Math.Min(1f, LogoRender.logoAlpha + 2f * Game1.frameTime);
        }

        private static bool SteamMissing => CoopRuntime.Options.Transport == TransportKind.Steam && !SteamServiceMgr.steamInitialized;

        /// <summary>MenuMgr.Init postfix: the pages go after the game's own.</summary>
        public static void InitPostfix(MenuMgr __instance)
        {
            if (!Active) return;
            var levels = __instance.menuLevel;
            if (levels.Length <= CodeLevel)
            {
                Array.Resize(ref levels, CodeLevel + 1);
                __instance.menuLevel = levels;
            }
            levels[ModeLevel] = new Mode();
            levels[JoinLevel] = new Join();
            levels[CodeLevel] = new Code();
        }

        /// <summary>PressStart.Select postfix: until a way to play is picked, "press start" leads to its page.</summary>
        public static void PressStartPostfix(Player p)
        {
            if (!Active || CoopRuntime.Options.ModeChosen) return;
            if (p.menuMgr.transMode == 1 && p.menuMgr.transLevel == MainLevel) p.menuMgr.transLevel = ModeLevel;
        }

        /// <summary>Main.Cancel prefix: back from the main menu is the page of the ways to play.</summary>
        public static bool MainCancelPrefix(Player p)
        {
            if (!Active) return true;
            p.menuMgr.DoLevelTrans(ModeLevel);
            return false;
        }

        private const int MainNewGame = 0, MainLoadGame = 1;
        private const string NotConnected = "\u6b63\u5728\u8fde\u63a5\u623f\u4e3b\uff0c\u8fde\u4e0a\u540e\u624d\u80fd\u9009\u89d2\u8272\uff1b\u60f3\u5355\u4eba\u73a9\u8bf7\u6309\u53d6\u6d88\uff0c\u6539\u9009\u5355\u4eba\u6e38\u620f";
        private const string NotConnectedEnglish = "Connecting to the host: pick your character once connected. To play alone, cancel and pick Solo";

        /// <summary>
        /// Main.Select prefix: a player who picked "join a room" cannot open a save before the host's world is here.
        /// Opened earlier, the save would start alone in its own world, and the player would not know why (owner,
        /// 2026-11-17). Options and notes stay open.
        /// </summary>
        public static bool MainSelectPrefix(MenuLevel __instance)
        {
            if (!Active || CoopRuntime.Options.Role != SessionRole.Join) return true;
            if (__instance.selected != MainNewGame && __instance.selected != MainLoadGame) return true;
            if (CoopRuntime.HostWorld != null) return true;
            // A standing line, gone the moment the host's world is here: as a note of six seconds it still said "not
            // connected" after the connection, which took four (owner's test, 2026-11-17).
            StatusOverlay.Hold(HeldKey, Say(NotConnected, NotConnectedEnglish));
            CoopRuntime.Log.Event("menu_load_held", new { line = __instance.selected });
            return false;
        }

        private const string HeldKey = "loadheld";

        /// <summary>Every frame: the line about not being connected goes once it is no longer true.</summary>
        public static void Update()
        {
            if (!Active) return;
            if (CoopRuntime.Options.Role != SessionRole.Join || CoopRuntime.HostWorld != null || WorldEntry.IsWorldReady) StatusOverlay.Release(HeldKey);
        }

        private static int _shown = -1;
        private static double _shownAt;

        private static void NoteShown(int level, MenuLevel page)
        {
            // Called every frame the page is the current one: logged when it comes up, also when it comes up again.
            var now = CoopRuntime.Now;
            var again = now - _shownAt > 0.5;
            _shownAt = now;
            if (_shown == level && !again) return;
            _shown = level;
            CoopRuntime.Log.Event("menu_level", new { level, items = page.item.Select(i => i.str[0].ToString()).ToArray() });
        }

        /// <summary>A page of the mod: the game draws it, with its Simplified Chinese glyphs whatever its language is.</summary>
        private abstract class Page : MenuLevel
        {
            protected abstract int Level { get; }

            protected void Name(string text)
            {
                title = new StringBuilder(text);
                showTitle = true;
            }

            public override void SelectedUpdate(Player p)
            {
                base.SelectedUpdate(p);
                NoteShown(Level, this);
            }

            public override void Draw(Player p, float scale, Rectangle dRect)
            {
                if (alpha <= 0f) return;
                var language = ConfigMgr.language;
                ConfigMgr.language = SimplifiedChinese;
                try
                {
                    base.Draw(p, scale, dRect);
                }
                finally
                {
                    ConfigMgr.language = language;
                    Text.ResetGlyphsLangSelect(language);
                }
            }
        }

        private sealed class Mode : Page
        {
            public const int Solo = 0, Host = 1, JoinRoom = 2;

            protected override int Level => ModeLevel;

            public Mode()
            {
                // No heading: the game's title picture stands behind the page, as behind the game's main menu.
                item = new[]
                {
                    new MenuItem(Solo, Say("\u5355\u4eba\u6e38\u620f", "Solo")),
                    new MenuItem(Host, Say("\u4e3b\u6301\u623f\u95f4", "Host")),
                    new MenuItem(JoinRoom, Say("\u52a0\u5165\u623f\u95f4", "Join")),
                };
            }

            public override void Select(Player p, int o)
            {
                if (selected != Solo && SteamMissing)
                {
                    StatusOverlay.Notice(NoSteam, 8);
                    CoopRuntime.Log.Event("menu_no_steam");
                    return;
                }
                switch (selected)
                {
                    case Solo:
                        CoopRuntime.ChooseMode(SessionRole.Solo);
                        p.menuMgr.DoLevelTrans(MainLevel);
                        break;
                    case Host:
                        CoopRuntime.ChooseMode(SessionRole.Host);
                        p.menuMgr.DoLevelTrans(MainLevel);
                        break;
                    case JoinRoom:
                        ((Join)p.menuMgr.menuLevel[JoinLevel]).Open();
                        p.menuMgr.DoLevelTrans(JoinLevel);
                        break;
                }
            }

            public override void Cancel(Player p, int o) => p.menuMgr.DoLevelTrans(PressStartLevel);
        }

        private sealed class Join : Page
        {
            private JoinEntry[] _entries = new JoinEntry[0];
            private double _nextRefresh;

            protected override int Level => JoinLevel;

            public Join()
            {
                Name(Say("\u52a0\u5165\u623f\u95f4", "Join a Room"));
                item = new MenuItem[0];
                Rebuild();
            }

            public void Open()
            {
                SteamRooms.Refresh();
                _nextRefresh = CoopRuntime.Now + RoomsRefreshSeconds;
                Rebuild();
            }

            private void Rebuild()
            {
                var o = CoopRuntime.Options;
                string loopback = null;
                if (o.Transport == TransportKind.Loopback)
                {
                    var address = string.IsNullOrEmpty(o.JoinAddress) ? "127.0.0.1" : o.JoinAddress;
                    loopback = address.Contains(":") ? address : address + ":" + o.Port;
                }
                var entries = JoinList.Build(SteamRooms.Current, Core.Session.SessionConfig.RoomVersion, CoopRuntime.RememberedRoom, loopback, English);
                if (entries.Length == _entries.Length && entries.Zip(_entries, (a, b) => a.Text == b.Text && a.Enabled == b.Enabled && a.Lobby == b.Lobby).All(same => same)) return;
                _entries = entries;
                item = entries.Select((e, i) => new MenuItem(i, e.Text) { locked = !e.Enabled }).ToArray();
                if (selected >= item.Length) selected = item.Length - 1;
                CoopRuntime.Log.Event("menu_entries", new { entries = entries.Select(e => e.Kind + (e.Enabled ? "" : " (off)") + ": " + e.Text).ToArray() });
            }

            public override void SelectedUpdate(Player p)
            {
                base.SelectedUpdate(p);
                if (CoopRuntime.Now >= _nextRefresh)
                {
                    _nextRefresh = CoopRuntime.Now + RoomsRefreshSeconds;
                    SteamRooms.Refresh();
                }
                Rebuild();
            }

            public override void Select(Player p, int o)
            {
                if (selected < 0 || selected >= _entries.Length) return;
                var e = _entries[selected];
                switch (e.Kind)
                {
                    case JoinKind.FriendRoom:
                        CoopRuntime.ChooseMode(SessionRole.Join, null, e.Lobby);
                        p.menuMgr.DoLevelTrans(MainLevel);
                        break;
                    case JoinKind.Remembered:
                        CoopRuntime.ChooseMode(SessionRole.Join, CoopRuntime.RememberedRoom);
                        p.menuMgr.DoLevelTrans(MainLevel);
                        break;
                    case JoinKind.Loopback:
                        CoopRuntime.ChooseMode(SessionRole.Join);
                        p.menuMgr.DoLevelTrans(MainLevel);
                        break;
                    case JoinKind.TypeCode:
                        p.menuMgr.DoLevelTrans(CodeLevel);
                        break;
                }
            }

            public override void Cancel(Player p, int o) => p.menuMgr.DoLevelTrans(ModeLevel);
        }

        /// <summary>The room's number: digits from the keyboard, or turned place by place with up, down, left and right.</summary>
        private sealed class Code : Page
        {
            private string _code = "";
            private int _place;
            private KeyboardState _before;

            protected override int Level => CodeLevel;

            public Code()
            {
                Name(Heading());
                item = new[] { new MenuItem(0, Shown()) };
            }

            public void Set(string code)
            {
                _code = code ?? "";
                _place = Math.Min(_code.Length, RoomCode.Length - 1);
            }

            private string Shown()
            {
                var sb = new StringBuilder();
                for (var i = 0; i < RoomCode.Length; i++)
                {
                    if (i > 0) sb.Append(' ');
                    sb.Append(i < _code.Length ? _code[i] : '-');
                }
                return sb.ToString();
            }

            private string Heading() => Say("\u8f93\u5165\u623f\u95f4\u53f7 \u7b2c " + (_place + 1) + " \u4f4d", "Room number, digit " + (_place + 1));

            public override void SelectedUpdate(Player p)
            {
                base.SelectedUpdate(p);
                var keys = GlobalInputMgr.ks;
                foreach (var key in keys.GetPressedKeys())
                {
                    if (_before.IsKeyDown(key)) continue;
                    if (key >= Keys.D0 && key <= Keys.D9) _code = RoomCode.Type(_code, (char)('0' + (key - Keys.D0)));
                    else if (key >= Keys.NumPad0 && key <= Keys.NumPad9) _code = RoomCode.Type(_code, (char)('0' + (key - Keys.NumPad0)));
                    else if (key == Keys.Back) _code = RoomCode.Erase(_code);
                    else continue;
                    _place = Math.Min(_code.Length, RoomCode.Length - 1);
                }
                _before = keys;

                var id = p.ID;
                if (p.menuMgr.keys.GetLeft(id) > -1) _place = Math.Max(0, _place - 1);
                if (p.menuMgr.keys.GetRight(id) > -1) _place = Math.Min(Math.Min(_code.Length, RoomCode.Length - 1), _place + 1);
                if (p.menuMgr.keys.GetUp(id) > -1) _code = RoomCode.Dial(_code, _place, 1);
                if (p.menuMgr.keys.GetDown(id) > -1) _code = RoomCode.Dial(_code, _place, -1);

                var shown = Shown();
                if (shown != item[0].str[0].ToString() && CoopRuntime.Options.SmokeInput) CoopRuntime.Log.Event("menu_code", new { shown, place = _place });
                item[0].str[0] = new StringBuilder(shown);
                title = new StringBuilder(Heading());
                // How to set it stands at the top of the screen, as the mod's other lines do, while this page shows.
                // (This runs on while the page fades out: held there, the line stayed for good after the page, 0.7.1.)
                if (p.menuMgr.transMode == 0) StatusOverlay.Hold(HintKey, Say(CodeHint, CodeHintEnglish));
                else StatusOverlay.Release(HintKey);
            }

            public override void Select(Player p, int o)
            {
                if (!RoomCode.IsValid(_code))
                {
                    StatusOverlay.Notice(Say(BadCode, BadCodeEnglish), 5);
                    return;
                }
                StatusOverlay.Release(HintKey);
                CoopRuntime.ChooseMode(SessionRole.Join, _code);
                p.menuMgr.DoLevelTrans(MainLevel);
            }

            public override void Cancel(Player p, int o)
            {
                StatusOverlay.Release(HintKey);
                p.menuMgr.DoLevelTrans(JoinLevel);
            }
        }

        /// <summary>
        /// Test builds: menu-pick.request walks the pages as a player's keys do (the line is selected, then confirmed).
        /// start | solo | host | join | entry:N | code:DIGITS | back | slot:N | goto:PAGE | show:DIGITS | confirm. It waits
        /// until the menu stands still.
        /// </summary>
        public static void PollSmoke()
        {
            var file = Path.Combine(CoopRuntime.Profile.LogDir, "menu-pick.request");
            if (!File.Exists(file)) return;
            if (!Loader.loaded || GameStateManager.gameState != GameStateMenu) return;
            var p = PlayerMgr.player[0];
            var menu = p.menuMgr;
            if (menu.transMode != 0) return;
            var text = File.ReadAllText(file).Trim();
            File.Delete(file);
            var at = menu.curLev;
            var ok = true;
            var parts = text.Split(':');
            switch (parts[0])
            {
                case "start":
                    ok = at == PressStartLevel;
                    if (ok) menu.menuLevel[PressStartLevel].Select(p, 0);
                    break;
                case "solo":
                case "host":
                case "join":
                    ok = at == ModeLevel;
                    if (ok) Pick(p, parts[0] == "solo" ? Mode.Solo : parts[0] == "host" ? Mode.Host : Mode.JoinRoom);
                    break;
                case "entry":
                    ok = at == JoinLevel && int.Parse(parts[1]) < menu.menuLevel[JoinLevel].item.Length && !menu.menuLevel[JoinLevel].item[int.Parse(parts[1])].locked;
                    if (ok) Pick(p, int.Parse(parts[1]));
                    break;
                case "code":
                    ok = at == CodeLevel;
                    if (ok)
                    {
                        ((Code)menu.menuLevel[CodeLevel]).Set(parts[1]);
                        Pick(p, 0);
                    }
                    break;
                case "back":
                    menu.menuLevel[at].Cancel(p, 0);
                    break;
                case "main":
                    // A line of the game's main menu, as the player's confirm key picks it.
                    ok = at == MainLevel;
                    if (ok) Pick(p, int.Parse(parts[1]));
                    break;
                case "type":
                    // Text as an input method sends it, given as hexadecimal code units (4f60,597d).
                    NameTyping.TypeForTest(new string(Array.ConvertAll(parts[1].Split(','), h => (char)Convert.ToInt32(h, 16))));
                    break;
                case "load":
                    // A save picked by hand in the game's list of characters (the game's own way in).
                    p.dataIdx = int.Parse(parts[1]);
                    menu.DoSpecialTrans(1);
                    break;
                case "goto":
                    menu.DoLevelTrans(int.Parse(parts[1]));
                    break;
                case "show":
                    ok = at == CodeLevel;
                    if (ok) ((Code)menu.menuLevel[CodeLevel]).Set(parts[1]);
                    break;
                case "confirm":
                    Pick(p, menu.menuLevel[at].selected);
                    break;
                case "slot":
                    WorldEntry.RequestAutoload(int.Parse(parts[1]));
                    break;
                default:
                    ok = false;
                    break;
            }
            CoopRuntime.Log.Event("menu_pick", new { what = text, at, ok, next = menu.transMode != 0 ? menu.transLevel : menu.curLev });
        }

        private static void Pick(Player p, int line)
        {
            var page = p.menuMgr.menuLevel[p.menuMgr.curLev];
            page.selected = line;
            page.Select(p, 0);
        }
    }
}
