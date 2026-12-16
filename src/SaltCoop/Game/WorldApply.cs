using System.Collections.Generic;
using System.Linq;
using MapEdit.map.sequence;
using LootEdit.loot;
using Microsoft.Xna.Framework;
using ProjectTower.gamestate;
using ProjectTower.map.pickups;
using ProjectTower.player;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>Puts the host's world on the guest's running Player and map.</summary>
    internal static class WorldApply
    {
        private static bool _entryPending;
        private static readonly HashSet<string> SetOnAtLoad = new HashSet<string>();

        /// <summary>
        /// Whether a map sequence (door, gate) stands open or is opening. Loading a save snaps open sequences into place with
        /// SetToOn, which leaves playState at 0 (closed), so those are remembered separately.
        /// </summary>
        public static bool IsSequenceOn(Sequence q) =>
            q.playState == SequenceOpen || q.playState == SequenceOpening || (q.playState == SequenceClosed && SetOnAtLoad.Contains(q.name));

        public static void NoteSetOn(Sequence q, bool on)
        {
            if (q?.name == null) return;
            if (on) SetOnAtLoad.Add(q.name);
            else SetOnAtLoad.Remove(q.name);
        }

        /// <summary>The map is read again from its files: every sequence starts closed.</summary>
        public static void ForgetSequences() => SetOnAtLoad.Clear();

        private const int SequenceClosed = 0, SequenceOpen = 1, SequenceOpening = 2;

        /// <summary>
        /// Called right after the game copied the guest's save into the running Player and before it builds the map: the
        /// world fields become the host's, so the game's own load opens the host's world. The guest's own dropped salt
        /// and salt statue sit at positions in its own world, so they are cleared here (they stay in its save).
        /// </summary>
        public static void ApplySnapshot(Player p, WorldSnapshot s)
        {
            var characterFlags = WorldFlagRules.CharacterPart(p.flags);
            p.flags.Clear();
            p.flags.AddRange(characterFlags);
            p.flags.AddRange(s.Flags);

            for (var i = 0; i < WorldSnapshot.SanctuaryCount && i < p.sanctuaryCreed.Length; i++)
            {
                var sanctuary = s.Sanctuaries[i];
                p.sanctuaryCreed[i] = sanctuary.Creed;
                p.sanctuaryVisitCount[i] = sanctuary.VisitCount;
                for (var k = 0; k < SanctuaryState.PilgrimCount; k++) p.sanctuaryPilgrim[i, k] = sanctuary.Pilgrim[k];
            }
            for (var i = 0; i < WorldSnapshot.NpcCount && i < p.npcStanding.Length; i++) p.npcStanding[i] = s.NpcStanding[i];
            p.respawnLoc = new Vector2(s.RespawnX, s.RespawnY);
            p.sanctuaryRespawnLoc = new Vector2(s.SanctuaryRespawnX, s.SanctuaryRespawnY);
            p.lastSanctuaryIdx = s.LastSanctuaryIdx;
            p.playthroughNumber = s.Playthrough;

            p.saltTiedUp = 0;
            p.saltOwnerVec = Vector2.Zero;
            p.statue.exists = false;
            p.statue.salt = 0;
            p.needsSaltStatue = false;
            p.saltStatueVec = Vector2.Zero;
            SaltStatueMgr.needsSaltStatue = false;
            _entryPending = true;
        }

        /// <summary>Key items and rune items in a player's inventory, for checking that loading granted nothing.</summary>
        public static (string[] keys, string[] runes) KeysAndRunes(Player p)
        {
            var inv = p.playerInv.inventory.Where(l => l != null).ToArray();
            var keys = inv.Where(l => l.category == 6).Select(l => l.name).OrderBy(n => n).ToArray();
            var runes = inv.Where(l => l.category == 3 && LootCatalog.category[3].loot[l.catalogIdx].type == 2)
                .Select(l => l.name).OrderBy(n => n).ToArray();
            return (keys, runes);
        }

        /// <summary>
        /// Once a guest has entered the host's world, move it next to the host (design 5.1). A smoke run that places the
        /// guest at a fixed point keeps that point.
        /// </summary>
        public static void UpdateEntry()
        {
            if (!_entryPending || !HomeWorld.Active || CoopRuntime.Options.SmokeTeleport != null) return;
            var main = GameStateManager.GetMainCharacter();
            if (main == null || CoopRuntime.Puppets == null) return;
            foreach (var (id, host) in CoopRuntime.Puppets.LiveCharactersById)
            {
                if (id != 0) continue;
                // Where the host said it is, not where its puppet is drawn (PuppetManager.TryRealPlace).
                if (!CoopRuntime.Puppets.TryRealPlace(0, out var place) || place.state.Hp <= 0f) return;
                TeammateTravel.MoveToTeammate(main, place);
                _entryPending = false;
                CoopRuntime.Log.Event("joined_host", new { x = main.loc.X, y = main.loc.Y, hostX = host.loc.X, hostY = host.loc.Y });
                return;
            }
        }
    }
}
