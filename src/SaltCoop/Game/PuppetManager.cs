using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using LootEdit.loot;
using Microsoft.Xna.Framework;
using ProjectTower.character;
using ProjectTower.player;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.Sync;

namespace SaltCoop.Game
{
    /// <summary>
    /// Shows remote players as network-driven characters. Each one sits on an inactive Player slot: PlayerMgr skips inactive
    /// players, and the reserve system skips characters that have a player index, so a puppet is drawn and kept alive
    /// however far away it is, while running none of the local player logic. Slot 0 is always the local player.
    /// </summary>
    internal sealed class PuppetManager
    {
        private const double LogIntervalSeconds = 5;

        private sealed class Puppet
        {
            public byte Id;
            public string Name;
            public int Slot;
            public readonly SnapshotBuffer Buffer = new SnapshotBuffer(adaptive: true);
            public Character Character;
            public string AnimName;
            public double LastLog;
            /// <summary>Times the shown animation went back within the same animation since the last log.</summary>
            public int Windbacks;
            public PlayerState LastApplied;
            public PlayerState FastPose;
            public uint AppliedLookVersion;
            public PlayerLook AppliedLook;
        }

        private static readonly System.Reflection.MethodInfo AddCharacter = AccessTools.Method(typeof(CharMgr), "AddCharacter",
            new[] { typeof(string), typeof(Vector2), typeof(int), typeof(int), typeof(int) });
        private static readonly System.Reflection.MethodInfo SetPlayerIdx = AccessTools.Method(typeof(Character), "SetPlayerIdx");
        private static readonly System.Reflection.MethodInfo ResetPlayer = AccessTools.Method(typeof(Player), "Reset");
        private static readonly System.Reflection.MethodInfo ResetInventory = AccessTools.Method(typeof(PlayerInv), "Reset");

        private readonly Dictionary<byte, Puppet> _puppets = new Dictionary<byte, Puppet>();
        private readonly Dictionary<byte, PlayerLook> _looks = new Dictionary<byte, PlayerLook>();

        public int Count => _puppets.Count;

        /// <summary>Puppet characters that currently exist in the world.</summary>
        public IEnumerable<Character> LiveCharacters => _puppets.Values.Where(IsAlive).Select(p => p.Character);

        public IEnumerable<(byte id, Character c)> LiveCharactersById => _puppets.Values.Where(IsAlive).Select(p => (p.Id, p.Character));

        /// <summary>
        /// Every teammate and where it is: its puppet's place while it has one, else the place it last reported (a
        /// teammate too far away has no puppet here).
        /// </summary>
        public IEnumerable<(byte id, string name, float x, float y, Character c)> Teammates
        {
            get
            {
                foreach (var p in _puppets.Values)
                {
                    if (IsAlive(p)) yield return (p.Id, p.Name, p.Character.loc.X, p.Character.loc.Y, p.Character);
                    else if (p.LastApplied != null) yield return (p.Id, p.Name, p.LastApplied.X, p.LastApplied.Y, null);
                }
            }
        }

        /// <summary>
        /// Where a teammate really is: the place in its newest report, as it came. The local player is put there when it
        /// goes to that teammate (joining, a boss fight's start, travel). Not the puppet's place: a puppet is drawn a
        /// moment behind and between two reports, a line that can cut through a floor or a wall, and has no ground under
        /// it; a guest put where the host's puppet was drawn stood inside the ground (a player's report on 0.8.2).
        /// </summary>
        public bool TryRealPlace(byte id, out (Vector2 loc, int platform, PlayerState state) place)
        {
            place = default;
            if (!_puppets.TryGetValue(id, out var p)) return false;
            var latest = p.Buffer.Latest;
            if (latest == null) return false;
            // A fatal landing can arrive while the delayed puppet still shows a living player.
            var loc = PlaceHere(latest, out var platform);
            place = (loc, platform, latest);
            return true;
        }

        /// <summary>The state last applied to a player's puppet (for smoke traces).</summary>
        public PlayerState LastApplied(byte id) => _puppets.TryGetValue(id, out var p) ? p.LastApplied : null;

        public bool DrawUpsideDown(Character c)
        {
            foreach (var p in _puppets.Values)
                if (ReferenceEquals(p.Character, c) && IsAlive(p)) return p.LastApplied?.UpsideDown == true;
            return false;
        }

        public bool IsPuppet(Character c)
        {
            foreach (var p in _puppets.Values)
            {
                if (ReferenceEquals(p.Character, c)) return true;
            }
            return false;
        }

        public void OnPlayerJoined(byte id, string name)
        {
            if (_puppets.ContainsKey(id)) return;
            var slot = Enumerable.Range(1, PlayerMgr.player.Length - 1).FirstOrDefault(s => _puppets.Values.All(p => p.Slot != s));
            if (slot == 0)
            {
                CoopRuntime.Log.Event("puppet_no_slot", new { id });
                return;
            }
            _puppets[id] = new Puppet { Id = id, Name = name, Slot = slot };
            CoopRuntime.Log.Event("peer_joined", new { id, name, slot });
        }

        public void OnPlayerLeft(byte id)
        {
            if (!_puppets.TryGetValue(id, out var puppet)) return;
            if (puppet.Character != null) HitBridge.EndFor(puppet.Character, "player_left");
            Despawn(puppet);
            _puppets.Remove(id);
            _looks.Remove(id);
            CoopRuntime.Log.Event("puppet_removed", new { id });
        }

        public void Clear()
        {
            foreach (var id in _puppets.Keys.ToList()) OnPlayerLeft(id);
        }

        /// <summary>Keeps the newest look per player and applies it at once if that puppet is on screen.</summary>
        public void OnLook(PlayerLook look)
        {
            if (!look.HasValidShape) return;
            if (_looks.TryGetValue(look.PlayerId, out var known) && look.Version <= known.Version) return;
            _looks[look.PlayerId] = look;
            if (_puppets.TryGetValue(look.PlayerId, out var puppet) && IsAlive(puppet)) ApplyLook(puppet);
        }

        public void OnState(PlayerState s)
        {
            // Network messages are drained before Update, including frames spent at the title.
            if (_puppets.TryGetValue(s.PlayerId, out var puppet))
            {
                if (CoopRuntime.Options?.SmokeInput == true && puppet.Buffer.Latest?.Hp > s.Hp)
                    SmokeDuel.Mark("received", s.PlayerId);
                puppet.Buffer.Add(s, CoopRuntime.FrameTime);
            }
        }

        /// <summary>Spawns, respawns and positions puppets. Call once per frame on the game thread while in the world.</summary>
        public void Update(double now)
        {
            foreach (var puppet in _puppets.Values)
            {
                if (!puppet.Buffer.TrySample(now, out var state, DuelPlay.Active)) continue;
                if (!IsAlive(puppet) && !Spawn(puppet, state)) continue;
                Apply(puppet, state);

                if (now - puppet.LastLog >= LogIntervalSeconds)
                {
                    puppet.LastLog = now;
                    CoopRuntime.Log.Event("puppet_state_applied", new { id = puppet.Id, x = state.X, y = state.Y, anim = state.AnimName, seq = state.Sequence, windbacks = puppet.Windbacks });
                    puppet.Windbacks = 0;
                }
            }
        }

        /// <summary>The cut-down character update for a puppet: animation and cloth only, no input and no physics.</summary>
        public static void UpdateVisuals(Character c, float frameTime)
        {
            frameTime = MirrorManager.HitStop(c, frameTime);
            c.anim.Update(frameTime, true);
            // CharAnim.SetAnimation clears this even on a purely visual change of pose.
            c.ethereal = true;
            var cloth = c.draw.charCloth;
            if (cloth == null) return;
            foreach (var strand in cloth)
            {
                strand.groundY = c.state == 0 ? c.loc.Y : 0f;
                strand.Update();
            }
        }

        private static bool IsAlive(Puppet p) =>
            p.Character != null && p.Character.exists && p.Character.playerIdx == p.Slot;

        private bool Spawn(Puppet puppet, PlayerState s)
        {
            var wasLost = puppet.Character != null;
            var player = PlayerMgr.player[puppet.Slot];
            ResetPlayer.Invoke(player, null);
            ResetInventory.Invoke(player.playerInv, null);
            player.Deactivate();
            player.skinIdx = 2;
            player.skinClass = 1;
            player.hair = 3;
            player.hairColor = 0;
            player.eyeColor = 2;
            player.name = puppet.Name;

            // Character.Init reads the player's character through charIdx (PlayerStats.GetHP) before AddCharacter returns.
            // A slot never used before still holds 0 and silently hits another character; one we despawned holds -1 and
            // throws. Point it at the character about to be filled, chosen the way AddCharacter chooses.
            var next = NextFreeCharacter();
            if (next < 0)
            {
                CoopRuntime.Log.Event("puppet_spawn_failed", new { id = puppet.Id, reason = "no character slot" });
                return false;
            }
            player.charIdx = next;

            var idx = (int)AddCharacter.Invoke(null, new object[] { "hero", new Vector2(s.X, s.Y), (int)s.Face, puppet.Slot, 0 });
            if (idx != next)
            {
                CoopRuntime.Log.Event("puppet_spawn_failed", new { id = puppet.Id, reason = "unexpected character slot", expected = next, got = idx });
                if (idx >= 0) CharMgr.character[idx].exists = false;
                player.charIdx = -1;
                return false;
            }

            var c = CharMgr.character[idx];
            SetPlayerIdx.Invoke(c, new object[] { puppet.Slot });
            ResetEquipment(c);
            player.playerInv.RefreshEquipped();
            c.ethereal = true;
            puppet.Character = c;
            puppet.AnimName = null;
            CoopRuntime.Log.Event(wasLost ? "puppet_lost" : "puppet_spawned", new { id = puppet.Id, slot = puppet.Slot, charIdx = idx, x = s.X, y = s.Y });
            puppet.AppliedLook = null;
            puppet.AppliedLookVersion = 0;
            ApplyLook(puppet);
            return true;
        }

        /// <summary>Mirrors CharMgr.AddCharacter's choice: the first character that is not the main one and does not exist.</summary>
        private static int NextFreeCharacter()
        {
            var main = ProjectTower.gamestate.GameStateManager.GetMainCharacter();
            for (var i = 0; i < CharMgr.character.Length; i++)
            {
                if ((main == null || i != main.ID) && !CharMgr.character[i].exists) return i;
            }
            return -1;
        }

        /// <summary>
        /// Character.Init leaves CharEquipment as the slot's previous user had it. Clear everything that is drawn, and the
        /// torch field, which holds an inventory index: a stale one would make the shield draw read an empty inventory.
        /// </summary>
        public static void ResetEquipment(Character c)
        {
            var e = c.equipment;
            e.helm.Reset();
            e.armor.Reset();
            e.gloves.Reset();
            e.boots.Reset();
            for (var l = 0; l < e.loadout.GetLength(0); l++)
            {
                for (var s = 0; s < e.loadout.GetLength(1); s++) e.loadout[l, s].Reset();
            }
            for (var i = 0; i < e.consumable.Length; i++) e.consumable[i].Reset();
            for (var i = 0; i < e.incantation.Length; i++) e.incantation[i].Reset();
            for (var i = 0; i < e.ring.Length; i++) e.ring[i].Reset();
            e.twoHanded = new bool[2];
            e.loadoutIdx = 0;
            e.selConsumable = 0;
            e.selIncantation = 0;
            e.selectedUseRow = 0;
            e.usePickerConsumableInvIdx = -1;
            c.update.offhandTorchCatalogIdx = -1;
            c.draw.consumableIdx = -1;
            c.draw.weaponGore = 0f;
            c.draw.weaponElem = 0f;
        }

        private void ApplyLook(Puppet puppet)
        {
            if (!_looks.TryGetValue(puppet.Id, out var look) || look.Version <= puppet.AppliedLookVersion) return;
            var c = puppet.Character;
            var player = PlayerMgr.player[puppet.Slot];
            var e = c.equipment;
            var a = look.Appearance;

            // CharDraw copies these from the Player on every draw, so the Player slot is what counts.
            player.skinIdx = e.skinIdx = a[0];
            player.skinClass = e.skinClass = a[1];
            player.hair = e.hair = a[2];
            player.hairColor = e.hairColor = a[3];
            player.beard = e.beard = a[4];
            player.beardColor = e.beardColor = a[5];
            player.eyeColor = e.eyeColor = a[6];

            SetLoot(ref e.helm, 2, look.Armor[0]);
            SetLoot(ref e.armor, 2, look.Armor[1]);
            SetLoot(ref e.gloves, 2, look.Armor[2]);
            SetLoot(ref e.boots, 2, look.Armor[3]);
            for (var l = 0; l < 2; l++)
            {
                for (var s = 0; s < 3; s++) SetLoot(ref e.loadout[l, s], look.LoadoutCategory[l * 3 + s], look.LoadoutIdx[l * 3 + s]);
            }

            e.loadoutIdx = look.ActiveLoadout > 1 ? 0 : look.ActiveLoadout;
            e.twoHanded = new[] { look.TwoHanded[0], look.TwoHanded[1] };
            e.selectedUseRow = look.SelectedUseRow > 1 ? 0 : look.SelectedUseRow;
            e.selConsumable = 0;
            SetLoot(ref e.consumable[0], 4, look.HeldConsumable);
            c.update.offhandTorchCatalogIdx = -1;
            c.draw.updateCape = true;
            e.active = true;

            var changed = !look.SameLookAs(puppet.AppliedLook);
            puppet.AppliedLook = look;
            puppet.AppliedLookVersion = look.Version;
            if (changed)
            {
                CoopRuntime.Log.Event("look_applied", new
                {
                    id = puppet.Id,
                    version = look.Version,
                    appearance = look.Appearance,
                    armor = look.Armor,
                    loadout = look.LoadoutIdx,
                    categories = look.LoadoutCategory,
                    active = look.ActiveLoadout,
                    twoHanded = look.TwoHanded,
                });
            }
        }

        /// <summary>Writes a catalog index without an inventory entry; anything outside the catalog becomes empty.</summary>
        private static void SetLoot(ref CharEquipment.EquippedLoot loot, int category, int catalogIdx)
        {
            loot.Reset();
            if (category < 0 || catalogIdx < 0 || LootCatalog.category == null || category >= LootCatalog.category.Length) return;
            // Off-hand weapons sit in a shield slot with 128 added and live in the weapon category.
            var realCategory = catalogIdx >= 128 ? 0 : category;
            var realIdx = catalogIdx >= 128 ? catalogIdx - 128 : catalogIdx;
            var loot0 = LootCatalog.category[realCategory]?.loot;
            if (loot0 == null || realIdx >= loot0.Length) return;
            loot.category = category;
            loot.catalogIdx = catalogIdx;
            loot.invIdx = -1;
        }

        /// <summary>
        /// Where a reported state is on this machine. A player on a moving platform (a lift, a boat) stands on this
        /// machine's platform, which may be elsewhere in its run than the owner's; at the owner's world position the
        /// puppet would float or sink beside it. Only while the two copies of the platform roughly agree: a boat that
        /// sailed off on one machine only must not carry the puppet away from where its owner really is.
        /// </summary>
        private static Vector2 PlaceHere(PlayerState s, out int platform)
        {
            platform = -1;
            var world = new Vector2(s.X, s.Y);
            var platforms = ProjectTower.map.MapMgr.entityMgr;
            if (s.Platform > -1 && platforms != null && s.Platform < platforms.platformCount && platforms.platform[s.Platform] != null)
            {
                var onLocal = platforms.platform[s.Platform].segLoc + new Vector2(s.RelX, s.RelY);
                if (Vector2.Distance(onLocal, world) < PlatformAgreePx)
                {
                    platform = s.Platform;
                    return onLocal;
                }
            }
            return world;
        }

        internal bool TryDuelSample(byte id, double now, out uint sequence, out ushort heldMs)
        {
            sequence = 0;
            heldMs = 0;
            if (!_puppets.TryGetValue(id, out var p) || p.LastApplied == null) return false;
            sequence = p.LastApplied.Sequence;
            var seconds = p.Buffer.HeldSeconds(sequence, now);
            if (seconds > 0.25) return false;
            heldMs = (ushort)(seconds * 1000);
            return true;
        }

        private static void Apply(Puppet puppet, PlayerState s)
        {
            var c = puppet.Character;
            puppet.LastApplied = s;
            c.loc = PlaceHere(s, out _);
            c.traj = new Vector2(s.VelX, s.VelY);
            // Do not put confirmed HP, attacks and hit reactions through movement smoothing.
            // Retain the last such pose until the normal timeline catches up after a duel.
            if (DuelPlay.Active) puppet.FastPose = puppet.Buffer.Latest;
            if (puppet.FastPose != null && puppet.FastPose.Sequence > s.Sequence) s = puppet.FastPose;
            else puppet.FastPose = null;
            c.face = s.Face;
            c.state = s.State;
            if (CoopRuntime.Options?.SmokeInput == true && c.hp > s.Hp) SmokeDuel.Applied(puppet.Id);
            c.hp = s.Hp;

            // The animation runs on its own here and only follows the owner's when it changes or falls well behind: snapshots
            // arrive unevenly, and setting the pose from each one every frame pulls it back and forth, which looks like
            // twitching. The same rule as for mirrors.
            var shownAnim = c.anim.animName;
            var shownKey = c.anim.key;
            var shownFrame = c.anim.frame;
            // Smoke: how the puppet's pose stands to its owner's in "washed ashore" (prologue.ps1 -Scenario apart).
            if (CoopRuntime.Options.SmokeInput && s.AnimName == "ashore" && shownAnim == s.AnimName && s.Sequence % 10 == 0) CoopRuntime.Log.Event("puppet_pose", new { id = puppet.Id, owner = s.AnimKey, puppet = shownKey });
            if (c.anim.animName != s.AnimName && c.anim.CheckAnim(s.AnimName) >= 0)
            {
                c.anim.SetAnimation(s.AnimName, true, false);
                puppet.AnimName = s.AnimName;
                if (s.AnimKey > KeysIntoAnimationToJoinMidway)
                {
                    c.anim.key = s.AnimKey;
                    c.anim.frame = s.AnimFrame;
                }
            }
            else if (c.anim.animName == s.AnimName && (SaltCoop.Core.World.PrologueRules.PoseIsTheOwners(s.AnimName) || s.AnimKey > c.anim.key + KeysAheadBeforeSkipping))
            {
                c.anim.key = s.AnimKey;
                c.anim.frame = s.AnimFrame;
            }
            c.ethereal = true;
            if (c.anim.animName == shownAnim && !SaltCoop.Core.World.PrologueRules.PoseIsTheOwners(shownAnim) && (c.anim.key < shownKey || (c.anim.key == shownKey && c.anim.frame < shownFrame - 0.001f))) puppet.Windbacks++;
        }

        private const float PlatformAgreePx = 300f;
        private const int KeysAheadBeforeSkipping = 6;
        private const int KeysIntoAnimationToJoinMidway = 6;

        private void Despawn(Puppet puppet)
        {
            if (puppet.Character != null && IsAlive(puppet))
            {
                puppet.Character.playerIdx = -1;
                puppet.Character.exists = false;
            }
            PlayerMgr.player[puppet.Slot].charIdx = -1;
        }
    }
}
