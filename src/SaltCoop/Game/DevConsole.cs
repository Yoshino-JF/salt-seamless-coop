using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using ProjectTower;
using ProjectTower.config;
using ProjectTower.gamestate;
using ProjectTower.map;
using SaltCoop.Core.Dev;

namespace SaltCoop.Game
{
    /// <summary>
    /// Test builds, dev-* and smoke profiles only: a keyboard console over the real world's fixtures, and the game's own
    /// debug menu (gamepad: hold LT, press L3) switched on.
    ///   F7 next kind (door, switch, chest, map items by kind, trap, sanctuary, boss, mimic), at the one nearest you;
    ///   F5 / F6 select the previous / next one of that kind, F4 jumps to the selected one (a jump is never a slip of
    ///   F5 / F6: in a boss fight it would take the player out of the arena, and a teammate there with it);
    ///   F8 put the selected door, switch, chest or map item back as it was, for everyone in the session.
    /// </summary>
    internal static class DevConsole
    {
        private static readonly Dictionary<FixtureKind, string> KindNames = new Dictionary<FixtureKind, string>
        {
            { FixtureKind.Door, "门" }, { FixtureKind.Switch, "开关" }, { FixtureKind.Chest, "宝箱" },
            { FixtureKind.KeyItem, "物品-钥匙剧情" }, { FixtureKind.RuneItem, "物品-符文" }, { FixtureKind.MagicItem, "物品-祷告魔法" },
            { FixtureKind.GearItem, "物品-装备" }, { FixtureKind.ConsumableItem, "物品-消耗品" }, { FixtureKind.OtherItem, "物品-其他" },
            { FixtureKind.Trap, "陷阱" }, { FixtureKind.Sanctuary, "避难所" }, { FixtureKind.Boss, "Boss" }, { FixtureKind.Mimic, "宝箱怪" },
        };

        private static bool _on;
        private static FixtureCursor _cursor;
        private static Dictionary<Fixture, string[]> _resetFlags;
        private static KeyboardState _last;

        public static bool Enabled => DevProfiles.IsTestProfile(CoopRuntime.Options.Profile);

        /// <summary>A new map was loaded; read its fixtures again.</summary>
        public static void OnWorldReset() => _cursor = null;

        /// <summary>Call once per frame while in the world.</summary>
        public static void Update()
        {
            if (!Enabled || !WorldEntry.IsWorldReady) return;
            if (!_on)
            {
                _on = true;
                ConfigMgr.debug = 1;
                CoopRuntime.Log.Event("dev_console_on", new { debugMenu = ConfigMgr.debug });
            }
            if (!EnsureCursor()) return;

            var game = Game1.game;
            if (game == null || !game.IsActive)
            {
                _last = default(KeyboardState);
                return;
            }
            var now = Keyboard.GetState();
            if (Pressed(now, Keys.F4)) Press("F4");
            if (Pressed(now, Keys.F5)) Press("F5");
            if (Pressed(now, Keys.F6)) Press("F6");
            if (Pressed(now, Keys.F7)) Press("F7");
            if (Pressed(now, Keys.F8)) Press("F8");
            if (Pressed(now, Keys.F9)) Press("F9");
            if (Pressed(now, Keys.F10)) Press("F10");
            _last = now;
        }

        private static bool Pressed(KeyboardState now, Keys key) => now.IsKeyDown(key) && !_last.IsKeyDown(key);

        private static bool EnsureCursor()
        {
            if (_cursor != null) return true;
            if (MapMgr.map == null) return false;
            var all = DevFixtures.Read();
            _resetFlags = all.Where(a => a.resetFlags != null).ToDictionary(a => a.fixture, a => a.resetFlags);
            _cursor = new FixtureCursor(all.Select(a => a.fixture));
            var me = GameStateManager.GetMainCharacter();
            if (me != null) _cursor.Nearest(me.loc.X, me.loc.Y);
            CoopRuntime.Log.Event("dev_fixtures", new
            {
                doors = all.Count(a => a.fixture.Kind == FixtureKind.Door), switches = all.Count(a => a.fixture.Kind == FixtureKind.Switch),
                chests = all.Count(a => a.fixture.Kind == FixtureKind.Chest), traps = all.Count(a => a.fixture.Kind == FixtureKind.Trap),
                items = all.Count(a => a.fixture.Kind >= FixtureKind.KeyItem && a.fixture.Kind <= FixtureKind.OtherItem),
                keyItems = all.Count(a => a.fixture.Kind == FixtureKind.KeyItem), runeItems = all.Count(a => a.fixture.Kind == FixtureKind.RuneItem),
                magicItems = all.Count(a => a.fixture.Kind == FixtureKind.MagicItem), gearItems = all.Count(a => a.fixture.Kind == FixtureKind.GearItem),
                consumableItems = all.Count(a => a.fixture.Kind == FixtureKind.ConsumableItem),
                sanctuaries = all.Count(a => a.fixture.Kind == FixtureKind.Sanctuary), bosses = all.Count(a => a.fixture.Kind == FixtureKind.Boss),
                mimics = all.Count(a => a.fixture.Kind == FixtureKind.Mimic),
            });
            ShowHint();
            return true;
        }

        /// <summary>A console key, from the keyboard or a smoke test's request.</summary>
        public static void Press(string key)
        {
            if (!Enabled || !WorldEntry.IsWorldReady || !EnsureCursor()) return;
            var me = GameStateManager.GetMainCharacter();
            switch (key)
            {
                case "F5":
                case "F6":
                    var f = _cursor.Step(key == "F5" ? -1 : 1);
                    CoopRuntime.Log.Event("dev_step", new { kind = _cursor.Kind.ToString(), name = f?.Name });
                    break;
                case "F4": Jump(_cursor.Current); break;
                case "F7":
                    if (me != null) _cursor.NextKind(me.loc.X, me.loc.Y);
                    CoopRuntime.Log.Event("dev_kind", new { kind = _cursor.Kind.ToString(), name = _cursor.Current?.Name });
                    break;
                case "F9":
                case "F10":
                    // The save-split test kit keeps its own hint.
                    var said = key == "F9" ? DevKit.Give() : DevKit.Die();
                    if (said != null) CoopRuntime.SetDevHint(said);
                    return;
                case "F8":
                    // A fixture that cannot be put back keeps its own hint.
                    if (!Reset(_cursor.Current)) return;
                    break;
            }
            ShowHint();
        }

        /// <summary>Smoke tests: selects the fixture of a kind nearest the player, without jumping.</summary>
        public static void SelectKind(FixtureKind kind)
        {
            var me = GameStateManager.GetMainCharacter();
            if (!Enabled || !WorldEntry.IsWorldReady || me == null || !EnsureCursor()) return;
            for (var guard = 0; _cursor.Kind != kind && guard < 16; guard++) _cursor.NextKind(me.loc.X, me.loc.Y);
            if (_cursor.Kind == kind) _cursor.Nearest(me.loc.X, me.loc.Y);
            var f = _cursor.Kind == kind ? _cursor.Current : null;
            CoopRuntime.Log.Event("dev_selected", new { kind = kind.ToString(), name = f?.Name, x = f?.X, y = f?.Y });
            ShowHint();
        }

        /// <summary>Smoke tests: selects a fixture by kind and name and jumps to it.</summary>
        public static void Select(FixtureKind kind, string name)
        {
            if (!Enabled || !WorldEntry.IsWorldReady || !EnsureCursor()) return;
            for (var guard = 0; _cursor.Kind != kind && guard < 16; guard++) _cursor.NextKind(0, 0);
            for (var i = 0; i < _cursor.Count; i++)
            {
                if (_cursor.Current?.Name == name)
                {
                    Jump(_cursor.Current);
                    ShowHint();
                    return;
                }
                _cursor.Step(1);
            }
            CoopRuntime.Log.Event("dev_select_none", new { kind = kind.ToString(), name });
        }

        /// <summary>
        /// Smoke tests: takes the selected map item the way picking it up leaves the world (its flags set, its holder
        /// gone), without walking to it.
        /// </summary>
        public static void TakeCurrent()
        {
            var f = _cursor?.Current;
            var p = GameStateManager.GetMainPlayer();
            if (f == null || p == null || !_resetFlags.TryGetValue(f, out var flags) || f.Kind < FixtureKind.KeyItem || f.Kind > FixtureKind.OtherItem) return;
            var holder = DevFixtures.Holder(flags[0]);
            foreach (var flag in flags)
            {
                if (!p.flags.Contains(flag)) p.flags.Add(flag);
            }
            // A sack is a chest to the game and stays, opened; a body or a named enemy is gone.
            if (holder != null && MonsterEdit.monsters.MonsterCatalog.catalog[holder.monsterIdx].type == 2) holder.anim.SetAnimation("opened", true, true);
            else if (holder != null) holder.exists = false;
            CoopRuntime.Log.Event("dev_take", new { kind = f.Kind.ToString(), name = f.Name, flags, holder = holder != null });
        }

        private static void Jump(Fixture f)
        {
            var me = GameStateManager.GetMainCharacter();
            if (f == null || me == null) return;
            me.loc = new Vector2(f.X, f.Kind == FixtureKind.Boss || f.Kind == FixtureKind.Mimic ? OnGround(f.X, f.Y) : f.Y);
            me.traj = Vector2.Zero;
            // The game measures a fall from where the player last stood; without this a jump down counts as a deadly fall.
            me.update.lastGroundedLoc = me.loc;
            CoopRuntime.Log.Event("dev_jump", new { kind = f.Kind.ToString(), name = f.Name, x = f.X, y = f.Y, landedY = me.loc.Y });
        }

        /// <summary>
        /// Where a player put at (x, y) stands. A fixture's point can lie inside the ground (a boss's spawn point is a little
        /// below the floor): a player left there is buried, and monsters that look for a target on their own layer (the
        /// witch beside the Unskinned) never find it. Inside solid ground the player is lifted onto it, by two cells at
        /// most. Only for monsters' points: a door's or a chest's can lie in a wall, whose top is another room.
        /// </summary>
        private static float OnGround(float x, float y)
        {
            var map = MapMgr.map;
            int cx = (int)(x / 64f), cy = (int)(y / 32f);
            if (map?.col == null || cx < 0 || cx >= map.xUnits) return y;
            for (var i = 0; i < 2 && cy > 0 && cy < map.yUnits * 2 && map.col[cx, cy].col == 1; i++, cy--) y = cy * 32f;
            return y;
        }

        private static bool Reset(Fixture f)
        {
            if (f == null) return true;
            if (!_resetFlags.TryGetValue(f, out var flags))
            {
                CoopRuntime.SetDevHint(KindNames[f.Kind] + "暂时不能恢复，只能跳转");
                CoopRuntime.Log.Event("dev_reset_unsupported", new { kind = f.Kind.ToString(), name = f.Name });
                return false;
            }
            WorldSync.ApplyReset(CoopRuntime.LocalPlayerId, flags);
            if (CoopRuntime.InSession) CoopRuntime.SendWorldFlagsReset(flags);
            CoopRuntime.Log.Event("dev_reset", new { kind = f.Kind.ToString(), name = f.Name, flags });
            return true;
        }

        private static void ShowHint()
        {
            var f = _cursor?.Current;
            var p = GameStateManager.GetMainPlayer();
            var state = f == null || !_resetFlags.TryGetValue(f, out var flags) || p == null ? ""
                : p.flags.Contains(flags[0]) ? "（已开）" : "（未开）";
            var where = f == null ? "无" : (_cursor.Index + 1) + "/" + _cursor.Count + " " + f.Name + state;
            var kit = DevKit.LastResult == null ? "" : DevKit.LastResult + " | ";
            CoopRuntime.SetDevHint(kit + "测试台 " + KindNames[_cursor.Kind] + " " + where + " | F7 换种类 F5/F6 选择 F4 跳过去 F8 恢复 F9 测试包 F10 死一次");
        }
    }
}
