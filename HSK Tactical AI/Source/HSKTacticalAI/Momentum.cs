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
    /// Targets of opportunity (0.5.0; the author: "we should always allow for targets of opportunity. If the raid goes
    /// very well and there's little to no resistance, the raiders should try to press on").
    ///
    /// One assessment per plan, "momentum", weighed again every pressOnCheckTicks (250) in the planner tick. The raid must
    /// be winning the exchange (AssaultPlanner.Winning: the defenders' share down is at least its own), and one of:
    ///  a) the defence has collapsed: pressOnDefendersDown (half) of the defenders remembered at planning are down or
    ///     gone, or none of them still standing holds a weapon (and nobody of the raid was hit in the last check interval -
    ///     turrets still count);
    ///  b) nobody of the raid has been hit or suppressed for pressOnQuietTicks (1500) while a third of it stands within
    ///     pressOnBaseCells (25) of the objective or has gone in. For a standoff, scouts and saboteurs, who keep away from
    ///     the base by design: for that long since they arrived;
    ///  c) the force ratio now is pressOnForceFactor (1.5) x what an assault needs, and the raid's own losses are under
    ///     half the withdrawal threshold. Only in the assault, or for a standoff / scouts / saboteurs that have been left
    ///     alone for pressOnQuietTicks - a strong raid still on its approach has proved nothing yet.
    /// Hysteresis: once gained, the thresholds are 20 % easier, and momentum is lost only after the conditions have failed
    /// for pressOnLoseTicks (750) - at once when the exchange turns against the raid. It runs for at most pressOnMaxTicks
    /// (20000) per raid; after that the usual reasons to leave apply again.
    ///
    /// While momentum is high the raid does not go home for: the plunder idle clock (while a colonist still stands), the
    /// vanilla "satisfied" exit, the ammunition rule, the standoff clock, a slaving raid's "enough captives" (the number
    /// is raised by pressOnCaptiveFactor), and a finished scouting or sabotage errand if it can turn into an assault.
    /// The combat-loss withdrawal and the H-hour strength check never ask: a raid that starts losing leaves as before.
    ///
    /// What it does instead:
    ///  - a standoff, scouts or saboteurs plan a walk-in or breach assault (AssaultPlanner.CommitToAssault, the normal
    ///    way-in planning: a killbox entrance it cannot get round is still refused) when the force ratio is at least
    ///    pressOnEscalateRatio x the required odds; a siege that has not assaulted yet does so now;
    ///  - in the assault, a raider with no shot and nobody to chase takes, in this order: people and animals in reach
    ///    (a downed colonist is carried off by factions that take captives, within the looters' lifetime cap; colonists
    ///    who are unarmed, not drafted or fleeing are attacked; livestock is killed); the defenders holed up - those he
    ///    can reach he goes after at any distance (the duty's own fight and advance nodes, with their grenades, smoke and
    ///    funnel caution), for those he cannot he breaks the door of their room; then the valuable buildings and fires;
    ///    loot last, with the "only when winning" rule lifted (it is winning) and the lifetime cap kept.
    ///  - never into fire: every target is refused while the threat map shows active fire on it (Plunder.Exposed), and a
    ///    chase whose way leads through a funnel that is held or still under fire is not started (HotWay).
    /// </summary>
    public static partial class Momentum
    {
        public static int Gained, Lost, Escalations, PressOnTicks, HeldExits, OpportunityJobs, CaptureJobs, DoorJobs, Chases, HotWays, SiegeAssaults;
        public static string LastWhy = "", LastLost = "";

        /// <summary>The raid has momentum now: it presses on.</summary>
        public static bool High(AssaultPlan plan) =>
            plan != null && plan.pressOn && (plan.phase == PlanPhase.Approach || plan.phase == PlanPhase.Assault) && TacticalAIMod.Settings.pressOn;

        /// <summary>A reason to go home that does not apply while the raid presses on. Counts for the Lab (HeldExits: planner
        /// ticks in which a raid would have left and did not).</summary>
        public static bool HoldsExit(AssaultPlan plan)
        {
            if (!High(plan)) return false;
            HeldExits++;
            return true;
        }

        /// <summary>The plunder idle clock: held only while a colonist still stands - with nobody left and nothing left to
        /// take there is nothing to press on to.</summary>
        public static bool HoldsIdleExit(Map map, AssaultPlan plan) =>
            High(plan) && Suppression.Defenders(map, plan.objective, 999f).Count > 0 && HoldsExit(plan);

        /// <summary>The standoff clock: held unless the planner has already answered that there is no way in.</summary>
        public static bool HoldsStandoff(AssaultPlan plan) => High(plan) && !plan.escalateNoWay && HoldsExit(plan);


        private static bool SmallGoal(AssaultPlan plan) =>
            plan.mode == PlanMode.Standoff || plan.mode == PlanMode.Scout || plan.mode == PlanMode.Sabotage;

        // ---------------- the assessment ----------------

        /// <summary>Planner tick (every 60 ticks per planned raid, approach and assault).</summary>
        public static void Tick(Map map, Lord lord, AssaultPlan plan, List<Pawn> alive, int now)
        {
            var s = TacticalAIMod.Settings;
            if ((plan.phase != PlanPhase.Approach && plan.phase != PlanPhase.Assault) || plan.mode == PlanMode.Siege) { plan.pressOn = false; return; }   // sieges: TickSieges
            if (!s.pressOn) { if (plan.pressOn) Lose(lord, plan, "switched off", false); return; }
            if (plan.pressOn) { plan.pressOnTicks += 60; PressOnTicks += 60; }
            if (plan.momentumCheckTick >= 0 && now - plan.momentumCheckTick < Mathf.Max(60, s.pressOnCheckTicks)) return;
            plan.momentumCheckTick = now;
            if (AtBase(plan, alive)) { if (plan.atBaseSince < 0) plan.atBaseSince = now; }
            else plan.atBaseSince = -1;
            if (plan.pressOn && plan.pressOnTicks >= s.pressOnMaxTicks) { Lose(lord, plan, "pressed on for " + plan.pressOnTicks + " ticks", false); return; }
            string why = Assess(map, lord, plan, alive, now, plan.pressOn, out bool turned);
            if (why != null)
            {
                plan.momentumFalseSince = -1;
                if (!plan.pressOn && plan.pressOnTicks < s.pressOnMaxTicks) Gain(lord, plan, why, now);
                else if (plan.pressOn) plan.momentumWhy = why;
                return;
            }
            if (!plan.pressOn) return;
            if (plan.momentumFalseSince < 0) plan.momentumFalseSince = now;
            if (turned) Lose(lord, plan, "the exchange turned", true);
            else if (now - plan.momentumFalseSince >= s.pressOnLoseTicks) Lose(lord, plan, "resistance again", true);
        }

        /// <summary>Why resistance is low, or null. `held`: momentum is on already (thresholds 20 % easier).</summary>
        private static string Assess(Map map, Lord lord, AssaultPlan plan, List<Pawn> alive, int now, bool held, out bool turned)
        {
            var s = TacticalAIMod.Settings;
            turned = false;
            if (alive.Count == 0) return null;
            if (!AssaultPlanner.Winning(lord, plan)) { turned = true; return null; }
            float slack = held ? 0.8f : 1f;
            bool underFire = plan.lastTakenFireTick >= 0 && now - plan.lastTakenFireTick < Mathf.Max(60, s.pressOnCheckTicks);
            // a) the defence has collapsed
            AssaultPlanner.DefenderLosses(plan, out int down, out int total);
            if (total > 0 && down > 0 && down >= total * s.pressOnDefendersDown * slack)
                return "defenders " + down + " of " + total + " down";
            if (!underFire && NoArmedDefender(plan))
                return total > 0 ? "no armed defender standing" : "nobody defends";
            // b) left alone at the base
            bool small = SmallGoal(plan);
            int quietFrom = small ? plan.createdTick : (plan.phase == PlanPhase.Assault ? plan.atBaseSince : -1);   // after H-hour only (t050: 4 of 18 gains came at the stack points with every defender up)
            if (quietFrom >= 0)
            {
                int since = Mathf.Max(quietFrom, plan.lastTakenFireTick);
                if (now - since >= s.pressOnQuietTicks * slack)
                {
                    // a standoff stands out of the defenders' fire by choice, so quiet there says nothing about the defence
                    // (Lab c050: a raid at 0.3:1 "pressed on" and its standoff clock was held). Only a standoff that is
                    // strong enough to escalate counts the quiet.
                    bool counts = true;
                    if (plan.mode == PlanMode.Standoff)
                    {
                        float sr = AssaultPlanner.ForceRatio(map, plan, alive, 1, out float sreq);
                        counts = sr >= sreq * Competence.OddsFactor(plan) * s.pressOnEscalateRatio;
                    }
                    if (counts) return "not fired on for " + (now - since) + " ticks " + (small ? "since arriving" : "at the base");
                }
            }
            // c) well over the odds an assault needs
            if (s.forceRatioCheck && s.pressOnForceFactor > 0f
                && (plan.phase == PlanPhase.Assault || (small && now - Mathf.Max(plan.createdTick, plan.lastTakenFireTick) >= s.pressOnQuietTicks * slack))
                && AssaultPlanner.LostShare(lord, plan) <= s.withdrawLossFraction * 0.5f)
            {
                float ratio = AssaultPlanner.ForceRatio(map, plan, alive, 1, out float required);
                required *= Competence.OddsFactor(plan);
                if (ratio >= required * s.pressOnForceFactor * slack)
                    return "force " + ratio.ToString("0.00") + " against " + required.ToString("0.00") + " needed";
            }
            return null;
        }

        /// <summary>A third of the standing raiders within pressOnBaseCells of the objective, or gone in.</summary>
        private static bool AtBase(AssaultPlan plan, List<Pawn> alive)
        {
            if (alive.Count == 0) return false;
            float r = TacticalAIMod.Settings.pressOnBaseCells;
            int n = 0;
            for (int i = 0; i < alive.Count; i++)
                if (alive[i].Position.DistanceTo(plan.objective) <= r || (plan.phase == PlanPhase.Assault && plan.entered.Contains(alive[i]))) n++;
            return n * 3 >= alive.Count;
        }

        /// <summary>None of the remembered defenders who still stand on the map holds a weapon (true when none stands).</summary>
        public static bool NoArmedDefender(AssaultPlan plan)
        {
            for (int i = 0; i < plan.defenders.Count; i++)
            {
                Pawn d = plan.defenders[i];
                if (d == null || d.Dead || d.Destroyed || d.Downed || !d.Spawned || d.Map != plan.map) continue;
                if (d.Faction != Faction.OfPlayer || d.IsPrisoner) continue;
                if (d.equipment?.Primary != null) return false;
            }
            return true;
        }

        private static void Gain(Lord lord, AssaultPlan plan, string why, int now)
        {
            plan.pressOn = true;
            plan.pressedOn = true;
            plan.pressOnBroken = false;
            plan.momentumGainTick = now;
            plan.momentumFalseSince = -1;
            plan.momentumWhy = why;
            plan.capability += "; presses on: " + why;
            Gained++;
            LastWhy = why;
            if (TaiLog.Summary) TaiLog.Momentum(plan, lord, "presses on (momentum gained): " + why);
        }

        private static void Lose(Lord lord, AssaultPlan plan, string why, bool broken)
        {
            plan.pressOn = false;
            plan.momentumFalseSince = -1;
            if (broken) plan.pressOnBroken = true;
            plan.capability += "; stops pressing on: " + why;
            Lost++;
            LastLost = why;
            if (TaiLog.Summary) TaiLog.Momentum(plan, lord, "stops pressing on (momentum lost" + (broken ? ", the defence came back" : "") + "): " + why);
        }

        // ---------------- escalation ----------------

        /// <summary>
        /// A standoff, a scouting party or saboteurs with momentum: plan the assault, if the force ratio supports it
        /// (pressOnEscalateRatio x the required odds; a command that does not weigh odds just goes). A try that finds no
        /// way in is not repeated before standoffReassessTicks. `atOnce`: the errand is done, the raid would leave - no waiting.
        /// </summary>
        public static bool TryEscalate(Map map, Lord lord, AssaultPlan plan, List<Pawn> alive, int now, bool atOnce = false)
        {
            var s = TacticalAIMod.Settings;
            if (!High(plan) || plan.phase != PlanPhase.Approach || !SmallGoal(plan) || alive.Count == 0) return false;
            int wait = Mathf.Max(1000, s.standoffReassessTicks);
            if (plan.escalateTryTick >= 0 && now - plan.escalateTryTick < (atOnce ? 250 : wait)) return false;
            plan.escalateTryTick = now;
            float ratio = AssaultPlanner.ForceRatio(map, plan, alive, 1, out float required);
            required *= Competence.OddsFactor(plan);
            plan.forceRatio = ratio;
            plan.requiredRatio = required;
            float needed = required * s.pressOnEscalateRatio;
            if (s.forceRatioCheck && Competence.Knows(plan, Doctrine.ForceCheck) && ratio < needed) return false;
            // a small party (scouts, saboteurs) of a human-wave faction does not charge a base alone: the wave is the whole
            // raid, not three scouts (Lab scout_pirate_s1: 3 Neanderthal scouts pressed on against 8 colonists at 0.01)
            if (plan.wave && ratio < needed) return false;
            PlanMode was = plan.mode;
            if (!AssaultPlanner.CommitToAssault(map, lord, plan, alive, now, ratio, needed))
            {
                plan.escalateNoWay = true;
                if (TaiLog.Detailed) TaiLog.RaidDetail(plan, "would press on (" + plan.momentumWhy + ") but finds no way in");
                return false;
            }
            plan.escalateNoWay = false;
            plan.escalations++;
            Escalations++;
            if (TaiLog.Summary) TaiLog.Momentum(plan, lord, "presses on (escalation #" + plan.escalations + "): " + was.ToString().ToLowerInvariant() + " becomes an assault, " + plan.mode
                + "; " + plan.momentumWhy + "; force " + ratio.ToString("0.00") + " vs " + needed.ToString("0.00") + " needed");
            return true;
        }

        /// <summary>
        /// Sieges (the plan handed its raid to a siege lord): when the defence collapses - half of the remembered defenders
        /// down, or none of them armed - and the besiegers are strong enough for an assault, they assault now instead of
        /// shelling on. The siege's own vanilla transition is used (its "no artillery" memo), so the planner's hook plans
        /// the assault like any other. Once per siege.
        /// </summary>
        public static void TickSieges(Map map, int now)
        {
            var s = TacticalAIMod.Settings;
            if (!s.pressOn) return;
            foreach (var plan in AssaultPlanner.Plans.Values)
            {
                if (plan.siegeLordId < 0 || plan.siegeEscalated || plan.map != map || plan.mode != PlanMode.Siege) continue;
                if (plan.momentumCheckTick >= 0 && now - plan.momentumCheckTick < Mathf.Max(60, s.pressOnCheckTicks)) continue;
                plan.momentumCheckTick = now;
                Lord lord = null;
                foreach (Lord l in map.lordManager.lords) if (l.loadID == plan.siegeLordId) { lord = l; break; }
                if (lord == null) { plan.siegeEscalated = true; continue; }
                if (!(lord.CurLordToil is LordToil_Siege)) continue;   // still travelling, or assaulting already
                AssaultPlanner.DefenderLosses(plan, out int down, out int total);
                string why = total > 0 && down > 0 && down >= total * s.pressOnDefendersDown ? "defenders " + down + " of " + total + " down"
                           : NoArmedDefender(plan) ? "no armed defender standing" : null;
                // the odds are weighed for the "softened" check only after the softening time, about every 1250 ticks
                if (why == null && (lord.ticksInToil < s.siegeSoftenTicks || now % 1250 >= Mathf.Max(60, s.pressOnCheckTicks))) continue;
                var alive = lord.ownedPawns.Where(p => p.Spawned && !p.Downed).ToList();
                if (alive.Count == 0) continue;
                float ratio = AssaultPlanner.ForceRatio(map, plan, alive, 1, out float required);
                required *= Competence.OddsFactor(plan);
                // softened (playtest 2026-12-18: "Once the target has been softened, there should actually be an attempt to breach
                // again, especially if you have overwhelming force"): after siegeSoftenTicks of shelling, the odds are weighed
                // again with what the shells did (turrets gone, colonists hurt) - at siegeAssaultRatio of the required, assault
                if (why == null && lord.ticksInToil >= s.siegeSoftenTicks && required > 0f && ratio >= required * s.siegeAssaultRatio)
                    why = "softened: odds now " + ratio.ToString("0.00") + " of " + required.ToString("0.00") + " after " + (lord.ticksInToil / 2500) + " h of shelling";
                if (why == null) continue;
                if (s.forceRatioCheck && ratio < required * s.pressOnEscalateRatio) continue;
                plan.siegeEscalated = true;
                TaiLog.OwnTransition = true;   // this transition is the mod's own: not a "vanilla transition" line
                try { lord.ReceiveMemo("NoArtillery"); }
                catch (Exception e) { TaiLog.Caught("Momentum.TickSieges (sending a siege into its assault)", e, plan.lordId, error: true); continue; }
                finally { TaiLog.OwnTransition = false; }
                if (lord.CurLordToil is LordToil_Siege) continue;   // this siege has no such transition: it goes on as it was
                plan.pressedOn = true;
                plan.escalations++;
                Escalations++;
                SiegeAssaults++;
                Gained++;
                LastWhy = why;
                if (TaiLog.Summary) TaiLog.Momentum(plan, lord, "presses on (escalation #" + plan.escalations + "): siege becomes an assault, " + why + "; force " + ratio.ToString("0.00") + " vs " + (required * s.pressOnEscalateRatio).ToString("0.00") + " needed");
            }
        }
    }
}
