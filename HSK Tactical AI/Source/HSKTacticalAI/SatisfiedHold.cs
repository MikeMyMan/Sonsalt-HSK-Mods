using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// Vanilla "raiders satisfied, leaving" (Trigger_FractionColonyDamageTaken: building damage past 25-35 % of the colony's,
    /// min 900) - held off while a planned assault is running and going well (playtest, 2026-10-24: "take it when the
    /// assault stalls, after it has run a while, or once the defenders are down"). vg2: plunder during breach prep did the
    /// damage, and every village raid left just as its breach opened.
    /// - held: a Breach / Walk plan in its approach (the assault is being prepared, up to satisfiedPrepMaxTicks), or in
    ///   its assault while it makes progress;
    /// - released: the assault has run satisfiedAssaultTicks; it stalls (no defender down and no breach opened for
    ///   satisfiedStallTicks, or satisfiedLossShare of the raiders at H-hour lost); no defender left standing; withdrawal.
    /// - our own walls-and-doors damage never counts (the breach is the means, not the goal). Up to 0.4.1 plunder, arson
    ///   and wrecking did, so a raid that had burnt and wrecked its fill left the moment the hold was released. 0.5.0
    ///   (satisfiedCreditAll): while the hold is on, all damage to the colony is kept out of the count, so "satisfied"
    ///   measures what the raid does after the hold has let go.
    /// 0.5.0 also holds two more vanilla exits of the assault while a plan is in its approach or assault and a defender
    /// still stands (VanillaExitHold): "valuables nearby, start stealing" and "a kidnap victim is nearby". Both fire when
    /// no raider was harmed for 300 ticks - a raid waiting in dead ground for its breach qualifies - and take the lord out
    /// of its assault toil for good. Trigger_TicksPassed (the vanilla give-up timer) is not touched.
    /// </summary>
    public static class SatisfiedHold
    {
        public static int HeldTicks, Releases;
        public static string LastRelease = "";

        /// <summary>
        /// Damage to the colony during a planned assault on this map, credited to the plan (and so kept out of vanilla's
        /// "satisfied" count): walls and doors always; anything else of the player's while the hold is on (0.5.0).
        /// </summary>
        public static void WallDamage(Thing t, float amount)
        {
            if (amount <= 0f || t?.Map == null || t.Faction != Faction.OfPlayer) return;
            if (AssaultPlanner.Plans.Count == 0) return;
            bool wall = t is Building b && (b.def == ThingDefOf.Wall || b.def.IsDoor || (b.def.passability == Traversability.Impassable && b.def.building != null && !b.def.building.isNaturalRock));
            var s = TacticalAIMod.Settings;
            if (!wall && (s == null || !s.satisfiedCreditAll || !s.satisfiedHold)) return;
            foreach (var plan in AssaultPlanner.Plans.Values)
            {
                if ((plan.mode != PlanMode.Breach && plan.mode != PlanMode.Walk) || plan.phase == PlanPhase.Withdraw) continue;
                if (!wall && ((plan.phase != PlanPhase.Approach && plan.phase != PlanPhase.Assault) || plan.satReleased)) continue;
                foreach (var m in plan.members) { if (m.MapHeld == t.Map) plan.wallDamage += amount; break; }
            }
        }

        /// <summary>True: keep the raid from leaving satisfied this tick.</summary>
        public static bool Hold(Lord lord, AssaultPlan plan, int now)
        {
            var s = TacticalAIMod.Settings;
            if (!s.satisfiedHold) return false;
            // pressing on (Momentum) holds the exit in every plan mode (Lab t041: sabotage raids left "satisfied" by their own
            // fires, unopposed, before they could escalate)
            if (Momentum.High(plan)) return true;
            if (plan.mode != PlanMode.Breach && plan.mode != PlanMode.Walk) return false;
            if (plan.phase == PlanPhase.Approach) return now - plan.ApproachStart <= s.satisfiedPrepMaxTicks || Release(plan, "prep took too long");
            if (plan.phase != PlanPhase.Assault || plan.hHourTick < 0) return false;
            // pressing on (Momentum, 0.5.0): little or no resistance - the raid is not "satisfied" yet, also after the hold
            // has let go once. Momentum has its own time limit (pressOnMaxTicks).
            if (Momentum.High(plan)) return true;
            if (plan.satReleased) return false;
            // the clock and the losses release a raid only while it is not winning (cp5 village: 6 raiders against the last
            // defender left "satisfied" and kidnapped and looted under his fire); a hard cap at 3x the assault time
            if (now - plan.hHourTick > s.satisfiedAssaultTicks * 3) return Release(plan, "assault ran " + (s.satisfiedAssaultTicks * 3) + " ticks");
            if (now - plan.hHourTick > s.satisfiedAssaultTicks && !plan.satWinning) return Release(plan, "assault ran " + s.satisfiedAssaultTicks + " ticks");
            // progress, every 60 ticks: a defender fewer standing, a breach more open
            if (plan.satCheckTick < 0 || now - plan.satCheckTick >= 60)
            {
                plan.satCheckTick = now;
                int defs = Suppression.Defenders(lord.Map, plan.objective, 60f).Count;
                if (defs == 0) return Release(plan, "defenders down");
                int open = 0;
                foreach (var bp in plan.breaches) if (bp.WallsGone) open++;
                if (plan.satProgressTick < 0 || defs < plan.satDefenders || open > plan.satOpen) plan.satProgressTick = now;
                plan.satDefenders = defs;
                plan.satOpen = open;
                int alive = 0;
                foreach (var m in plan.members) if (m.Spawned && !m.Dead && !m.Downed) alive++;
                plan.satWinning = alive >= defs * 3 && now - plan.satProgressTick <= s.satisfiedStallTicks;
                if (plan.aliveAtHHour > 0 && !plan.satWinning && AssaultPlanner.LostSinceHHour(lord, plan, s.satisfiedLossShare)) return Release(plan, "losses since H-hour (" + alive + " of " + plan.aliveAtHHour + " standing)");
            }
            if (now - plan.satProgressTick > s.satisfiedStallTicks) return Release(plan, "stalled " + s.satisfiedStallTicks + " ticks");
            return true;
        }

        private static bool Release(AssaultPlan plan, string why)
        {
            if (!plan.satReleased)
            {
                plan.satReleased = true;
                Releases++;
                LastRelease = why;
                plan.capability += "; satisfied exit allowed: " + why;
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(Trigger_FractionColonyDamageTaken), nameof(Trigger_FractionColonyDamageTaken.ActivateOn))]
    public static class Patch_SatisfiedHold
    {
        public static bool Prefix(Trigger_FractionColonyDamageTaken __instance, Lord lord, TriggerSignal signal, ref bool __result)
        {
            if (signal.type != TriggerSignalType.Tick || lord?.Map == null) return true;
            if (!(__instance.data is TriggerData_FractionColonyDamageTaken d)) return true;
            if (!AssaultPlanner.Plans.TryGetValue(lord.loadID, out var plan)) return true;
            // our breach damage moves the baseline: it never counts towards "satisfied"
            if (plan.wallDamage > plan.wallDamageCredited)
            {
                d.startColonyDamage += plan.wallDamage - plan.wallDamageCredited;
                plan.wallDamageCredited = plan.wallDamage;
            }
            if (!SatisfiedHold.Hold(lord, plan, Find.TickManager.TicksGame)) return true;
            SatisfiedHold.HeldTicks++;
            __result = false;
            return false;
        }
    }

    /// <summary>
    /// Vanilla's "start stealing" and "start kidnapping" transitions of the assault (LordJob_AssaultColony) wait while a
    /// plan is in its approach or assault and a defender still stands (0.5.0). A raid with nobody left to fight is let go:
    /// it has won, and stealing and kidnapping is how it leaves.
    /// </summary>
    public static class VanillaExitHold
    {
        public static int Held;

        /// <summary>Harmony prefix body: false (and __result false) = the trigger does not fire this tick.</summary>
        public static bool Prefix(Lord lord, TriggerSignal signal, ref bool __result)
        {
            // the vanilla triggers only look every 120 ticks; the rest of the time they answer false themselves
            if (signal.type != TriggerSignalType.Tick || Find.TickManager.TicksGame % 120 != 0 || lord?.Map == null) return true;
            var s = TacticalAIMod.Settings;
            if (s == null || !s.holdVanillaExits) return true;
            if (!AssaultPlanner.Plans.TryGetValue(lord.loadID, out var plan)) return true;
            if (plan.phase != PlanPhase.Approach && plan.phase != PlanPhase.Assault) return true;
            if (Suppression.Defenders(lord.Map, plan.objective, 999f).Count == 0) return true;   // nobody left to fight
            Held++;
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(Trigger_HighValueThingsAround), nameof(Trigger_HighValueThingsAround.ActivateOn))]
    public static class Patch_HoldStealTrigger
    {
        public static bool Prefix(Lord lord, TriggerSignal signal, ref bool __result) => VanillaExitHold.Prefix(lord, signal, ref __result);
    }

    [HarmonyPatch(typeof(Trigger_KidnapVictimPresent), nameof(Trigger_KidnapVictimPresent.ActivateOn))]
    public static class Patch_HoldKidnapTrigger
    {
        public static bool Prefix(Lord lord, TriggerSignal signal, ref bool __result) => VanillaExitHold.Prefix(lord, signal, ref __result);
    }

    [HarmonyPatch(typeof(DamageWatcher), "Notify_DamageTaken")]
    public static class Patch_SatisfiedWallDamage
    {
        public static void Postfix(Thing __0, float __1) => SatisfiedHold.WallDamage(__0, __1);
    }
}
