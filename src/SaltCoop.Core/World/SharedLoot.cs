using System.Collections.Generic;

namespace SaltCoop.Core.World
{
    /// <summary>
    /// Who gets what when a monster dies or a fixed item is taken (design 5.6). Every machine settles deaths for its own
    /// player only. Everyone online gets a death's salt and gold, wherever they are; a player near the death settles it in
    /// full as the game does (gold to pick up, a roll for the random drops), a player far away is just given salt and gold.
    /// </summary>
    public static class SharedLoot
    {
        /// <summary>
        /// Near means inside the player's active area, the 3x3 block of cells the host keeps alive around each player and
        /// tells each guest about (design 5.5).
        /// </summary>
        public static bool InShareRange(float monsterX, float monsterY, float playerX, float playerY) =>
            ActiveArea.IsNear(ActiveArea.CellOf(monsterX, monsterY), new[] { ActiveArea.CellOf(playerX, playerY) });

        /// <summary>
        /// An item an NPC hands over in a dialog is shared like a fixed item, under its dialog line. A creed icon is not:
        /// taking one is joining that creed, which each player chooses alone. Null when not shared.
        /// </summary>
        public static string NpcGiftKey(int dialog, int node, string item) =>
            string.IsNullOrEmpty(item) || item.StartsWith("icon_") ? null : "npc:" + dialog + ":" + node + ":" + item;

        /// <summary>The prefix of NpcGiftKey: such a key is not a world flag and opens nothing on the map.</summary>
        public const string NpcGiftPrefix = "npc:";

        /// <summary>A beaten boss's drops are shared under "boss:" and its flag; like an NPC's gift, not a map item.</summary>
        public static string BossDropKey(string bossFlag) => string.IsNullOrEmpty(bossFlag) ? null : "boss:" + bossFlag;

        /// <summary>Whether a shared key is a map item's flag (a chest, a sack, a named enemy), which opens something here.</summary>
        public static bool IsMapItem(string key) => key != null && !key.StartsWith(NpcGiftPrefix) && !key.StartsWith("boss:");

        /// <summary>The host plays alone exactly as the game does; distance only counts while a guest is online.</summary>
        public static bool HostIsNear(bool guestsOnline, float monsterX, float monsterY, float hostX, float hostY) =>
            !guestsOnline || InShareRange(monsterX, monsterY, hostX, hostY);
    }

    /// <summary>
    /// The game settles one death in two calls: the salt (AddBeastKill) and the gold and drops (TryDropOnDeath), up to half a
    /// second apart and in either order. Whatever the first call decides about a body, the second gets the same answer, so
    /// a player crossing a cell edge in between is not paid twice or left without the gold.
    /// </summary>
    public sealed class DeathDecisions
    {
        /// <summary>How long a first answer waits for its second call; far longer than the half second between them.</summary>
        public const double KeepSeconds = 10;

        private readonly Dictionary<object, (bool answer, double at)> _first = new Dictionary<object, (bool, double)>();

        public bool Decide(object body, double now, System.Func<bool> decide)
        {
            if (_first.TryGetValue(body, out var first))
            {
                _first.Remove(body);
                if (now - first.at <= KeepSeconds) return first.answer;
            }
            var answer = decide();
            _first[body] = (answer, now);
            return answer;
        }
    }

    /// <summary>
    /// The fixed items taken during one session, by flag. The first machine to take one tells the others, who get the same
    /// items once; a machine that took it itself is never given it again.
    /// </summary>
    public sealed class PickupLedger
    {
        private readonly HashSet<string> _takenHere = new HashSet<string>();
        private readonly HashSet<string> _granted = new HashSet<string>();

        /// <summary>
        /// The local player took a flagged item. True when the take is to be shared. A player who had picked it up before
        /// got a salt pouch instead, which is nobody else's business; the game's own "#mhp#"/"#chp#" are not map items.
        /// </summary>
        public bool OnLocalTake(string flag, bool alreadyPickedUp)
        {
            if (string.IsNullOrEmpty(flag) || flag == "#mhp#" || flag == "#chp#" || alreadyPickedUp) return false;
            return _takenHere.Add(flag) && !_granted.Contains(flag);
        }

        /// <summary>Someone else took a flagged item. True when this machine is to be given the same items.</summary>
        public bool OnRemoteTake(string flag)
        {
            if (string.IsNullOrEmpty(flag) || _takenHere.Contains(flag)) return false;
            return _granted.Add(flag);
        }

        /// <summary>
        /// Test builds: flags the test console took back (an item's flag, or its "_pkp" twin) count as never taken, so the
        /// item can be taken and shared again.
        /// </summary>
        public void Forget(IEnumerable<string> flags)
        {
            const string pickedUp = "_pkp";
            foreach (var f in flags)
            {
                if (string.IsNullOrEmpty(f)) continue;
                var flag = f.EndsWith(pickedUp) ? f.Substring(0, f.Length - pickedUp.Length) : f;
                _takenHere.Remove(flag);
                _granted.Remove(flag);
            }
        }

        /// <summary>This session already settled the flag here: taken by the local player, or given to them.</summary>
        public bool Knows(string flag) => !string.IsNullOrEmpty(flag) && (_takenHere.Contains(flag) || _granted.Contains(flag));
    }

    /// <summary>
    /// A guest's mirror settles its death once the host has the monster dead: its salt once, and its drops once when the
    /// body goes, whatever takes it away. A kill shown ahead of the host and then undone is never confirmed.
    /// </summary>
    public sealed class DeathOutcomes
    {
        private bool _confirmed, _saltTaken, _dropsTaken;

        public void Confirm() => _confirmed = true;

        public bool TakeSalt()
        {
            if (!_confirmed || _saltTaken) return false;
            _saltTaken = true;
            return true;
        }

        public bool TakeDrops()
        {
            if (!_confirmed || _dropsTaken) return false;
            _dropsTaken = true;
            return true;
        }
    }
}
