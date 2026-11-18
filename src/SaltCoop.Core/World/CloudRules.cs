namespace SaltCoop.Core.World
{
    /// <summary>
    /// What the game sends to Steam for everyone (roadmap, phase 7). It writes four leaderboards that other players'
    /// games read: how a player died (shown to others as a ghost), bottle messages, each boss's fall, and the creed of
    /// each sanctuary; and it adds to Steam's counts of deaths and of wins and losses against each boss, from which
    /// every player's game shows how hard a boss is. A session is not the game those numbers are about (several
    /// players, a tougher boss, another player's world), so nothing of it is sent; nor is anything from the test
    /// profiles. What a player reads from Steam, and the player's own achievements, are left as they are.
    /// </summary>
    public static class CloudRules
    {
        // The game's states of "finding a leaderboard in order to write it" (LeaderState).
        private const int ReplayToWrite = 1, MessageToWrite = 5, BossToWrite = 9, SanctuaryToWrite = 13;

        public static bool IsUpload(int leaderState) =>
            leaderState == ReplayToWrite || leaderState == MessageToWrite || leaderState == BossToWrite || leaderState == SanctuaryToWrite;

        public static bool MayUpload(bool inSession, bool testTools) => !inSession && !testTools;
    }
}
