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
    /// Outworks first (0.5.0, AI Lab castle k051 s3: 16 of 30 raiders downed by four turrets outside the castle walls,
    /// all before H-hour, while the raid staged its breaches inside their range). An outwork is a player turret that
    /// can fire, covers the plan (within its range + 4 of a stack point, a breach route, an axis cell or an axis
    /// waypoint) and stands outside the walls (a cell next to it can be walked to from the gather point without
    /// breaching anything). During the approach the base of fire shoots outworks before anything else, from a firing
    /// position out of their fire where the weapon outranges them; the breach go signal and H-hour wait for them, at
    /// most outworksHoldTicks. Settings: outworksFirst, outworksHoldTicks.
    /// </summary>
    public static class Outworks
    {
        public static int Seen, Jobs, Holds;
        internal static readonly HashSet<Building_Turret> seenTurrets = new HashSet<Building_Turret>();

        /// <summary>Silenced = outworks seen in this game session that can no longer fire (AI Lab).</summary>
        public static int Silenced => seenTurrets.Count(t => t == null || t.Destroyed || !ForceEstimate.TurretReady(t));

        /// <summary>The outworks that cover the plan now (cached per plan for 250 ticks).</summary>
        public static List<Building_Turret> Of(Map map, AssaultPlan plan)
        {
            var s = TacticalAIMod.Settings;
            int now = Find.TickManager.TicksGame;
            if (plan.outworksTick >= 0 && now - plan.outworksTick < 250) return plan.outworks;
            plan.outworksTick = now;
            plan.outworks.Clear();
            if (!s.outworksFirst || map == null || !plan.gather.IsValid) return plan.outworks;
            try
            {
                var pts = PlanCells(plan);
                if (pts.Count == 0) return plan.outworks;
                var walk = TraverseParms.For(TraverseMode.NoPassClosedDoors, Danger.Deadly);
                foreach (Building b in map.listerBuildings.allBuildingsColonist)
                {
                    if (!(b is Building_Turret t) || !ForceEstimate.TurretReady(t)) continue;
                    float range = Range(t);
                    if (range <= 0f) continue;
                    float r2 = (range + 4f) * (range + 4f);
                    if (!pts.Any(c => c.DistanceToSquared(t.Position) <= r2)) continue;
                    bool outside = GenAdj.CellsAdjacent8Way(t).Any(c => c.InBounds(map) && c.Standable(map)
                                                                         && map.reachability.CanReach(plan.gather, c, PathEndMode.OnCell, walk));
                    if (!outside) continue;
                    plan.outworks.Add(t);
                    if (seenTurrets.Add(t)) Seen++;
                }
            }
            catch (Exception e) { TaiLog.Caught("Outworks.Of", e); }
            return plan.outworks;
        }

        internal static float Range(Building_Turret t)
        {
            try { return t.AttackVerb?.verbProps?.range ?? 0f; }
            catch (Exception e) { TaiLog.Caught("Outworks.Range (turret AttackVerb)", e); return 0f; }
        }

        /// <summary>Where the plan wants its men: stack points, breach routes, axis cells and their waypoints.</summary>
        internal static List<IntVec3> PlanCells(AssaultPlan plan)
        {
            var pts = new List<IntVec3>();
            foreach (var bp in plan.breaches)
            {
                if (bp.abandoned) continue;
                if (bp.staging.IsValid) pts.Add(bp.staging);
                pts.AddRange(bp.route);
            }
            pts.AddRange(plan.axes);
            foreach (var w in plan.waypoints) pts.AddRange(w);
            return pts.Where(c => c.IsValid).ToList();
        }

        /// <summary>
        /// The go signal (breach) or H-hour (walk) waits while outworks cover the plan and the raid has a base of fire to
        /// silence them, at most outworksHoldTicks from the first hold.
        /// </summary>
        public static bool Holding(Map map, Lord lord, AssaultPlan plan, List<Pawn> alive, int now)
        {
            var s = TacticalAIMod.Settings;
            if (plan.phase != PlanPhase.Approach) return false;
            bool rifles = s.outworksFirst && Of(map, plan).Count > 0 && alive.Any(p => RaidRoles.IsBaseOfFire(plan, p));
            bool anti = AntiTurret.Pending(alive.ToArray(), plan, map);
            if (!rifles && !anti) return false;
            int limit = Mathf.Max(rifles ? s.outworksHoldTicks : 0, anti ? s.antiTurretHoldTicks : 0);
            if (plan.outworksHoldStart >= 0 && now - plan.outworksHoldStart >= limit) return false;
            if (plan.outworksHoldStart < 0)
            {
                plan.outworksHoldStart = now;
                if (anti) AntiTurret.Holds++; else Holds++;
                if (TaiLog.Summary)
                {
                    int n = AntiTurret.Threats(map, plan).Count;
                    Thing cut = AntiTurret.CutTarget(map, plan, out _);
                    TaiLog.Change(plan, lord, "against the turrets first: " + n + " turret(s) cover the approach; "
                        + (alive.Any(p => AntiTurret.Explosive(p.equipment?.PrimaryEq?.PrimaryVerb)) ? "explosives on them, " : "")
                        + (cut != null ? "cutting the power line at " + cut.LabelShort + " " + cut.Position : "no reachable power line")
                        + (rifles ? ", base of fire on the outworks" : "") + " (at most " + limit + " ticks)");
                }
                lord.CurLordToil?.UpdateAllDuties();
            }
            return true;
        }

        /// <summary>Support job giver, approach phase: shoot the nearest outwork in reach, or move to a firing position for it.</summary>
        public static Job TryJob(Pawn pawn, AssaultPlan plan, Verb verb)
        {
            var s = TacticalAIMod.Settings;
            if (!s.outworksFirst || plan.phase != PlanPhase.Approach || verb == null || verb.IsMeleeAttack) return null;
            Map map = pawn.Map;
            var ow = Of(map, plan);
            if (ow.Count == 0) return null;
            float range = verb.verbProps.range;
            Building_Turret target = ow.OrderBy(t => t.Position.DistanceToSquared(pawn.Position)).First();
            if (target.Position.DistanceTo(pawn.Position) <= range && verb.CanHitTargetFrom(pawn.Position, target))
            {
                Job shoot = JobMaker.MakeJob(JobDefOf.AttackStatic, target);
                shoot.maxNumStaticAttacks = 3;
                shoot.endIfCantShootTargetFromCurPos = true;
                shoot.expiryInterval = 240;
                shoot.checkOverrideOnExpire = true;
                Jobs++;
                return shoot;
            }
            var tm = MapComponent_TacticalAI.For(map)?.Threat;
            bool haveThreat = tm != null && tm.CompletedCycles > 0;
            float want = range * 0.85f, max = range * 0.95f;
            IntVec3 tp = target.Position;
            IntVec3 cell = PositionFinder.Find(pawn, 30f,
                c =>
                {
                    float d = c.c.DistanceTo(tp);
                    if (d > max || d < 6f) return float.NaN;
                    bool cover = JobGiver_HSKTAI_Support.HasCover(c.c, tp, map);
                    float fire = haveThreat ? tm.FireAt(c.c) : 0f;
                    if (fire > s.safeFire && !cover) return float.NaN;
                    return c.path * 0.4f + Mathf.Abs(d - want) * 0.5f - (cover ? 6f : 0f) + fire * 10f + c.exposure * 3f;
                },
                c => GenSight.LineOfSight(c, tp, map, true) && verb.CanHitTargetFrom(c, target) ? 0f : float.NaN, 20);
            if (!cell.IsValid || cell == pawn.Position) return null;
            Job go = JobMaker.MakeJob(JobDefOf.Goto, cell);
            go.locomotionUrgency = LocomotionUrgency.Jog;
            go.expiryInterval = 300;
            go.checkOverrideOnExpire = true;
            return go;
        }
    }
}
