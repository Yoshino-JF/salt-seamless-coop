using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using MonsterEdit.monsters;
using ProjectTower;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.player;
using SaltCoop.Core.Protocol;
using SaltCoop.Patches;

namespace SaltCoop.Game
{
    /// <summary>
    /// Test builds only: number-pad keys for a test field. Monsters belong to the host, so a guest's spawn key becomes a
    /// request the host carries out next to that guest. Remove or gate before a public release.
    ///   1 dog, 2 knight, 3 the selected kind; + / - choose the kind (shown in the window title);
    ///   5 mark where you stand as your test field and respawn point; 0 go to your test field.
    /// </summary>
    internal static class DevSpawn
    {
        private const float Distance = 300f;
        private const string FieldFile = "testfield.txt";

        // A lit, flat cave corridor about 6300 px wide, found by scanning the map; used until a player marks their own.
        private static readonly Vector2 DefaultField = new Vector2(54944f, 34640f);

        private static readonly (Keys key, string monster)[] Fixed =
        {
            (Keys.NumPad1, "dog"),
            (Keys.NumPad2, "knight"),
            // Wards a monster near it (it never fights itself): with a knight from NumPad2 it tests a guest's blows on a ward.
            (Keys.NumPad4, "eyeball"),
        };

        private static readonly MethodInfo AddCharacter = AccessTools.Method(typeof(CharMgr), "AddCharacter",
            new[] { typeof(string), typeof(Vector2), typeof(int), typeof(int), typeof(int) });

        private static KeyboardState _last;
        private static List<string> _kinds;
        private static int _selected;

        /// <summary>Every kind the host may spawn on request: the combat monsters (humanoids, monsters, mimics), not NPCs.</summary>
        private static List<string> Kinds
        {
            get
            {
                if (_kinds != null) return _kinds;
                _kinds = new List<string>();
                foreach (var def in MonsterCatalog.catalog)
                {
                    if (def != null && !string.IsNullOrEmpty(def.name) && MirrorPatches.IsReplicatedType(def) && !_kinds.Contains(def.name)) _kinds.Add(def.name);
                }
                return _kinds;
            }
        }

        private static string Selected => Kinds.Count == 0 ? null : Kinds[(_selected % Kinds.Count + Kinds.Count) % Kinds.Count];

        /// <summary>Call once per frame while in a session and in the world.</summary>
        public static void Update()
        {
            var game = Game1.game;
            if (game == null || !game.IsActive)
            {
                _last = default(KeyboardState);
                return;
            }
            var now = Keyboard.GetState();
            foreach (var (key, monster) in Fixed)
            {
                if (Pressed(now, key)) Request(monster);
            }
            if (Pressed(now, Keys.Add)) Select(+1);
            if (Pressed(now, Keys.Subtract)) Select(-1);
            if (Pressed(now, Keys.NumPad3) && Selected != null) Request(Selected);
            if (Pressed(now, Keys.NumPad5)) MarkField();
            if (Pressed(now, Keys.NumPad0)) GoToField();
            _last = now;
        }

        private static bool Pressed(KeyboardState now, Keys key) => now.IsKeyDown(key) && !_last.IsKeyDown(key);

        private static void Select(int step)
        {
            if (Kinds.Count == 0) return;
            _selected += step;
            CoopRuntime.SetDevHint("小键盘3刷：" + Selected + "（" + ((_selected % Kinds.Count + Kinds.Count) % Kinds.Count + 1) + "/" + Kinds.Count + "）");
        }

        /// <summary>Smoke tests stand in for key presses with request files, as they do for screenshots.</summary>
        public static void PollSmokeRequests()
        {
            var dir = CoopRuntime.Profile.LogDir;
            foreach (var file in Directory.GetFiles(dir, "devspawn-*.request"))
            {
                File.Delete(file);
                var monster = Path.GetFileNameWithoutExtension(file).Substring("devspawn-".Length);
                Request(monster);
            }
            foreach (var (name, action) in new (string, System.Action)[] { ("devfield-mark", MarkField), ("devfield-go", GoToField), ("dev-die", Die), ("dev-where", Where) })
            {
                var file = Path.Combine(dir, name + ".request");
                if (!File.Exists(file)) continue;
                File.Delete(file);
                action();
            }
        }

        private static void Request(string monster)
        {
            if (CoopRuntime.IsHost)
            {
                SpawnNear(GameStateManager.GetMainCharacter(), monster, 0);
                return;
            }
            var id = CoopRuntime.LocalPlayerId;
            if (id == MonsterState.NoPlayer) return;
            CoopRuntime.SendSpawnRequest(new SpawnRequest(id, monster));
            CoopRuntime.Log.Event("dev_spawn_requested", new { monster });
        }

        /// <summary>Host: a guest pressed a spawn key.</summary>
        public static void OnRequest(SpawnRequest request)
        {
            if (CoopRuntime.Puppets == null) return;
            foreach (var (id, c) in CoopRuntime.Puppets.LiveCharactersById)
            {
                if (id == request.PlayerId) SpawnNear(c, request.Monster, id);
            }
        }

        private static void SpawnNear(Character near, string monster, byte forPlayer)
        {
            if (near == null || !Kinds.Contains(monster)) return;
            // In front of the player, facing them.
            var ahead = near.face == 1 ? 1f : -1f;
            var loc = new Vector2(near.loc.X + ahead * Distance, near.loc.Y);
            var idx = (int)AddCharacter.Invoke(null, new object[] { monster, loc, near.face == 1 ? 0 : 1, -1, 1 });
            CoopRuntime.Log.Event("dev_spawn", new { monster, forPlayer, charIdx = idx, x = loc.X, y = loc.Y });
        }

        /// <summary>Remembers where the local player stands as the test field, and makes it the respawn point.</summary>
        private static void MarkField()
        {
            var main = GameStateManager.GetMainCharacter();
            if (main == null) return;
            File.WriteAllText(Path.Combine(CoopRuntime.Profile.ConfigDir, FieldFile),
                main.loc.X.ToString("R", CultureInfo.InvariantCulture) + "," + main.loc.Y.ToString("R", CultureInfo.InvariantCulture));
            SetRespawn(main.loc);
            CoopRuntime.SetDevHint("已把这里设为测试场和复活点");
            CoopRuntime.Log.Event("dev_field_marked", new { x = main.loc.X, y = main.loc.Y });
        }

        /// <summary>Moves the local player to the test field (their own, or the default one) and respawns them there.</summary>
        private static void GoToField()
        {
            var main = GameStateManager.GetMainCharacter();
            if (main == null) return;
            var field = ReadField() ?? DefaultField;
            main.loc = field;
            main.traj = Vector2.Zero;
            // A fall is measured from where the player last stood; a jump down to the field must not count as one.
            main.update.lastGroundedLoc = field;
            SetRespawn(field);
            CoopRuntime.SetDevHint("已传送到测试场");
            CoopRuntime.Log.Event("dev_field_go", new { x = field.X, y = field.Y });
        }

        private static void Die()
        {
            var main = GameStateManager.GetMainCharacter();
            if (main != null) main.hp = 0f;
            CoopRuntime.Log.Event("dev_died");
        }

        private static void Where()
        {
            var main = GameStateManager.GetMainCharacter();
            if (main != null) CoopRuntime.Log.Event("dev_where", new { x = main.loc.X, y = main.loc.Y, hp = main.hp, state = main.state, dying = main.dyingFrame, anim = main.anim.animName, platform = main.platform });
        }

        private static Vector2? ReadField()
        {
            try
            {
                var parts = File.ReadAllText(Path.Combine(CoopRuntime.Profile.ConfigDir, FieldFile)).Split(',');
                return new Vector2(float.Parse(parts[0], CultureInfo.InvariantCulture), float.Parse(parts[1], CultureInfo.InvariantCulture));
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        private static void SetRespawn(Vector2 loc)
        {
            var idx = GameStateManager.mainPlayerIdx;
            if (idx >= 0 && idx < PlayerMgr.player.Length) PlayerMgr.player[idx].respawnLoc = loc;
        }
    }
}
