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
    /// A siege digs in while it is supplied (playtest 2026-12-18: "Once there's a good siege position established, the
    /// attackers should dig in as long as they have rations and means to continue fighting").
    ///
    /// Vanilla's siege (LordJob_Siege) turns into its assault on the first of: no builders, no artillery, an 8% chance each
    /// time one of the besiegers is hurt (Trigger_PawnHarmed 0.08), 30% of them lost, or 1.5-3 days. The harm roll ends
    /// most sieges within the first shelling duel, and the assault then walks into the defences (Lab tech2_spa_vs_ind: a
    /// Brotherhood siege assaulted an industrial castle and lost 10 of 11).
    ///
    /// While the camp has rations (food within 20 cells of the siege centre or in the besiegers' packs: at least
    /// siegeRationsPerPawn nutrition each) and artillery standing, the harm roll and the clock do not start the assault,
    /// and losses only do from siegeHoldLossFraction (0.5). After siegeMaxDays (5) the clock counts again. No builders, no
    /// artillery, the defence collapsing (Momentum.TickSieges) or the rations running out still start it as before.
    ///
    /// Leaving: a siege lord whose pawns leave the map wrecks its artillery (the nearest able besieger within 40 cells,
    /// Wreck job as for crew guns) instead of leaving it standing as loot.
    /// </summary>
    public static class SiegeDigIn
    {
        public static int HarmRollsHeld, ClockHeld, LossesHeld, ArtilleryWrecked, ArtilleryLeft;
        private static readonly Dictionary<Thing, int> wreckTries = new Dictionary<Thing, int>();

        private static readonly Dictionary<int, (int tick, bool ok)> suppliedCache = new Dictionary<int, (int, bool)>();
        public static void ResetForGame() { wreckTries.Clear(); suppliedCache.Clear(); }

        /// <summary>Supplied, re-read every 250 ticks per lord (the triggers ask every tick).</summary>
        private static bool SuppliedCached(Lord lord)
        {
            int now = Find.TickManager.TicksGame;
            if (suppliedCache.TryGetValue(lord.loadID, out var c) && now - c.tick < 250) return c.ok;
            bool ok = Supplied(lord, out _);
            suppliedCache[lord.loadID] = (now, ok);
            return ok;
        }

        private static bool Applies(Lord lord)
        {
            var s = TacticalAIMod.Settings;
            return s != null && s.siegeDigIn && lord?.faction != null && lord.LordJob is LordJob_Siege && lord.CurLordToil is LordToil_Siege
                   && lord.Map != null && lord.Map.IsPlayerHome && lord.faction.HostileTo(Faction.OfPlayer);
        }

        /// <summary>Rations and artillery: the camp can go on.</summary>
        public static bool Supplied(Lord lord, out string why)
        {
            var s = TacticalAIMod.Settings;
            why = "";
            var toil = lord.CurLordToil as LordToil_Siege;
            IntVec3 center = (toil?.data as LordToilData_Siege)?.siegeCenter ?? IntVec3.Invalid;
            Map map = lord.Map;
            if (!center.IsValid || map == null) { why = "no camp"; return false; }
            if (!lord.ownedBuildings.Any(b => b.Spawned && b.def.building?.turretGunDef != null)) { why = "no artillery"; return false; }
            int people = lord.ownedPawns.Count(p => !p.Dead && p.RaceProps.Humanlike);
            if (people == 0) { why = "nobody"; return false; }
            float food = 0f;
            foreach (Thing t in map.listerThings.ThingsInGroup(ThingRequestGroup.FoodSourceNotPlantOrTree))
            {
                if (!t.Spawned || t.Position.DistanceToSquared(center) > 400 || !t.def.IsNutritionGivingIngestible || t.def.IsDrug || t is Pawn || t is Corpse) continue;
                food += t.GetStatValue(StatDefOf.Nutrition) * t.stackCount;
            }
            foreach (Pawn p in lord.ownedPawns)
                if (p.inventory?.innerContainer != null)
                    foreach (Thing t in p.inventory.innerContainer)
                        if (t.def.IsNutritionGivingIngestible && !t.def.IsDrug) food += t.GetStatValue(StatDefOf.Nutrition) * t.stackCount;
            if (food < people * s.siegeRationsPerPawn) { why = "rations " + food.ToString("0.0") + " for " + people; return false; }
            why = "rations " + food.ToString("0.0") + " for " + people;
            return true;
        }

        public static bool HoldHarm(Lord lord) => Applies(lord) && SuppliedCached(lord);

        public static bool HoldClock(Lord lord) =>
            Applies(lord) && lord.ticksInToil < TacticalAIMod.Settings.siegeMaxDays * 60000f && SuppliedCached(lord);

        public static bool HoldLosses(Lord lord)
        {
            if (!Applies(lord) || !SuppliedCached(lord)) return false;
            float lost = lord.numPawnsEverGained > 0 ? (float)lord.numPawnsLostViolently / lord.numPawnsEverGained : 0f;
            return lost < TacticalAIMod.Settings.siegeHoldLossFraction;
        }

        /// <summary>Every 60 ticks: siege lords whose pawns leave wreck the artillery they built.</summary>
        public static void TickLeavingArtillery(Map map)
        {
            var s = TacticalAIMod.Settings;
            if (s == null || !s.siegeDigIn || map?.lordManager == null) return;
            foreach (Lord lord in map.lordManager.lords)
            {
                if (!(lord.LordJob is LordJob_Siege) || lord.faction == null || !lord.faction.HostileTo(Faction.OfPlayer)) continue;
                if (!lord.ownedPawns.Any(p => p.Spawned && !p.Downed && CrewWeapons.Leaving(p))) continue;
                foreach (Building b in lord.ownedBuildings.ToList())
                {
                    if (!b.Spawned || b.def.building?.turretGunDef == null) continue;
                    wreckTries.TryGetValue(b, out int tries);
                    if (lord.ownedPawns.Any(p => p.CurJobDef == TAI_DefOf.HSKTAI_WreckCSW && p.CurJob.targetA.Thing == b)) continue;   // under way
                    if (tries >= 3) continue;
                    Pawn who = lord.ownedPawns.Where(p => p.Spawned && !p.Downed && !p.Dead && !p.InMentalState && p.RaceProps.Humanlike
                                                          && p.Position.DistanceTo(b.Position) <= 40f && p.CanReach(b, PathEndMode.Touch, Danger.Deadly))
                                              .OrderBy(p => p.Position.DistanceToSquared(b.Position)).FirstOrDefault();
                    if (who == null) { if (tries == 0) ArtilleryLeft++; wreckTries[b] = 3; continue; }
                    wreckTries[b] = tries + 1;
                    Job j = JobMaker.MakeJob(TAI_DefOf.HSKTAI_WreckCSW, b);
                    j.locomotionUrgency = LocomotionUrgency.Jog;
                    who.jobs.StartJob(j, JobCondition.InterruptForced, null, false, true);
                    if (TaiLog.Summary) TaiLog.Msg("siege leaving: " + who.LabelShort + " wrecks " + b.LabelShort + " (" + lord.faction.Name + ")");
                }
            }
        }

        /// <summary>CrewWeapons.WreckDone counts crew guns; siege artillery is counted here.</summary>
        public static void NoteWrecked(Thing gun)
        {
            if (gun is Building b && b.GetLord() is Lord l && l.LordJob is LordJob_Siege) ArtilleryWrecked++;
        }
    }

    [HarmonyPatch(typeof(Trigger_PawnHarmed), nameof(Trigger_PawnHarmed.ActivateOn))]
    public static class Patch_SiegeHarmRoll
    {
        public static bool Prefix(Lord lord, ref bool __result)
        {
            try { if (SiegeDigIn.HoldHarm(lord)) { SiegeDigIn.HarmRollsHeld++; __result = false; return false; } }
            catch (Exception e) { TaiLog.Caught("SiegeDigIn (harm roll)", e); }
            return true;
        }
    }

    [HarmonyPatch(typeof(Trigger_TicksPassed), nameof(Trigger_TicksPassed.ActivateOn))]
    public static class Patch_SiegeClock
    {
        public static bool Prefix(Lord lord, TriggerSignal signal, ref bool __result)
        {
            if (signal.type != TriggerSignalType.Tick || !(lord?.LordJob is LordJob_Siege)) return true;
            // while dug in the clock stands still (its own count is not advanced)
            try { if (SiegeDigIn.HoldClock(lord)) { SiegeDigIn.ClockHeld++; __result = false; return false; } }
            catch (Exception e) { TaiLog.Caught("SiegeDigIn (clock)", e); }
            return true;
        }
    }

    [HarmonyPatch(typeof(Trigger_FractionPawnsLost), nameof(Trigger_FractionPawnsLost.ActivateOn))]
    public static class Patch_SiegeLosses
    {
        public static bool Prefix(Lord lord, ref bool __result)
        {
            try { if (SiegeDigIn.HoldLosses(lord)) { SiegeDigIn.LossesHeld++; __result = false; return false; } }
            catch (Exception e) { TaiLog.Caught("SiegeDigIn (losses)", e); }
            return true;
        }
    }
}
