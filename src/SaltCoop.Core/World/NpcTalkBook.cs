using System.Collections.Generic;

namespace SaltCoop.Core.World
{
    /// <summary>
    /// Who is talking with which story NPC (by the index of its dialog). An NPC talks with one player at a time: two
    /// going down different branches of one dialog at once each got both rewards, and could leave the quest in a state
    /// the game never has (2026-11-14, decision N2). A player holds one NPC at most.
    /// </summary>
    public sealed class NpcTalkBook
    {
        private readonly Dictionary<byte, short> _talks = new Dictionary<byte, short>();

        /// <summary>True when the NPC is free or already this player's; the player's earlier one is let go.</summary>
        public bool TryTake(byte player, short dialog)
        {
            var holder = HolderOf(dialog);
            if (holder != null && holder.Value != player) return false;
            _talks[player] = dialog;
            return true;
        }

        public void Release(byte player) => _talks.Remove(player);

        public byte? HolderOf(short dialog)
        {
            foreach (var t in _talks)
            {
                if (t.Value == dialog) return t.Key;
            }
            return null;
        }

        public short? HeldBy(byte player) => _talks.TryGetValue(player, out var dialog) ? dialog : (short?)null;

        /// <summary>Every talk going on: who, with which NPC.</summary>
        public IEnumerable<KeyValuePair<byte, short>> All => _talks;

        public void Clear() => _talks.Clear();
    }
}
