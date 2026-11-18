using Microsoft.Xna.Framework;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.player;
using SaltCoop.Core;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// The ending is the host's (design 5.1, recon M4/M5; see EndingRules). A guest's game never starts one: its fall past
    /// the edge is undone, and the game's credits, which strip the character and write that to its save, never run for
    /// it. When the host's ending starts the guests are told: they see its words and hear its music with the host. When
    /// the host's credits begin the guests are let go as when the host leaves: they save, go back to their titles and
    /// look for the room again, which opens once the host has started the world anew.
    /// </summary>
    internal static class Endings
    {
        private const string HostsEnding = "\u7ed3\u5c40\u7531\u623f\u4e3b\u51b3\u5b9a";
        private const string HostEnds = "\u623f\u4e3b\u8fce\u6765\u4e86\u7ed3\u5c40";
        public const string HostFinished = "\u623f\u4e3b\u901a\u5173\u4e86\uff0c\u5df2\u4fdd\u5b58\u5e76\u56de\u5230\u6807\u9898\uff1b\u623f\u4e3b\u5f00\u59cb\u65b0\u5468\u76ee\u540e\u4f1a\u81ea\u52a8\u52a0\u5165";

        private static bool _fromHost;

        /// <summary>A guest: the host's ending is playing here.</summary>
        public static bool Shared { get; private set; }

        private static bool IsLocal(Player p) => p != null && p.ID == GameStateManager.mainPlayerIdx;

        private static bool InSession => CoopRuntime.Options.Role != SessionRole.Solo;

        private static void Refuse(string what)
        {
            StatusOverlay.Notice(HostsEnding, 6);
            CoopRuntime.Log.Event("ending_refused", new { script = what });
        }

        /// <summary>Player.InitEndGame prefix: only the host's own player starts an ending; a guest's only when the host says so.</summary>
        public static bool InitPrefix(Player __instance)
        {
            if (!InSession) return true;
            if (!IsLocal(__instance)) return false;
            if (!CoopRuntime.InHostWorld || _fromHost) return true;
            Refuse("init");
            return false;
        }

        /// <summary>Player.InitEndGame postfix: the host tells the guests which ending began.</summary>
        public static void InitPostfix(Player __instance, bool good)
        {
            if (!CoopRuntime.IsHost || !IsLocal(__instance) || GameStateManager.endGameMusicFrame <= 0f) return;
            CoopRuntime.SendSequence(EndingRules.NameOf(good));
            CoopRuntime.Log.Event("ending_started", new { good });
        }

        /// <summary>Player.InitNamelessEndGame prefix: the other way into an ending, the same rule.</summary>
        public static bool NamelessPrefix(Player __instance)
        {
            if (!InSession) return true;
            if (!IsLocal(__instance)) return false;
            if (!CoopRuntime.InHostWorld) return true;
            Refuse("nameless");
            return false;
        }

        /// <summary>Credits.Init prefix: a guest's character is never stripped for a new world, whatever led here.</summary>
        public static bool CreditsPrefix()
        {
            if (!CoopRuntime.InHostWorld) return true;
            CoopRuntime.Log.Event("ending_refused", new { script = "credits" });
            return false;
        }

        /// <summary>
        /// Player.IsEndGameCharacter prefix: the game starts the good ending for whoever falls past the edge. A guest who
        /// does is put back where it last stood, or beside the host.
        /// </summary>
        public static bool EndCharacterPrefix(Player __instance, Character c, ref bool __result)
        {
            if (!CoopRuntime.InHostWorld || !IsLocal(__instance) || c == null) return true;
            __result = false;
            if (EndingRules.PastTheEdge(c.loc.Y)) PutBack(__instance, c);
            return false;
        }

        private static void PutBack(Player p, Character c)
        {
            var from = c.loc;
            var to = c.update.lastSafeGroundedLoc;
            var how = "ground";
            if (to == Vector2.Zero || EndingRules.PastTheEdge(to.Y))
            {
                how = "respawn";
                to = p.respawnLoc;
                if (CoopRuntime.Puppets != null)
                    foreach (var (id, _, x, y, _) in CoopRuntime.Puppets.Teammates)
                        if (id == 0 && !EndingRules.PastTheEdge(y)) { to = new Vector2(x, y); how = "host"; }
            }
            c.loc = to;
            c.traj = Vector2.Zero;
            StatusOverlay.Notice(HostsEnding, 6);
            CoopRuntime.Log.Event("ending_put_back", new { how, fromX = from.X, fromY = from.Y, x = to.X, y = to.Y });
        }

        /// <summary>A guest hears a sequence from the host: true when it was the host's ending, which is played here.</summary>
        public static bool OnSequence(SequenceFired q)
        {
            if (!EndingRules.TryRead(q.Name, q.FromPlayer, out var good)) return false;
            var p = GameStateManager.GetMainPlayer();
            if (!CoopRuntime.InHostWorld || !WorldEntry.IsWorldReady || p == null) return true;
            _fromHost = true;
            try
            {
                p.InitEndGame(good);
            }
            finally
            {
                _fromHost = false;
            }
            Shared = true;
            StatusOverlay.Notice(HostEnds, 6);
            CoopRuntime.Log.Event("ending_shared", new { good });
            return true;
        }

        public static void Update()
        {
            if (!Shared) return;
            if (!CoopRuntime.InHostWorld || !WorldEntry.IsWorldReady)
            {
                Shared = false;
                return;
            }
            // The host's credits never came (it would have let this guest go): the ending's dark picture is taken away.
            if (GameStateManager.endGameMusicFrame < EndingRules.GuestGivesUpAtSeconds) return;
            GameStateManager.endGameMusicFrame = 0f;
            Shared = false;
            CoopRuntime.Log.Event("ending_given_up");
        }
    }
}
