using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// Momentum, second part: what a raider of a raid that presses on takes when he has no shot and nobody to chase - the
    /// targets of opportunity. Called from the plunder node of the assault duty (JobGiver_HSKTAI_Plunder), which keeps the
    /// order: people and animals, the defenders holed up, buildings and fires, loot.
    /// </summary>
    public static partial class Momentum
    {
        // ---------------- targets of opportunity (assault phase, from the plunder node) ----------------

        /// <summary>
        /// People and animals in reach, out of the defenders' fire: a downed colonist carried off (factions that take
        /// captives; slavers have their own node), colonists who are not in the fight attacked, livestock killed.
        /// </summary>
        public static Job PeopleJob(Pawn pawn, AssaultPlan plan)
        {
            var s = TacticalAIMod.Settings;
            Map map = pawn.Map;
            float reach = s.pressOnReach;
            Job j = CaptureJob(pawn, plan, reach);
            if (j != null) return j;
            j = Plunder.KillJob(pawn, pawn.Position, reach, c => Soft(c, plan));
            if (j != null) j.killIncappedTarget = plan.intent == RaidIntent.Punitive;   // people are put down, not finished off - revenge aside
            if (j == null && plan.intent != RaidIntent.Slaving) j = Plunder.KillJob(pawn, pawn.Position, reach);
            if (j != null) { OpportunityJobs++; plan.lastPlunderJobTick = Find.TickManager.TicksGame; }
            return j;
        }

        /// <summary>A colonist who is no part of the defence: standing, and unarmed, not drafted or running. A punitive raid
        /// also takes the downed (it came to kill).</summary>
        private static bool Soft(Pawn c, AssaultPlan plan)
        {
            if (!c.RaceProps.Humanlike || c.IsPrisoner) return false;
            if (c.Downed) return plan.intent == RaidIntent.Punitive;
            if (c.equipment?.Primary == null || !c.Drafted) return true;
            JobDef job = c.CurJobDef;
            return job == JobDefOf.Flee || job == JobDefOf.FleeAndCower;
        }

        /// <summary>
        /// Carry a downed colonist off the map (the vanilla Kidnap job). People only, of factions of people, not on a
        /// punitive raid; slavers are served by their own node. The carrier leaves for good, so he counts against the
        /// looters' lifetime cap (plunderLooterLifetimeShare).
        /// </summary>
        private static Job CaptureJob(Pawn pawn, AssaultPlan plan, float reach)
        {
            var s = TacticalAIMod.Settings;
            if (plan.intent != RaidIntent.Plunder || !pawn.RaceProps.Humanlike || plan.faction?.def == null || !plan.faction.def.humanlikeFaction) return null;
            if (pawn.carryTracker?.CarriedThing != null || pawn.InMentalState) return null;
            if (!plan.looters.Contains(pawn) && plan.looters.Count >= Mathf.Max(1, Mathf.FloorToInt(plan.startCount * s.plunderLooterLifetimeShare))) return null;
            if (!RCellFinder.TryFindBestExitSpot(pawn, out IntVec3 exit)) return null;
            if (!KidnapAIUtility.TryFindGoodKidnapVictim(pawn, Mathf.Min(reach, 30f), out Pawn victim) || victim == null) return null;
            if (Plunder.Exposed(pawn.Map, victim.Position)) return null;
            Job job = JobMaker.MakeJob(JobDefOf.Kidnap, victim, exit);
            job.count = 1;
            plan.looters.Add(pawn);
            plan.lastPlunderJobTick = Find.TickManager.TicksGame;
            CaptureJobs++;
            OpportunityJobs++;
            return job;
        }

        /// <summary>
        /// The way to this defender leads through a funnel that is still held (Funnels.HoldRunning) or still under fire
        /// (threat map, active fire at its mouth or inside): pressing on does not start a chase into it.
        /// </summary>
        public static bool HotWay(Pawn pawn, AssaultPlan plan, Pawn enemy, int now)
        {
            var f = Funnels.FunnelTo(pawn, enemy);
            if (f == null) return false;
            Map map = pawn.Map;
            bool hot = Funnels.HoldRunning(plan, f, now)
                       || (f.mouth.IsValid && Plunder.Exposed(map, f.mouth)) || (f.inner.IsValid && Plunder.Exposed(map, f.inner));
            if (hot) HotWays++;
            return hot;
        }

        /// <summary>
        /// A defender holed up where this raider cannot go: break the nearest door of his room that is reachable and not
        /// under fire (the trash job the wreckers use; at most three raiders per door).
        /// </summary>
        public static Job DoorJob(Pawn pawn, AssaultPlan plan, Pawn enemy)
        {
            Map map = pawn.Map;
            Room room = enemy.GetRoom();
            if (room == null || room.PsychologicallyOutdoors || room.TouchesMapEdge) return null;
            Building_Door best = null;
            float bd = float.MaxValue;
            foreach (IntVec3 c in room.BorderCellsCardinal)
            {
                if (!c.InBounds(map)) continue;
                Building_Door door = c.GetDoor(map);
                if (door == null || !door.Spawned || door.Faction != Faction.OfPlayer) continue;
                float d = c.DistanceToSquared(pawn.Position);
                if (d >= bd || Plunder.Exposed(map, c)) continue;
                if (!TrashUtility.ShouldTrashBuilding(pawn, door, true)) continue;   // reachable, hostile, has hit points
                int busy = 0;
                foreach (Pawn m in plan.members)
                    if (m != pawn && m.Spawned && !m.Downed && m.CurJob != null && m.CurJob.targetA.Thing == door) busy++;
                if (busy >= 3) continue;
                bd = d;
                best = door;
            }
            if (best == null) return null;
            Job j = TrashUtility.TrashJob(pawn, best, allowPunchingInert: true);
            if (j == null) return null;
            DoorJobs++;
            OpportunityJobs++;
            plan.lastPlunderJobTick = Find.TickManager.TicksGame;
            return j;
        }
    }
}
