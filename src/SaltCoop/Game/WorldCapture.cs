using System.Linq;
using ProjectTower.gamestate;
using ProjectTower.player;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>Host: the parts of its own Player that make up the world, for a joining guest.</summary>
    internal static class WorldCapture
    {
        public static WorldSnapshot Snapshot()
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null)
            {
                // A guest welcomed now gets no world, and asks again (ClientSession.AsksForWorld).
                CoopRuntime.Log.Event("world_snapshot_none");
                return null;
            }
            var snapshot = From(p);
            CoopRuntime.Log.Event("world_snapshot_sent", new
            {
                flags = snapshot.Flags.Length,
                bytes = PacketCodec.Encode(snapshot).Length,
                enhanced = snapshot.Enhanced,
                randomized = snapshot.Randomized,
            });
            return snapshot;
        }

        /// <summary>The world part of a Player: world flags only, every sanctuary, respawn point, playthrough, NPC standing.</summary>
        public static WorldSnapshot From(Player p) => new WorldSnapshot(
            p.isEnhanced,
            p.IsRandomized(),
            p.playthroughNumber,
            WorldFlagRules.WorldPart(p.flags),
            Sanctuaries(p),
            p.respawnLoc.X, p.respawnLoc.Y,
            p.sanctuaryRespawnLoc.X, p.sanctuaryRespawnLoc.Y,
            p.lastSanctuaryIdx,
            Enumerable.Range(0, WorldSnapshot.NpcCount).Select(i => i < p.npcStanding.Length ? p.npcStanding[i] : 0).ToArray());

        public static SanctuaryState[] Sanctuaries(Player p) =>
            Enumerable.Range(0, WorldSnapshot.SanctuaryCount).Select(i => Sanctuary(p, i)).ToArray();

        public static SanctuaryState Sanctuary(Player p, int i) => new SanctuaryState((byte)i, p.sanctuaryCreed[i],
            p.sanctuaryVisitCount[i], Enumerable.Range(0, SanctuaryState.PilgrimCount).Select(k => p.sanctuaryPilgrim[i, k]).ToArray());
    }
}
