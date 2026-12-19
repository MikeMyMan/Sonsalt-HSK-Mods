using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace HSKTacticalAI
{
    /// <summary>
    /// Hold back out of fire until the way in is open (playtest 2026-12-18: the raid bleeds at the wall; Lab cas_pirate: 13 of
    /// 15 and 22 of 25 casualties were not the breach team but the rest of the raid, walking to or waiting at their
    /// positions 20-48 cells from the base, inside the turrets' fire, before H-hour).
    ///
    /// In the approach duty, before the move to the waiting position (JobGiver_HSKTAI_Approach): while the raid has not
    /// reached H-hour, a raider whose waiting position lies in the defenders' fire (threat map > holdBackFire x safeFire)
    /// stays where there is none - he waits if he stands out of fire, else he falls back to the nearest cell out of it
    /// (within 25 cells, the gathering side preferred). The breach team, the base of fire and the gun crews have their own
    /// duties and go forward as before; anything earlier in the duty (return fire, grenades, anti-turret work) still runs.
    /// Not human waves, not the dullest commands (below 0.3).
    /// </summary>
    public class JobGiver_HSKTAI_HoldBack : ThinkNode_JobGiver
    {
        public static int Waits, Moves;

        protected override Job TryGiveJob(Pawn pawn)
        {
            var s = TacticalAIMod.Settings;
            if (s == null || !s.holdBackOutOfFire) return null;
            AssaultPlan plan = AssaultPlanner.PlanOf(pawn);
            if (plan == null || plan.phase != PlanPhase.Approach || plan.hHourTick >= 0 || plan.wave || Competence.Of(plan) < 0.3f) return null;
            if (plan.mode != PlanMode.Breach && plan.mode != PlanMode.Walk) return null;
            var duty = pawn.mindState?.duty;
            if (duty == null || !duty.focus.IsValid) return null;
            Map map = pawn.Map;
            var tm = MapComponent_TacticalAI.For(map)?.Threat;
            if (tm == null || tm.CompletedCycles == 0) return null;
            float limit = s.safeFire * s.holdBackFire;
            if (tm.FireAt(duty.focus.Cell) <= limit) return null;   // the waiting position is out of fire: go there
            if (tm.FireAt(pawn.Position) <= s.safeFire)
            {
                Waits++;
                Job w = JobMaker.MakeJob(JobDefOf.Wait_Combat, 180, true);
                w.checkOverrideOnExpire = true;
                return w;
            }
            IntVec3 best = IntVec3.Invalid;
            float bs = float.MaxValue;
            IntVec3 home = plan.gather.IsValid ? plan.gather : pawn.Position;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(pawn.Position, 25f, true))
            {
                if (!c.InBounds(map) || !c.Standable(map) || tm.FireAt(c) > s.safeFire) continue;
                float score = c.DistanceTo(pawn.Position) + 0.3f * c.DistanceTo(home);
                if (score >= bs || !pawn.CanReach(c, PathEndMode.OnCell, Danger.Deadly)) continue;
                bs = score; best = c;
            }
            if (!best.IsValid) return null;
            Moves++;
            Job go = JobMaker.MakeJob(JobDefOf.Goto, best);
            go.locomotionUrgency = LocomotionUrgency.Sprint;
            go.expiryInterval = 300;
            go.checkOverrideOnExpire = true;
            return go;
        }
    }
}
