using System;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// A hopeless raid (0.5.0; Lab colony sizing: raids at 0.05-0.3 of the odds stood 15000 ticks in front of the base for
    /// nothing): a standoff whose force is below hopelessRatio x the required odds sends up to half its men to take what
    /// lies outside the defenders' fire - livestock, outbuildings, fields, loot (Plunder.TryPlunder: every target passes
    /// Plunder.Exposed) - while the rest hold the standoff positions; it leaves after hopelessStandoffTicks.
    /// </summary>
    public class JobGiver_HSKTAI_Periphery : ThinkNode_JobGiver
    {
        public static int Jobs, Members;

        protected override Job TryGiveJob(Pawn pawn)
        {
            AssaultPlan plan = AssaultPlanner.PlanOf(pawn);
            if (plan == null || plan.mode != PlanMode.Standoff || !plan.hopeless || plan.phase != PlanPhase.Approach) return null;
            if (!pawn.RaceProps.Humanlike || pawn.Downed) return null;
            try
            {
                plan.peripheryParty.RemoveWhere(p => p == null || p.Dead || p.Downed || !p.Spawned);
                if (!plan.peripheryParty.Contains(pawn))
                {
                    int alive = plan.members.Count(m => m != null && m.Spawned && !m.Downed && !m.Dead);
                    if (plan.peripheryParty.Count * 2 >= alive || pawn == plan.leader) return null;
                    plan.peripheryParty.Add(pawn);
                    Members++;
                }
                int looters = Math.Max(1, plan.members.Count / 3);
                Job j = Plunder.TryPlunder(pawn, plan, plan.objective, 70f, looters);
                if (j != null) Jobs++;
                return j;
            }
            catch (Exception e) { TaiLog.Caught("JobGiver_HSKTAI_Periphery", e, pawn.GetLord()); return null; }
        }
    }
}
