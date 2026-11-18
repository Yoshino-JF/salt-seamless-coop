namespace SaltCoop.Core.World
{
    /// <summary>Whether a character slot still holds the monster the host was tracking there.</summary>
    public static class MonsterSlot
    {
        /// <summary>
        /// The same kind is not enough: a slot freed and refilled between two captures can hold a monster of the same kind
        /// from another map entity, which must get its own network id.
        /// </summary>
        /// <param name="trackedBoss">The tracked monster was a boss.</param>
        /// <param name="boss">The slot holds a boss now.</param>
        /// <remarks>
        /// A boss stays the same monster while it stays a boss in its slot, whatever its kind or map number: bosses change
        /// form in place (the ruined knight becomes its flying axe and back) and arenas renumber theirs (the ghosts beside it).
        /// </remarks>
        public static bool IsSameMonster(int trackedMonsterIdx, int trackedMapIdx, int monsterIdx, int mapIdx, bool trackedBoss = false, bool boss = false) =>
            (trackedBoss && boss) || (monsterIdx == trackedMonsterIdx && mapIdx == trackedMapIdx);
    }
}
