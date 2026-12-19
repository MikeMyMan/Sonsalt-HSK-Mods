using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace HSKTacticalAI
{
    /// <summary>
    /// Fire on the move (playtest 2026-12-18: "the attackers ... are not really shooting"). Lab shot counter: a pirate raid's
    /// approach fired 5 shots in 6,000 ticks - its raiders walked, waited for H-hour (HoldBack, staggered starts) or stacked
    /// for the breach with full magazines, because only the assault phase and enemies within 10 cells made them fight.
    /// Now, high in the approach duty, a raider with a defender in range (85%) and sight stops for one short burst every
    /// approachSnapTicks (150) and then goes on with whatever the plan wants. Not shield bearers (they cover the others),
    /// not breach teams at work, not a withdrawal.
    /// </summary>
    public class JobGiver_HSKTAI_SnapFire : ThinkNode_JobGiver
    {
        public static int Shots;
        private static readonly Dictionary<Pawn, int> last = new Dictionary<Pawn, int>();
        public static void Reset() { last.Clear(); Shots = 0; }

        protected override Job TryGiveJob(Pawn pawn)
        {
            var s = TacticalAIMod.Settings;
            if (s == null || !s.approachSnapShots || pawn.Downed) return null;
            AssaultPlan plan = AssaultPlanner.PlanOf(pawn);
            if (plan == null || plan.phase == PlanPhase.Withdraw || ShieldWall.IsBearer(plan, pawn)) return null;
            if (pawn.CurJobDef == TAI_DefOf.HSKTAI_PlantBreachCharge) return null;
            Verb v = pawn.equipment?.PrimaryEq?.PrimaryVerb;
            if (v == null || v.IsMeleeAttack || !v.Available()) return null;
            int now = Find.TickManager.TicksGame;
            if (last.TryGetValue(pawn, out int t) && now - t < s.approachSnapTicks) return null;
            Pawn target = Targeting.Best(pawn, plan, v, v.verbProps.range * 0.85f);
            if (target == null) return null;
            last[pawn] = now;
            Job snap = JobMaker.MakeJob(JobDefOf.AttackStatic, target);
            snap.maxNumStaticAttacks = 1;
            snap.endIfCantShootTargetFromCurPos = true;
            snap.expiryInterval = 90;
            snap.checkOverrideOnExpire = true;
            Shots++;
            return snap;
        }
    }
}