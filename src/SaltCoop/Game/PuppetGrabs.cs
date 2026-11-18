using System.Collections.Generic;
using System.Linq;
using ProjectTower.character;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// Host: a guest held by a monster (recon C1; see GrabSignal). The grab is judged on the guest's machine. While it
    /// lasts the host's monster holds the guest's puppet, in the animation the guest's mirror holds with, as the game
    /// links a monster and the player it grabbed: it does nothing else meanwhile, and the other guests see the hold too
    /// (MonsterCapture reports a monster holding a player). The link ends when the guest says so, when the monster's own
    /// animation lets go, or after a few seconds at the latest.
    /// </summary>
    internal static class PuppetGrabs
    {
        // A guest frees itself after six seconds at most (MirrorManager); a hold the host never hears the end of goes then.
        private const double HoldLimitSeconds = 8;

        private sealed class Hold
        {
            public ushort NetId;
            public Character Monster, Puppet;
            public double Since;
        }

        private static readonly Dictionary<byte, Hold> Holds = new Dictionary<byte, Hold>();
        // When each guest last started a hold.
        private static readonly Dictionary<byte, double> Started = new Dictionary<byte, double>();

        /// <summary>A sequence from a guest: true when it was a grab's start or end, which is taken here.</summary>
        public static bool OnSequence(SequenceFired q)
        {
            if (!GrabSignal.TryRead(q.Name, out var netId, out var anim, out var key, out var start)) return false;
            if (!CoopRuntime.IsHost) return true;
            if (!start)
            {
                End(q.FromPlayer, "released");
                return true;
            }
            End(q.FromPlayer, "grabbed again");
            Character monster = null, puppet = null;
            var known = CoopRuntime.Capture != null && CoopRuntime.Capture.TryGetCharacter(netId, out monster);
            if (CoopRuntime.Puppets != null)
                foreach (var (id, c) in CoopRuntime.Puppets.LiveCharactersById)
                    if (id == q.FromPlayer) puppet = c;
            // (The host's own monster may have taken hold of the puppet by itself already: some grabs are a script's doing.)
            if (!known || puppet == null || !monster.exists || monster.hp <= 0f || (monster.grabbedBy > -1 && monster.grabbedBy != puppet.ID))
            {
                CoopRuntime.Log.Event("puppet_grab_refused", new { netId, player = q.FromPlayer, known, puppet = puppet != null, holding = known ? monster.grabbedBy : -1 });
                return true;
            }
            var distance = (monster.loc - puppet.loc).Length();
            var sinceLast = Started.TryGetValue(q.FromPlayer, out var last) ? CoopRuntime.Now - last : double.MaxValue;
            if (!GrabSignal.MayStart(distance, sinceLast))
            {
                CoopRuntime.Log.Event("puppet_grab_refused", new { netId, player = q.FromPlayer, distance, sinceLast });
                return true;
            }
            Started[q.FromPlayer] = CoopRuntime.Now;
            // The game's names: the holder is "grabbed by" the one it holds, who is "grabbing" it.
            monster.grabbedBy = puppet.ID;
            puppet.grabbing = monster.ID;
            // As the game notes it when a grab starts: some monsters drop whoever they hold when this differs from where
            // the held one last stood by more than a fall's height, and a puppet's was never set.
            puppet.update.grabLastGroundedLoc = puppet.update.lastGroundedLoc;
            var shown = !string.IsNullOrEmpty(anim) && monster.anim.CheckAnim(anim) >= 0;
            if (shown)
            {
                // In the frame the guest's mirror holds with: the game lets go of a held player in a frame that shows none.
                if (monster.anim.animName != anim) monster.anim.SetAnimation(anim, true, false);
                var frames = ProjectTower.character.def.CharDefMgr.charDefList[MonsterEdit.monsters.MonsterCatalog.catalog[monster.monsterIdx].defIdx].animation[monster.anim.anim].keyFrame.Length;
                if (key < frames && key > monster.anim.key)
                {
                    monster.anim.key = key;
                    monster.anim.frame = 0f;
                }
            }
            Holds[q.FromPlayer] = new Hold { NetId = netId, Monster = monster, Puppet = puppet, Since = CoopRuntime.Now };
            CoopRuntime.Log.Event("puppet_grabbed", new { netId, player = q.FromPlayer, anim, key, shown });
            return true;
        }

        public static void Update(double now)
        {
            if (Holds.Count == 0) return;
            foreach (var player in Holds.Keys.ToList())
            {
                var h = Holds[player];
                if (!h.Monster.exists || !h.Puppet.exists) End(player, "gone");
                else if (h.Monster.grabbedBy != h.Puppet.ID) End(player, "let go");
                else if (now - h.Since > HoldLimitSeconds) End(player, "limit");
                // Kept the same all through: the fall those monsters would punish is the guest's own game's to judge.
                else h.Puppet.update.grabLastGroundedLoc = h.Puppet.update.lastGroundedLoc;
            }
        }

        public static void Reset()
        {
            foreach (var player in Holds.Keys.ToList()) End(player, "session");
            Started.Clear();
        }

        private static void End(byte player, string why)
        {
            if (!Holds.TryGetValue(player, out var h)) return;
            Holds.Remove(player);
            // Only links this code made and that still stand: the monster's own animation may have let go already.
            var linked = h.Monster.grabbedBy == h.Puppet.ID;
            if (linked) h.Monster.grabbedBy = -1;
            if (h.Puppet.grabbing == h.Monster.ID) h.Puppet.grabbing = -1;
            CoopRuntime.Log.Event("puppet_released", new { netId = h.NetId, player, why, seconds = CoopRuntime.Now - h.Since, anim = h.Monster.exists ? h.Monster.anim.animName : null });
        }
    }
}
