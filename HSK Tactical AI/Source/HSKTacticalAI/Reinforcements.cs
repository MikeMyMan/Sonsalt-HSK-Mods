using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// Reinforcement waves (playtest 2026-12-18: "an initial unit attacks and if they think there is a chance reinforce their
    /// own attack with more and more units. As long as their local commander is alive. This is especially important for
    /// spacer level where they drop in").
    ///
    /// A raid of an Industrial-or-better faction (radio) whose commander is alive, unhurt enough to lead and still with
    /// the raid calls the next wave when it sees a chance:
    /// - not before reinforceFirstTicks after the raid was planned (the first unit probes), then at most every
    ///   reinforceIntervalTicks, at most reinforceMaxWaves waves;
    /// - a chance: the force ratio now is at least reinforceChanceRatio x the required odds (close enough that more men
    ///   tip it), or the defenders are already losing people (a quarter down) - and the raid is not withdrawing;
    /// - each wave is reinforceWaveShare of the raid's starting strength in points, all waves together at most
    ///   reinforceBudget x it.
    /// Spacer and better arrive by drop pod beside the raid's gathering point (out of the defenders' fire where the threat
    /// map says so); Industrial walk in from the edge the raid came from. The newcomers join the raid's lord and plan.
    /// The commander down, dead or gone: no further waves (Competence.CheckCommand marks the loss).
    /// </summary>
    public static class Reinforcements
    {
        public static int Waves, Pawns, Denied;
        public static string LastWhy = "";

        public static void Tick(Map map, Lord lord, AssaultPlan plan, List<Pawn> alive, int now)
        {
            var s = TacticalAIMod.Settings;
            if (!s.reinforcements || lord?.faction == null || map == null) return;
            // drop pods: the newcomers join the raid once they stand on the map
            if (plan.reinforcePending.Count > 0)
            {
                var landed = plan.reinforcePending.Where(p => p != null && p.Spawned && !p.Dead && p.Map == map).ToList();
                plan.reinforcePending.RemoveAll(p => p == null || p.Dead || p.Destroyed || landed.Contains(p));
                if (landed.Count > 0)
                {
                    lord.AddPawns(landed);
                    foreach (var p in landed) plan.members.Add(p);
                }
            }
            if (plan.phase != PlanPhase.Approach && plan.phase != PlanPhase.Assault) return;
            if (plan.mode == PlanMode.Scout || plan.mode == PlanMode.Sabotage || plan.mode == PlanMode.Standoff) return;
            if (lord.faction.def.techLevel < TechLevel.Industrial || !lord.faction.def.humanlikeFaction) return;
            if (plan.reinforceComing || plan.reinforceWaves >= s.reinforceMaxWaves) return;
            if (now - plan.createdTick < s.reinforceFirstTicks) return;
            if (plan.reinforceTick >= 0 && now - plan.reinforceTick < s.reinforceIntervalTicks) return;
            if (now - plan.reinforceCheckTick < 250) return;
            plan.reinforceCheckTick = now;

            // the local commander must be alive, with the raid and able to lead
            Pawn cmd = plan.competenceLeader;
            if (plan.commandLost || cmd == null || cmd.Dead || cmd.Downed || !cmd.Spawned || cmd.Map != map || cmd.GetLord() != lord) return;
            if (!Competence.Knows(plan, Doctrine.SupportFire)) return;   // a command that can coordinate fire can call for more men

            float required;
            float ratio = AssaultPlanner.ForceRatio(map, plan, alive, 1, out required);
            required *= Competence.OddsFactor(plan);
            int defStart = Math.Max(1, plan.defendersAtStart);
            int defNow = Suppression.Defenders(map, plan.objective, 40f).Count;
            bool defendersFalling = defNow <= defStart * 0.75f;
            bool closeEnough = required > 0f && ratio >= required * s.reinforceChanceRatio;
            if (!closeEnough && !defendersFalling) { LastWhy = "no chance (" + ratio.ToString("0.00") + " vs " + required.ToString("0.00") + ")"; return; }

            float startPts = plan.reinforceBasePoints > 0f ? plan.reinforceBasePoints : (plan.reinforceBasePoints = Mathf.Max(100f, plan.members.Sum(p => p.kindDef?.combatPower ?? 50f)));
            float left = startPts * s.reinforceBudget - plan.reinforcePoints;
            float pts = Mathf.Min(startPts * s.reinforceWaveShare, left);
            if (pts < 80f) { Denied++; return; }

            string why = defendersFalling ? "your defenders are falling" : "the odds are close (" + ratio.ToString("0.00") + " of " + required.ToString("0.00") + ")";
            LastWhy = why;
            try
            {
                var parms = new PawnGroupMakerParms
                {
                    groupKind = PawnGroupKindDefOf.Combat,
                    tile = map.Tile,
                    faction = lord.faction,
                    points = pts,
                    inhabitants = false,
                    generateFightersOnly = true,
                };
                // made one by one over the next seconds (GroupTrickle), then they arrive together
                plan.reinforceComing = GroupTrickle.Begin(map, parms, 200,
                    () => map.lordManager.lords.Contains(lord) && AssaultPlanner.Plans.TryGetValue(lord.loadID, out var still) && still == plan && (plan.phase == PlanPhase.Approach || plan.phase == PlanPhase.Assault) || (plan.reinforceComing = false),
                    pawns => Arrive(map, lord, plan, pawns, pts, why, cmd), "raid reinforcements");
                if (!plan.reinforceComing) Denied++;
            }
            catch (Exception e) { TaiLog.Caught("Reinforcements.Generate", e, lord); }
        }

        private static void Arrive(Map map, Lord lord, AssaultPlan plan, List<Pawn> pawns, float pts, string why, Pawn cmd)
        {
            int now = Find.TickManager.TicksGame;
            plan.reinforceComing = false;

            bool drop = lord.faction.def.techLevel >= TechLevel.Spacer;
            IntVec3 at = drop ? DropCell(map, plan) : EdgeCell(map, plan);
            if (!at.IsValid) { foreach (var p in pawns) p.Destroy(); Denied++; return; }
            if (drop)
            {
                DropPodUtility.DropThingsNear(at, map, pawns.Cast<Thing>(), 110, false, false, true, false, true, lord.faction);
                plan.reinforcePending.AddRange(pawns);   // they join when they land
            }
            else
            {
                foreach (var p in pawns) GenSpawn.Spawn(p, CellFinder.RandomClosewalkCellNear(at, map, 5), map);
                lord.AddPawns(pawns);
                foreach (var p in pawns) plan.members.Add(p);
            }
            plan.reinforceWaves++;
            plan.reinforceTick = now;
            plan.reinforcePoints += pts;
            Waves++;
            Pawns += pawns.Count;
            plan.capability += "; wave " + plan.reinforceWaves + ": " + pawns.Count + (drop ? " by drop pod" : " from the edge") + " (" + why + ")";
            if (TaiLog.Summary) TaiLog.Raid(plan, "reinforcement wave " + plan.reinforceWaves + ": " + pawns.Count + " raiders, " + Mathf.RoundToInt(pts) + " points, " + (drop ? "drop pods at " : "walk in at ") + at + " - " + why + "; commander " + cmd.LabelShort);
            if (!AILab.Active && Current.ProgramState == ProgramState.Playing)
                Messages.Message("HSKTAI_M_Reinforcements".Translate(lord.faction.Name, pawns.Count, cmd.LabelShort).ToString(),
                    new LookTargets(pawns), MessageTypeDefOf.ThreatBig, false);
        }

        /// <summary>Beside the raid's gathering point, on a cell with little of the defenders' fire.</summary>
        private static IntVec3 DropCell(Map map, AssaultPlan plan)
        {
            IntVec3 root = plan.gather.IsValid ? plan.gather : plan.objective;
            var tm = MapComponent_TacticalAI.For(map)?.Threat;
            bool haveThreat = tm != null && tm.CompletedCycles > 0;
            IntVec3 best = IntVec3.Invalid;
            float bestFire = float.MaxValue;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(root, 12f, true))
            {
                if (!c.InBounds(map) || !c.Standable(map) || c.Roofed(map) || !DropCellFinder.IsGoodDropSpot(c, map, false, true)) continue;
                float f = haveThreat ? tm.FireAt(c) : 0f;
                if (f < bestFire) { bestFire = f; best = c; if (f <= 0f) break; }
            }
            return best;
        }

        /// <summary>The edge the raid came from: the reachable edge cell nearest the gathering point.</summary>
        private static IntVec3 EdgeCell(Map map, AssaultPlan plan)
        {
            IntVec3 root = plan.gather.IsValid ? plan.gather : plan.objective;
            IntVec3 best = IntVec3.Invalid;
            float bd = float.MaxValue;
            foreach (IntVec3 c in CellRect.WholeMap(map).EdgeCells)
            {
                float d = c.DistanceToSquared(root);
                if (d >= bd || !c.Standable(map) || c.Fogged(map)) continue;
                if (!map.reachability.CanReach(c, root, Verse.AI.PathEndMode.OnCell, TraverseMode.PassDoors, Danger.Deadly)) continue;
                bd = d; best = c;
            }
            return best;
        }
    }
}
