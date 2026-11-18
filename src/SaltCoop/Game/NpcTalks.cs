using System.Linq;
using System.Reflection;
using DialogEdit.dialog;
using HarmonyLib;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.player;
using ProjectTower.player.dialog;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// Story NPCs in a session (2026-11-14, decisions N2 and N3). NPCs are each machine's own, and their dialogs write
    /// the world's flags: so an NPC talks with one player at a time (the host keeps the book; a guest asks as it opens
    /// its dialog, and has it closed if another was first), and a guest cannot take the bad ending at the scarecrow.
    /// The keepers of a sanctuary (merchants, the guide) are not story NPCs: everyone may deal with them at once.
    /// </summary>
    internal static class NpcTalks
    {
        private const double IdleSeconds = 0.5;
        private static readonly MethodInfo GetDialogIdx = AccessTools.Method(typeof(DialogMgr), "GetNPCDialogIdx", new[] { typeof(Character) });

        // Guest: what the host has said of the others' talks.
        private static readonly NpcTalkBook Seen = new NpcTalkBook();
        private static short _mine = -1;
        private static double _idleFrom = -1;

        /// <summary>The index of a story NPC's dialog, or -1 (not an NPC, a sanctuary's keeper, no dialog).</summary>
        public static int DialogOf(Character c)
        {
            if (c == null || c.npcIdx < 0 || c.sanctuaryIdx >= 0) return -1;
            return (int)GetDialogIdx.Invoke(null, new object[] { c });
        }

        /// <summary>NPCDialogCatalog.Activate prefix: the Use key at an NPC.</summary>
        public static bool ActivatePrefix(Player p, int npcIdx)
        {
            if (!Applies(p) || npcIdx < 0 || npcIdx >= CharMgr.character.Length) return true;
            var d = DialogOf(CharMgr.character[npcIdx]);
            if (d < 0 || d > short.MaxValue) return true;
            var dialog = (short)d;
            if (_mine == dialog) return true;

            byte? holder = null;
            if (CoopRuntime.IsHost)
            {
                if (!CoopRuntime.SetHostTalk(dialog)) holder = CoopRuntime.HostTalkHolder(dialog);
            }
            else
            {
                holder = Seen.HolderOf(dialog);
                if (holder == null) CoopRuntime.SendNpcTalk(dialog);
            }
            if (holder != null)
            {
                StatusOverlay.Notice(Busy);
                CoopRuntime.Log.Event("npc_talk_refused", new { dialog, holder = holder.Value });
                return false;
            }
            _mine = dialog;
            _idleFrom = -1;
            CoopRuntime.Log.Event("npc_talk_started", new { dialog });
            return true;
        }

        private const string Busy = "\u961f\u53cb\u6b63\u5728\u548c\u4ed6\u8bf4\u8bdd";
        private const string HostsEnding = "\u7ed3\u5c40\u7531\u623f\u4e3b\u51b3\u5b9a";

        /// <summary>NPCStore.DoStore prefix: a dialog's script. The ending is the host's to take (design 5.1).</summary>
        public static bool StorePrefix(Player p, string[] store)
        {
            if (!CoopRuntime.InHostWorld || p == null || p.ID != GameStateManager.mainPlayerIdx || store == null) return true;
            if (!store.Any(s => s != null && s.Trim() == "takehelm")) return true;
            NPCDialogCatalog.KillDialog(p);
            StatusOverlay.Notice(HostsEnding, 6);
            CoopRuntime.Log.Event("ending_refused", new { script = "takehelm" });
            return false;
        }

        private const string StabbedAnim = "captainstabbed";
        private static readonly System.Collections.Generic.HashSet<short> Stabbed = new System.Collections.Generic.HashSet<short>();
        private static readonly System.Collections.Generic.Dictionary<short, double> Asked = new System.Collections.Generic.Dictionary<short, double>();
        private const double AskAgainSeconds = 5;

        /// <summary>
        /// Another session or another world (a new game, a new host): what fell in the last one is forgotten. Kept for
        /// the whole run, the captain of a second game in the same run never fell, and his talk began again for ever
        /// (review, 0.8.0).
        /// </summary>
        public static void ForgetStabbed()
        {
            Stabbed.Clear();
            Asked.Clear();
            _fallen = -1;
        }

        /// <summary>The dialog is one that ends in the stabbing (the game's own mark on its last line): only the captain's.</summary>
        private static bool EndsInStabbing(short dialog)
        {
            try
            {
                if (dialog < 0 || dialog >= DialogMgr.dialogList.Length) return false;
                foreach (var node in DialogMgr.dialogList[dialog].nodeList)
                {
                    if (node?.storeScript != null && node.storeScript.Length > 0 && node.storeScript[0] != null && node.storeScript[0].StartsWith(StabbedAnim)) return true;
                }
            }
            catch (System.Exception)
            {
            }
            return false;
        }

        private static Character NpcOfDialog(short dialog) =>
            CharMgr.character.FirstOrDefault(c => c != null && c.exists && DialogOf(c) == dialog);

        /// <summary>
        /// NPCStore.DoCaptainStabbing prefix (StabSignal). A guest's game makes no monsters, so the marauder that stabs
        /// the captain is the host's to make: the guest asks, and nothing is done here until the host says so.
        /// </summary>
        public static bool StabPrefix(Player p)
        {
            if (!Applies(p)) return true;
            var npcIdx = p.dialog.npcIdx;
            if (npcIdx < 0 || npcIdx >= CharMgr.character.Length) return false;
            var d = DialogOf(CharMgr.character[npcIdx]);
            if (d < 0 || d > short.MaxValue) return false;
            if (CoopRuntime.IsHost)
            {
                // The host's own talk: the session's way of the scene, the same on every machine (HostStab).
                HostStab(CharMgr.character[npcIdx], (short)d, 0);
                return false;
            }
            // Asked once; again when the host has not answered for some seconds (it may have refused: the talk was
            // not this guest's yet in its book).
            var now = CoopRuntime.Now;
            if (!Stabbed.Contains((short)d) && (!Asked.TryGetValue((short)d, out var at) || now - at > AskAgainSeconds))
            {
                Asked[(short)d] = now;
                CoopRuntime.SendSequence(StabSignal.NameOf((short)d));
                CoopRuntime.Log.Event("stab_asked", new { dialog = d });
            }
            return false;
        }

        /// <summary>NPCStore.DoCaptainStabbing postfix: the host's own talk ended in the stabbing; the guests' captains fall too.</summary>
        public static void StabPostfix(Player p)
        {
            if (!CoopRuntime.IsHost || !Applies(p)) return;
            var npcIdx = p.dialog.npcIdx;
            if (npcIdx < 0 || npcIdx >= CharMgr.character.Length) return;
            var npc = CharMgr.character[npcIdx];
            var d = DialogOf(npc);
            if (d < 0 || d > short.MaxValue || npc.grabbedBy < 0) return;
            // (For a guest's talk the NPC is pointed at only for the call: the word goes out there, with the guest named.)
            if (p.dialog.active || p.dialog.menuMgr.active || _mine == d) TellStabbed((short)d, 0);
        }

        private static void TellStabbed(short dialog, byte by)
        {
            if (!Stabbed.Add(dialog)) return;
            CoopRuntime.Broadcast(new SequenceFired(0, StabSignal.NameOf(dialog)));
            CoopRuntime.Log.Event("stab_told", new { dialog, by });
        }

        /// <summary>The stabbing's word. True when the sequence was that word (it is no map sequence).</summary>
        public static bool OnStabSequence(SequenceFired q)
        {
            if (!StabSignal.TryRead(q.Name, out var dialog)) return false;
            if (!WorldEntry.IsWorldReady) return true;
            var npc = NpcOfDialog(dialog);
            if (CoopRuntime.IsHost)
            {
                // A guest asks: the game's own stabbing, on the host's captain, with the host's marauder.
                if (!StabSignal.HostTakes(CoopRuntime.HostTalkHolder(dialog), q.FromPlayer) || npc == null || npc.grabbedBy > -1 || !EndsInStabbing(dialog))
                {
                    CoopRuntime.Log.Event("stab_refused", new { dialog, from = q.FromPlayer, npc = npc != null });
                    return true;
                }
                HostStab(npc, dialog, q.FromPlayer);
                return true;
            }
            if (q.FromPlayer != 0 || !CoopRuntime.InHostWorld) return true;
            // A guest: its own captain falls as the host's does. The marauder here is the host's mirror; the captain's
            // own animation runs without it, and he is gone when it is over (Update).
            Stabbed.Add(dialog);
            if (npc == null) return true;
            Fall(npc);
            CoopRuntime.Log.Event("stab_shown", new { dialog, charIdx = npc.ID });
            return true;
        }

        private static readonly MethodInfo AddMonster = AccessTools.Method(typeof(CharMgr), "AddCharacter",
            new[] { typeof(string), typeof(Microsoft.Xna.Framework.Vector2), typeof(int), typeof(int), typeof(int) });
        private static readonly MethodInfo SetFlag = AccessTools.Method(typeof(PlayerMgr), "SetMainPlayerFlag");

        /// <summary>
        /// Host: the captain's end in a session (owner, 2026-11-17). The game has the marauder drop on him, a scene
        /// drawn through the link of the two, which a guest's own captain and the marauder's mirror cannot have. So in
        /// a session nobody sees the drop: the marauder is made beside him, free, an ordinary enemy; the captain falls
        /// by his own animation and is gone when it has played, here as on every guest.
        /// </summary>
        private static void HostStab(Character npc, short dialog, byte by)
        {
            if (npc == null || Stabbed.Contains(dialog)) return;
            var marauder = (int)AddMonster.Invoke(null, new object[] { "marauder", npc.loc, npc.face, -1, 1 });
            if (marauder < 0) return;
            Fall(npc);
            TellStabbed(dialog, by);
        }

        private static void Fall(Character npc)
        {
            npc.anim.SetAnimation(StabbedAnim);
            npc.aggrod = true;
            npc.ethereal = true;
            _fallen = npc.ID;
            _fallenAt = CoopRuntime.Now;
        }

        private const double FallenSeconds = 6;
        // (Linking the captain here to the host's marauder, so the game draws the marauder dropping on him, was tried in
        // 0.7.4 and taken out: the game undid the link every frame and knocked the marauder's mirror about.)
        private static int _fallen = -1;
        private static double _fallenAt;

        /// <summary>The captain shown stabbed is taken out of the game once his animation has played (host and guest).</summary>
        private static void UpdateFallen(double now)
        {
            if (_fallen < 0) return;
            var c = _fallen < CharMgr.character.Length ? CharMgr.character[_fallen] : null;
            if (c == null || !c.exists || c.npcIdx < 0)
            {
                _fallen = -1;
                return;
            }
            if (now - _fallenAt < FallenSeconds) return;
            // What the game marks when he dies (his own flag, where he has one) is marked on the host, whose world it is.
            if (CoopRuntime.IsHost && !string.IsNullOrEmpty(c.flag)) SetFlag.Invoke(null, new object[] { c.flag });
            c.exists = false;
            CoopRuntime.Log.Event("stab_done", new { charIdx = _fallen });
            _fallen = -1;
        }

        private static bool Applies(Player p) =>
            p != null && p.ID == GameStateManager.mainPlayerIdx && WorldEntry.IsWorldReady
            && (CoopRuntime.IsHost || CoopRuntime.GuestOnline);

        /// <summary>Each frame in the world: a talk that is over frees the NPC.</summary>
        public static void Update(double now)
        {
            UpdateFallen(now);
            if (_mine < 0) return;
            var p = GameStateManager.GetMainPlayer();
            var talking = p != null && (p.dialog.active || p.dialog.menuMgr.active);
            if (talking)
            {
                _idleFrom = -1;
                return;
            }
            // Between two lines of a dialog neither is up for a moment.
            if (_idleFrom < 0) _idleFrom = now;
            if (now - _idleFrom < IdleSeconds) return;
            CoopRuntime.Log.Event("npc_talk_ended", new { dialog = _mine });
            _mine = -1;
            if (CoopRuntime.IsHost) CoopRuntime.SetHostTalk(-1);
            else CoopRuntime.SendNpcTalk(-1);
        }

        /// <summary>Guest: the host on someone's talk.</summary>
        public static void OnNpcTalk(NpcTalk m)
        {
            if (m.PlayerId == CoopRuntime.LocalPlayerId)
            {
                // About this player: the NPC was another's when the host heard of it. The dialog is closed before its
                // line is through (rewards are handed out after the line).
                if (m.Dialog >= 0 || _mine < 0) return;
                CoopRuntime.Log.Event("npc_talk_denied", new { dialog = _mine });
                _mine = -1;
                // The no names no NPC: it may be about an earlier try while a later one was granted, or have left an
                // earlier talk of this player on the host's book. Nothing is held here now, so the host is told so.
                CoopRuntime.SendNpcTalk(-1);
                var p = GameStateManager.GetMainPlayer();
                if (p != null) NPCDialogCatalog.KillDialog(p);
                StatusOverlay.Notice(Busy);
                return;
            }
            Seen.Release(m.PlayerId);
            if (m.Dialog < 0) return;
            var holder = Seen.HolderOf(m.Dialog);
            if (holder != null) Seen.Release(holder.Value);
            Seen.TryTake(m.PlayerId, m.Dialog);
        }

        /// <summary>The session is over, or this player is out of the world: nothing is held or known.</summary>
        public static void Reset()
        {
            Seen.Clear();
            _mine = -1;
            _idleFrom = -1;
            ForgetStabbed();
        }
    }
}
