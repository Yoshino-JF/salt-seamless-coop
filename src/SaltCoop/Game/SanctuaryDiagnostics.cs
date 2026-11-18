using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.map;

namespace SaltCoop.Game
{
    /// <summary>
    /// What the sanctuary's own characters (merchants, the sellsword, guards) are doing on this machine. They are local on
    /// every machine and only let players walk through them while they idle (job 4), so a log shows why one blocks.
    /// </summary>
    internal static class SanctuaryDiagnostics
    {
        private const int IdleJob = 4;
        private const float NearPx = 300f;
        private const double SmokeIntervalSeconds = 1, PlayIntervalSeconds = 5;
        private static double _lastSmoke, _lastPlay;

        public static void Update(double now)
        {
            if (!WorldEntry.IsWorldReady) return;
            var smoke = CoopRuntime.Options.SmokeInput && now - _lastSmoke >= SmokeIntervalSeconds;
            var play = now - _lastPlay >= PlayIntervalSeconds;
            if (!smoke && !play) return;
            var main = GameStateManager.GetMainCharacter();
            if (main == null) return;
            if (smoke) _lastSmoke = now;

            for (var i = 0; i < CharMgr.maxChars; i++)
            {
                var c = CharMgr.character[i];
                if (!c.exists || c.sanctuaryIdx < 0 || c.playerIdx > -1) continue;
                var blocking = c.charAI.job != IdleJob && (c.loc - main.loc).Length() < NearPx;
                if (smoke) CoopRuntime.Log.Event("sanctuary_char", Describe(c, main));
                if (play && blocking)
                {
                    _lastPlay = now;
                    CoopRuntime.Log.Event("sanctuary_char_blocking", Describe(c, main));
                }
            }
        }

        private static object Describe(Character c, Character main)
        {
            var def = c.monsterIdx >= 0 && c.monsterIdx < MonsterCatalog.catalog.Length ? MonsterCatalog.catalog[c.monsterIdx] : null;
            var ai = c.charAI;
            var target = ai.targetIdx >= 0 && ai.targetIdx < CharMgr.character.Length ? CharMgr.character[ai.targetIdx] : null;
            var sanctuary = MapMgr.sanctuaryMgr?.sanctuaries[c.sanctuaryIdx];
            var slot = -1;
            if (sanctuary != null)
            {
                for (var n = 0; n < sanctuary.sanctuaryChar.Length; n++)
                {
                    if (sanctuary.sanctuaryChar[n].charIdx == c.ID) slot = n;
                }
            }
            return new
            {
                charIdx = c.ID,
                name = def?.name,
                ai = def?.ai ?? -1,
                sanctuary = c.sanctuaryIdx,
                slot,
                creed = sanctuary?.creed ?? -1,
                desecration = sanctuary?.desecrationFrame ?? 0f,
                job = ai.job,
                alert = ai.alertMode,
                alertFrame = ai.alertFrame,
                attackType = ai.attackType,
                target = ai.targetIdx,
                targetName = target == null ? null : target.playerIdx > -1 ? "player" + target.playerIdx : TargetName(target),
                targetMirror = target != null && CoopRuntime.Mirrors != null && CoopRuntime.Mirrors.IsMirror(target),
                aggrod = c.aggrod,
                team = c.team,
                anim = c.anim.animName,
                x = c.loc.X,
                y = c.loc.Y,
                layer = CharCols.GetLayer(c.loc + new Microsoft.Xna.Framework.Vector2(0f, -10f)),
                dist = (c.loc - main.loc).Length()
            };
        }

        private static string TargetName(Character c) =>
            c.monsterIdx >= 0 && c.monsterIdx < MonsterCatalog.catalog.Length ? MonsterCatalog.catalog[c.monsterIdx].name : "?";
    }
}
