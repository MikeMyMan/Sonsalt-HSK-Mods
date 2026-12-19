using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// NPC base defence, step 2: posts and cover (playtest 2026-12-18, his screenshots: defenders standing in the open,
    /// some outside their own sandbag line).
    ///
    /// Every 250 ticks, for a hostile faction holding its base (LordToil_DefendBase) while player fighters are within 70
    /// cells of it, each able defender who is not a gunner gets a post: a free cell just inside one of the faction's
    /// sandbags or walls (the cover between him and the outside), on the sides facing the attackers first, posts at
    /// least 2 cells apart. He holds it with vanilla's Defend duty (stay near the point, shoot what comes in range).
    /// Longer guns take the posts farthest from the attackers' side; short guns and melee fighters the doors and the
    /// posts nearest it. With no attackers near, vanilla's DefendBase duty is left alone.
    /// </summary>
    public static class DefencePosts
    {
        public static int Assigned;
        public static string LastWhy = "";

        public static void Tick(Map map)
        {
            var s = TacticalAIMod.Settings;
            if (s == null || !s.defencePosts) return;
            foreach (Lord lord in map.lordManager.lords.ToList())
            {
                if (lord.faction == null || !lord.faction.HostileTo(Faction.OfPlayer) || !DefenceLords.IsDefence(lord)) continue;
                try
                {
                    if (DefenceLords.Holding(lord)) { baseOf[lord.loadID] = lord.CurLordToil.FlagLoc; Assign(map, lord); }
                    else if (lord.CurLordToil is LordToil_AssaultColony) Leash(map, lord);
                }
                catch (Exception e) { TaiLog.Caught("DefencePosts", e); }
            }
        }

        public static int Recalled;
        private static readonly Dictionary<int, IntVec3> baseOf = new Dictionary<int, IntVec3>();
        public static void ResetForGame() => baseOf.Clear();

        /// <summary>
        /// A counterattack from a base stays near it (the player's screenshot: the defenders of a base chased a squad across
        /// the river, half the map away). A defender beyond defenceLeash (40) cells of his base with no enemy within 15
        /// cells is sent back to hold near it (vanilla Defend duty) - a sortie, not a hunt across the map.
        /// </summary>
        private static void Leash(Map map, Lord lord)
        {
            if (!baseOf.TryGetValue(lord.loadID, out IntVec3 home) || !home.IsValid)
                home = DefenceLords.Center(lord);
            if (!home.IsValid) return;
            float leash = TacticalAIMod.Settings.defenceLeash;
            foreach (Pawn p in lord.ownedPawns)
            {
                if (!p.Spawned || p.Downed || p.Dead || p.InMentalState) continue;
                if (p.Position.DistanceTo(home) <= leash) continue;
                bool close = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Any(e => !e.Downed && !e.Dead && e.Position.DistanceTo(p.Position) <= 15f);
                if (close) continue;
                if (p.mindState.duty?.def == DutyDefOf.Defend && p.mindState.duty.focus.Cell == home) continue;
                p.mindState.duty = new PawnDuty(DutyDefOf.Defend, home, 16f);
                p.jobs?.CheckForJobOverride();
                Recalled++;
            }
        }

        private static void Assign(Map map, Lord lord)
        {
            IntVec3 center = lord.CurLordToil.FlagLoc;
            if (!center.IsValid) return;
            var attackers = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer)
                .Where(p => !p.Downed && !p.Dead && (p.RaceProps.Humanlike || p.RaceProps.IsMechanoid) && p.Position.DistanceTo(center) <= 70f).ToList();
            if (attackers.Count == 0) return;
            Vector3 threat = Vector3.zero;
            foreach (Pawn a in attackers) threat += a.Position.ToVector3();
            threat /= attackers.Count;
            Vector3 toThreat = (threat - center.ToVector3()).normalized;

            var defenders = lord.ownedPawns.Where(p => p.Spawned && !p.Downed && !p.Dead && !p.InMentalState && p.RaceProps.Humanlike).ToList();
            if (defenders.Count == 0) return;
            if (TownWall.Assign(map, lord, center, toThreat, attackers, defenders)) return;
            var posts = DefenceLayers.InKeep(lord) ? DefenceLayers.KeepPosts(map, lord.faction, center, toThreat, defenders.Count) : Posts(map, lord.faction, center, toThreat, defenders.Count);
            if (posts.Count == 0 && DefenceLayers.InKeep(lord)) posts = Posts(map, lord.faction, center, toThreat, defenders.Count);
            if (posts.Count == 0) return;
            // long guns to the posts farthest back from the threat, short guns and melee to the front ones
            var byRange = defenders.OrderBy(p => Range(p)).ToList();
            var byFront = posts.OrderByDescending(c => Vector3.Dot((c - center).ToVector3(), toThreat)).ToList();
            int n = Math.Min(byRange.Count, byFront.Count);
            for (int i = 0; i < n; i++)
            {
                Pawn p = byRange[i];
                IntVec3 post = byFront[i];
                if (p.mindState.duty != null && p.mindState.duty.def == DutyDefOf.Defend && p.mindState.duty.focus.Cell == post) continue;
                p.mindState.duty = new PawnDuty(DutyDefOf.Defend, post, 2f);
                p.jobs?.CheckForJobOverride();
                Assigned++;
            }
            LastWhy = lord.faction.def.defName + ": " + n + " defenders on posts (" + posts.Count + " posts) facing " + attackers.Count + " attackers";
        }

        /// <summary>An exact post of ours (Defend with a radius of two cells or less; the game's own Defend duties are wider).</summary>
        internal static bool OnPost(Pawn p) => p?.mindState?.duty != null && p.mindState.duty.def == DutyDefOf.Defend && p.mindState.duty.radius > 0f && p.mindState.duty.radius <= 2.05f && p.mindState.duty.focus.Cell.IsValid;

        private static float Range(Pawn p)
        {
            Verb v = p.equipment?.PrimaryEq?.PrimaryVerb;
            return v == null || v.IsMeleeAttack ? 0f : v.verbProps.range;
        }

        /// <summary>Cells just inside the faction's sandbags and outer walls, the side facing the threat first.</summary>
        private static List<IntVec3> Posts(Map map, Faction f, IntVec3 center, Vector3 toThreat, int want)
        {
            var cand = new List<(IntVec3 c, float score)>();
            foreach (Building b in map.listerBuildings.allBuildingsNonColonist)
            {
                if (b.Faction != f || b.Destroyed) continue;
                bool bag = b.def == ThingDefOf.Sandbags || b.def.building?.isInert == true && b.def.fillPercent >= 0.5f && b.def.fillPercent < 1f;
                bool wall = b.def == ThingDefOf.Wall || b.def.defName.IndexOf("Wall", StringComparison.OrdinalIgnoreCase) >= 0 && b.def.passability == Traversability.Impassable;
                if (!bag && !wall) continue;
                if (b.Position.DistanceTo(center) > 40f) continue;
                // one step toward the centre along the main axis: the defender's side of the cover
                IntVec3 d = b.Position - center;
                IntVec3 inward = Math.Abs(d.x) >= Math.Abs(d.z) ? new IntVec3(-Math.Sign(d.x), 0, 0) : new IntVec3(0, 0, -Math.Sign(d.z));
                IntVec3 c = b.Position + inward;
                if (!c.InBounds(map) || !c.Standable(map) || c.GetEdifice(map) != null) continue;
                if (wall && c.Roofed(map)) continue;   // inside a room behind a wall: no line out (walls without loopholes)
                float facing = Vector3.Dot(new Vector3(-inward.x, 0f, -inward.z), toThreat);   // cover between him and the threat
                if (facing < -0.2f) continue;
                cand.Add((c, facing + (bag ? 0.5f : 0f)));
            }
            var chosen = new List<IntVec3>();
            foreach (var x in cand.OrderByDescending(x => x.score))
            {
                if (chosen.Count >= want) break;
                if (chosen.Any(c => c.DistanceToSquared(x.c) < 4)) continue;
                chosen.Add(x.c);
            }
            return chosen;
        }
    }

    /// <summary>
    /// A defender with an exact post stands at it. The Defend duty ends in a stroll of up to 12 cells around its point, whatever
    /// its radius: the Lab's archers walked about behind their wall and never stood at a slit (2026-12-19). Now he goes to the
    /// post and waits there, weapon ready; a target in reach is taken by the duty's own fight step before this. Always behind a Medieval town wall; elsewhere by standAtPosts.
    /// </summary>
    [HarmonyPatch(typeof(JobGiver_Wander), "TryGiveJob")]
    public static class Patch_StandAtPost
    {
        public static int Sent;
        public static bool Prefix(JobGiver_Wander __instance, Pawn pawn, ref Job __result)
        {
            if (!(__instance is JobGiver_WanderNearDutyLocation) || !DefencePosts.OnPost(pawn)) return true;
            // everywhere else a setting: pirate towns with their turrets beat ten riflemen in three of three Lab fights with it, one of three without
            if (TacticalAIMod.Settings?.standAtPosts != true && !TownWall.Walled(pawn.Map, pawn.Faction)) return true;
            IntVec3 post = pawn.mindState.duty.focus.Cell;
            if (pawn.Position != post && post.Standable(pawn.Map) && pawn.CanReserveAndReach(post, PathEndMode.OnCell, Danger.Deadly))
            {
                Pawn there = post.GetFirstPawn(pawn.Map);
                if (there == null || there == pawn || there.Downed)
                {
                    Job go = JobMaker.MakeJob(JobDefOf.Goto, post);
                    go.locomotionUrgency = pawn.Position.DistanceTo(post) > 4f ? LocomotionUrgency.Sprint : LocomotionUrgency.Jog;
                    go.expiryInterval = 400;
                    go.checkOverrideOnExpire = true;
                    __result = go;
                    Sent++;
                    return false;
                }
            }
            Job wait = JobMaker.MakeJob(JobDefOf.Wait_Combat);
            wait.expiryInterval = 120;
            wait.checkOverrideOnExpire = true;
            __result = wait;
            return false;
        }
    }
}
