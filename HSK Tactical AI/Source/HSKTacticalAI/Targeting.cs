using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace HSKTacticalAI
{
    /// <summary>
    /// Raider focus fire (CAI has focus fire only for the player's auto-controlled pawns; this is for the raid): which
    /// defender to shoot. Lower score = better: nearest, then
    /// - exposed (not covered from the shooter) -40;
    /// - wounded: up to -30 (finish him);
    /// - dangerous weapon (machine gun, launcher, sniper rifle): -25;
    /// - comrades already shooting him: -8 each, up to 3 (concentrate fire instead of spreading it);
    /// - already pinned: +15 per suppression level (shoot the ones still shooting back).
    /// </summary>
    public static class Targeting
    {
        public static float Score(Pawn shooter, Pawn d, AssaultPlan plan)
        {
            var s = TacticalAIMod.Settings;
            float score = d.Position.DistanceTo(shooter.Position);
            if (s.flanking && Competence.Knows(plan, Doctrine.Flanking) && !Flanking.Covered(d, shooter.Position)) score -= 40f;
            if (!s.focusFire || !Competence.Knows(plan, Doctrine.FocusFire)) return score + Suppression.State(d) * 15f;   // concentrated fire takes a command that directs it
            score -= (1f - (d.health?.summaryHealth?.SummaryHealthPercent ?? 1f)) * 30f;
            if (Dangerous(d)) score -= 25f;
            int focus = FocusOn(plan, d);
            if (focus > 0 && Attacks(shooter, d)) focus--;   // his own order does not count
            score -= Mathf.Min(3, focus) * 8f;
            score += Suppression.State(d) * 15f;
            return score;
        }

        private static bool Attacks(Pawn m, Pawn d) => m.CurJob != null && m.CurJob.targetA.Thing == d && (m.CurJobDef == JobDefOf.AttackStatic || m.CurJobDef == JobDefOf.AttackMelee);

        // how many of the raid are shooting at each defender, counted once per tick and plan (was: every member, for every
        // defender, for every shooter)
        private static readonly Dictionary<Thing, int> focusOn = new Dictionary<Thing, int>();
        private static int focusTick = -1, focusPlan = -1;
        private static int FocusOn(AssaultPlan plan, Pawn d)
        {
            int now = Find.TickManager.TicksGame;
            if (now != focusTick || plan.lordId != focusPlan)
            {
                focusTick = now; focusPlan = plan.lordId;
                focusOn.Clear();
                foreach (var m in plan.members)
                {
                    if (!m.Spawned || m.Downed || m.CurJob == null || !(m.CurJob.targetA.Thing is Pawn t) || !Attacks(m, t)) continue;
                    focusOn.TryGetValue(t, out int n);
                    focusOn[t] = n + 1;
                }
            }
            return focusOn.TryGetValue(d, out int c) ? c : 0;
        }

        /// <summary>
        /// The defender with the lowest score that the shot check passes. The scores are cheap and the shot check is not (CE:
        /// up to 0.1 ms each), so it runs in the order of the scores and stops at the first that passes: same choice, fewer checks.
        /// </summary>
        public static Pawn FirstHit(List<Pawn> defs, System.Func<Pawn, bool> inReach, System.Func<Pawn, float> score, System.Func<Pawn, bool> canHit)
        {
            var c = new List<(Pawn d, float s, int i)>(defs.Count);
            for (int i = 0; i < defs.Count; i++) if (inReach(defs[i])) c.Add((defs[i], score(defs[i]), i));
            c.Sort((a, b) => a.s != b.s ? a.s.CompareTo(b.s) : a.i.CompareTo(b.i));
            foreach (var x in c) if (canHit(x.d)) return x.d;
            return null;
        }

        // "no shot from this cell at that cell with this gun", kept for a second: raiders who hold a position ask again and again.
        // Only the misses are kept - a shot that was clear is always checked again before it is ordered
        private static readonly Dictionary<(int map, int from, int to, int gun), int> noShot = new Dictionary<(int, int, int, int), int>();
        public static int ShotChecks, ShotSkips;
        internal static void ResetForGame() { noShot.Clear(); focusOn.Clear(); focusTick = focusPlan = -1; }

        public static bool CanHit(Pawn shooter, Pawn d, Verb v)
        {
            Map map = shooter.Map;
            int now = Find.TickManager.TicksGame;
            var key = (map.uniqueID, map.cellIndices.CellToIndex(shooter.Position), map.cellIndices.CellToIndex(d.Position), v.EquipmentSource?.def.shortHash ?? 0);
            if (noShot.TryGetValue(key, out int t) && now - t >= 0 && now - t < 60) { ShotSkips++; return false; }
            ShotChecks++;
            if (v.CanHitTargetFrom(shooter.Position, d)) return true;
            if (noShot.Count > 4000) noShot.Clear();
            noShot[key] = now;
            return false;
        }

        public static bool Dangerous(Pawn d)
        {
            ThingDef w = d.equipment?.Primary?.def;
            if (w == null || !w.IsRangedWeapon) return false;
            VerbProperties v = w.Verbs.FirstOrDefault(x => !x.IsMeleeAttack);
            if (v == null) return false;
            return v.burstShotCount >= 8 || (v.defaultProjectile?.projectile?.explosionRadius ?? 0f) > 0f || (v.range >= 55f && v.burstShotCount <= 2);
        }

        /// <summary>The best defender this pawn can hit from where it stands (null if none).</summary>
        public static Pawn Best(Pawn shooter, AssaultPlan plan, Verb v, float radius = 60f)
        {
            return FirstHit(Suppression.Defenders(shooter.Map, plan.objective, radius), d => d.Position.DistanceTo(shooter.Position) <= v.verbProps.range, d => Score(shooter, d, plan), d => CanHit(shooter, d, v));
        }
    }

    /// <summary>
    /// Threat-priced advance (better than CAI's visibility-weighted region search for the nearest hostile, and than vanilla's
    /// straight chase): in the assault, a raider with no shot moves on the nearest defender along a route priced by the
    /// defenders' fire (ThreatPathing), never straight down a firing lane. Routes are shared by raiders in the same 4x4
    /// block heading for the same defender (300 ticks). Falls back to the vanilla chase if there is no route.
    /// </summary>
    public class JobGiver_HSKTAI_Advance : ThinkNode_JobGiver
    {
        public static int Advances;
        internal static readonly Dictionary<(int enemy, int gx, int gz), (List<IntVec3> wps, int tick)> routes = new Dictionary<(int, int, int), (List<IntVec3>, int)>();

        protected override Job TryGiveJob(Pawn pawn)
        {
            var s = TacticalAIMod.Settings;
            AssaultPlan plan = AssaultPlanner.PlanOf(pawn);
            if (!s.threatAdvance || plan == null || plan.phase != PlanPhase.Assault || !Competence.Knows(plan, Doctrine.ThreatAdvance)) return null;
            Map map = pawn.Map;
            var tm = MapComponent_TacticalAI.For(map)?.Threat;
            if (tm == null || tm.CompletedCycles == 0) return null;
            Pawn enemy = ShieldWall.NearestEnemy(pawn, 60f);
            if (enemy == null) return null;
            if (enemy.Position.DistanceTo(pawn.Position) <= 6f) return null;   // close: the fight nodes handle it
            int now = Find.TickManager.TicksGame;
            var key = (enemy.thingIDNumber, pawn.Position.x >> 2, pawn.Position.z >> 2);
            if (!routes.TryGetValue(key, out var r) || now - r.tick > 300 * Adaptive.Load)
            {
                if (routes.Count > 400) routes.Clear();
                IntVec3 goal = CellFinder.StandableCellNear(enemy.Position, map, 3f, c => c != enemy.Position && pawn.CanReach(c, PathEndMode.OnCell, Danger.Deadly));
                List<IntVec3> wps = null;
                if (goal.IsValid)
                    using (Competence.Perceive(plan, pawn.Position))
                    using (var customizer = new ThreatCustomizer(map, tm, s.routeCostPerFire * 0.5f, s.routeBaseCostInFire, s.funnelCellPenalty, s.safeFire))
                        if (ThreatPathing.TryFindRoute(map, pawn.Position, goal, customizer, out var nodes, out _)) wps = ThreatPathing.Waypoints(nodes, 4);
                r = (wps, now);
                routes[key] = r;
            }
            if (r.wps == null || r.wps.Count == 0) return null;
            // the next waypoint not yet reached
            IntVec3 next = r.wps.FirstOrDefault(w => w.DistanceTo(pawn.Position) > 3f && w.DistanceTo(enemy.Position) < pawn.Position.DistanceTo(enemy.Position));
            if (!next.IsValid || !pawn.CanReach(next, PathEndMode.OnCell, Danger.Deadly)) return null;
            if (Grenades.InDanger(plan, next) || Evasion.InIncoming(map, next)) return JobMaker.MakeJob(JobDefOf.Wait_Combat, 30, true);
            Job go = JobMaker.MakeJob(JobDefOf.Goto, next);
            go.locomotionUrgency = tm.FireAt(pawn.Position) > s.safeFire ? LocomotionUrgency.Sprint : LocomotionUrgency.Jog;
            go.expiryInterval = 120;
            go.checkOverrideOnExpire = true;
            Advances++;
            return go;
        }
    }
}
