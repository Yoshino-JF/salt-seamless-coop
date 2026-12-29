using HarmonyLib;
using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.map;
using SaltCoop.Core;
using SaltCoop.Game;

namespace SaltCoop.Patches
{
    /// <summary>
    /// A guest does not create its own copies of the monsters the host owns; it shows the host's monsters as mirrors.
    /// Chests, doors, switches, traps and NPCs are still created locally.
    /// </summary>
    internal static class MirrorPatches
    {
        private static int _blocked;

        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.particles.ParticleManager), "Draw"),
                postfix: new HarmonyMethod(typeof(RemoteShots), nameof(RemoteShots.Draw)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.particles.Particle), "Update"),
                new HarmonyMethod(typeof(RemoteShots), nameof(RemoteShots.BeforeUpdate)),
                finalizer: new HarmonyMethod(typeof(RemoteShots), nameof(RemoteShots.AfterUpdate)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.particles.Particle), "Init"),
                postfix: new HarmonyMethod(typeof(RemoteShots), nameof(RemoteShots.Created)));
            harmony.Patch(AccessTools.Method(typeof(MapMgr), "CreateMonster"), new HarmonyMethod(typeof(MirrorPatches), nameof(CreateMonsterPrefix)));
            harmony.Patch(AccessTools.Method(typeof(CharCols), "CheckInteraction"), new HarmonyMethod(typeof(Mimics), nameof(Mimics.InteractionPrefix)));
            harmony.Patch(AccessTools.Method(typeof(MapMgr), "CreateMonsters"), postfix: new HarmonyMethod(typeof(MirrorPatches), nameof(CreateMonstersPostfix)));
            harmony.Patch(AccessTools.Method(typeof(Character), "Update", new[] { typeof(float) }),
                new HarmonyMethod(typeof(MirrorPatches), nameof(CharacterUpdatePrefix)));
            harmony.Patch(AccessTools.Method(typeof(CharAI), "FindNewTarg"), new HarmonyMethod(typeof(MirrorPatches), nameof(FindNewTargPrefix)),
                new HarmonyMethod(typeof(MirrorPatches), nameof(FindNewTargPostfix)));
            harmony.Patch(AccessTools.Method(typeof(Character), "Init",
                    new[] { typeof(string), typeof(int), typeof(Microsoft.Xna.Framework.Vector2), typeof(int), typeof(int), typeof(int) }),
                postfix: new HarmonyMethod(typeof(MirrorPatches), nameof(InitPostfix)));
            harmony.Patch(AccessTools.Method(typeof(ReserveEntities), "MoveMapChartoReserve"), new HarmonyMethod(typeof(MirrorPatches), nameof(ToReservePrefix)));
            harmony.Patch(AccessTools.Method(typeof(CharMgr), "AddCharacter",
                    new[] { typeof(string), typeof(int), typeof(Microsoft.Xna.Framework.Vector2), typeof(int), typeof(int), typeof(int) }),
                new HarmonyMethod(typeof(MirrorPatches), nameof(AddCharacterPrefix)));
        }

        /// <summary>The same types the host replicates: humanoids, regular monsters and mimics, never NPCs.</summary>
        public static bool IsReplicatedType(MonsterDef def) => (def.type == 0 || def.type == 1 || def.type == 8) && def.flags != 2;

        /// <summary>
        /// Applies from the start of a joining game, not only once connected: the guest builds its world before the session
        /// starts, and monsters created then would never be cleaned up.
        /// </summary>
        private static bool CreateMonsterPrefix(int i)
        {
            if (!CoopRuntime.InHostWorld) return true;
            var segs = MapMgr.map?.layer[19]?.seg;
            if (segs == null || i < 0 || i >= segs.Length) return true;
            var idx = MonsterCatalog.GetIdxFromString(segs[i].texture);
            if (idx < 0 || (!IsReplicatedType(MonsterCatalog.catalog[idx]) && !IsMapBoss(i))) return true;
            _blocked++;
            return false;
        }

        /// <summary>A map entity the game makes a boss (its script has a "boss" line): bosses come only from the host.</summary>
        private static bool IsMapBoss(int i)
        {
            var script = MapMgr.entityScript != null && i < MapMgr.entityScript.Length ? MapMgr.entityScript[i].script : null;
            return script != null && System.Linq.Enumerable.Any(script, l => l != null && l.Length > 1 && l[0] == "boss");
        }

        private static void CreateMonstersPostfix()
        {
            if (_blocked == 0) return;
            CoopRuntime.Log.Event("local_monster_blocked", new { blocked = _blocked });
            _blocked = 0;
        }

        private static readonly System.Collections.Generic.Dictionary<string, int> BlockedSpawns = new System.Collections.Generic.Dictionary<string, int>();

        /// <summary>
        /// On a guest, combat monsters only come from the host as mirrors. Refused: anything a mirror's own key frames try to
        /// create (summons), and any pure monster (types 1 and 8) created some other way, such as hatching eggs or poison pots;
        /// the host creates and sends the real ones. Humanoids (type 0) created outside a mirror are left alone, because
        /// sanctuaries use them for their own merchants and guards. So is the salt bat the game makes where the local player
        /// died (MapMgr.CreateMonsters): it holds this player's salt alone, the host knows nothing of it, and without it
        /// the salt could never be taken back (owner, 2026-11-16).
        /// (Blocking the summon trigger class instead would also swallow attack triggers: the trigger manager stops at the
        /// first activator that reports a trigger as handled.)
        /// </summary>
        private static bool AddCharacterPrefix(string monster, int monsterIdx, ref int __result)
        {
            // Only in the world: loading builds menu characters and indexes the result without checking for -1.
            if (CoopRuntime.InHostWorld && !MirrorManager.Spawning && monster == "saltbat")
            {
                __result = -1;
                return false;
            }
            if (!CoopRuntime.InHostWorld || MirrorManager.Spawning || !WorldEntry.IsWorldReady) return true;
            var idx = monsterIdx > -1 ? monsterIdx : MonsterCatalog.GetIdxFromString(monster);
            if (idx < 0 || idx >= MonsterCatalog.catalog.Length) return true;
            var def = MonsterCatalog.catalog[idx];
            var pureMonster = (def.type == 1 || def.type == 8) && def.flags != 2;
            if (!MirrorManager.InMirrorUpdate && !pureMonster && def.name != "saltbat") return true;

            // Log the first refusal of each kind, then every hundredth, so a repeating spawner cannot flood the log.
            BlockedSpawns.TryGetValue(monster ?? "", out var count);
            BlockedSpawns[monster ?? ""] = ++count;
            if (count == 1 || count % 100 == 0) CoopRuntime.Log.Event("mirror_side_effect_blocked", new { kind = "spawn", name = monster, count });
            __result = -1;
            return false;
        }

        /// <summary>
        /// A guest's reserve system treats mirrors as ordinary map monsters and puts away the ones outside its camera area.
        /// That frees the slot while the mirror is still in use, and the reserve could later bring it back as a local
        /// monster with its own AI. Mirrors come and go only with the host's snapshots, so the reserve leaves them alone.
        /// </summary>
        private static bool ToReservePrefix(Character character)
        {
            var mirrors = CoopRuntime.Mirrors;
            return mirrors == null || !mirrors.IsMirror(character);
        }

        private static readonly System.Collections.Generic.Dictionary<int, double> TargetLogged = new System.Collections.Generic.Dictionary<int, double>();

        /// <summary>What <c>FindNewTarg</c> may change on the AI when it picks a target.</summary>
        private struct TargetState
        {
            public int AlertMode, Job, AttackType, TargetIdx;
            public float AlertFrame, AttackFrame, JobFrame;
            public Microsoft.Xna.Framework.Vector2 SpottedLoc;
        }

        private static void FindNewTargPrefix(CharAI __instance, Microsoft.Xna.Framework.Vector2 ___spottedLoc, out TargetState __state)
        {
            __state = new TargetState
            {
                AlertMode = __instance.alertMode,
                Job = __instance.job,
                AttackType = __instance.attackType,
                TargetIdx = __instance.targetIdx,
                AlertFrame = __instance.alertFrame,
                AttackFrame = __instance.attackFrame,
                JobFrame = __instance.jobFrame,
                SpottedLoc = ___spottedLoc
            };
        }

        /// <summary>
        /// A guest's own characters (sanctuary guards, NPCs) must not fight mirrors. Their blows never land on a mirror, so
        /// the guard would stay alert for as long as the mirror is near, and outside its idle job it body-blocks the local
        /// player. Picking a mirror also raises the alert and changes the job, so the whole pick is undone, not only the
        /// target. The host's own guard fights the real monster.
        /// </summary>
        private static void FindNewTargPostfix(CharAI __instance, Character ___c, ref Microsoft.Xna.Framework.Vector2 ___spottedLoc, TargetState __state)
        {
            // Smoke scenes that spawn a test monster keep the sanctuary guards out of the fight, or they kill it first.
            var o = CoopRuntime.Options;
            if (o.SmokeInput && o.SmokeSpawn != null && !o.SmokeGuardsFight && ___c.sanctuaryIdx > -1 && __instance.targetIdx > -1)
            {
                __instance.targetIdx = -1;
                return;
            }
            if (o.SmokeInput && ReferenceEquals(___c, SmokeDriver.Spawned))
            {
                var guest = SmokeDriver.GuestTarget();
                if (guest >= 0) __instance.targetIdx = guest;
            }
            var chosen = BossFights.ChooseTarget(___c);
            if (chosen != null)
            {
                __instance.targetIdx = chosen.ID;
                ___spottedLoc = chosen.loc;
            }
            var mirrors = CoopRuntime.Mirrors;
            if (mirrors == null || CoopRuntime.Options.Role != SessionRole.Join || mirrors.IsMirror(___c)) return;
            var target = __instance.targetIdx;
            if (target < 0 || target >= CharMgr.character.Length || !mirrors.IsMirror(CharMgr.character[target])) return;

            var now = CoopRuntime.Now;
            if (!TargetLogged.TryGetValue(___c.ID, out var last) || now - last > 5)
            {
                TargetLogged[___c.ID] = now;
                CoopRuntime.Log.Event("local_targeted_mirror", new { charIdx = ___c.ID, name = MonsterCatalog.catalog[___c.monsterIdx].name, sanctuary = ___c.sanctuaryIdx });
            }
            __instance.alertMode = __state.AlertMode;
            __instance.job = __state.Job;
            __instance.attackType = __state.AttackType;
            __instance.alertFrame = __state.AlertFrame;
            __instance.attackFrame = __state.AttackFrame;
            __instance.jobFrame = __state.JobFrame;
            ___spottedLoc = __state.SpottedLoc;
            var previous = __state.TargetIdx;
            __instance.targetIdx = previous >= 0 && previous < CharMgr.character.Length && mirrors.IsMirror(CharMgr.character[previous]) ? -1 : previous;
        }

        private static void InitPostfix(Character __instance)
        {
            SharedBats.ForgetSlot(__instance);
            CoopRuntime.Mirrors?.OnCharacterInit(__instance);
        }

        private static bool CharacterUpdatePrefix(Character __instance, float frameTime)
        {
            if (CoopRuntime.Options.Role == SessionRole.Join && SanctuaryGuards.TryDrive(__instance, frameTime)) return false;
            var mirrors = CoopRuntime.Mirrors;
            if (mirrors == null || !mirrors.IsMirror(__instance)) return true;
            MirrorManager.UpdateMirror(__instance, frameTime);
            return false;
        }
    }
}
