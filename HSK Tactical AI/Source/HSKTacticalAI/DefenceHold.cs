using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// NPC base defence, step 1: hold instead of charging out blindly (playtest 2026-12-18, plan_defence.md).
    ///
    /// Vanilla's LordJob_DefendBase sends every defender out at the attackers (LordToil_AssaultColony) on the first of:
    /// 20% of them lost, a 40% chance each time one is hurt, 3% every 2500 ticks, a timer, the player harming one of their
    /// buildings (40%). In the Lab (assaultbase) the defenders of tribal, Medieval and pirate bases charged within 6-30 s and
    /// were shot down in the open by an 8-man squad that lost one man.
    ///
    /// Now the defenders weigh the odds as the raiders do (ForceEstimate: their able pawns and ready turrets against the
    /// attackers' pawns within 80 cells of the base): below defenceCounterRatio (1.5) they hold the base - those charge
    /// triggers do nothing - and only at or above it do they counterattack. Hunger, a psycast clamor and the player
    /// becoming an enemy still work as before. Human-wave factions and commands that do not weigh odds (no ForceCheck
    /// doctrine) charge as in vanilla. (DefendBase lords only defend their own base or site; raids are never DefendBase.)
    /// </summary>
    public static class DefenceHold
    {
        public static int Held, Counterattacks;
        public static string LastWhy = "";
        private static readonly Dictionary<int, (int tick, bool hold)> cache = new Dictionary<int, (int, bool)>();
        private static readonly HashSet<int> counterLogged = new HashSet<int>();

        public static void ResetForGame() { cache.Clear(); counterLogged.Clear(); }

        private static bool Applies(Lord lord)
        {
            if (lord == null || !DefenceLords.MayCharge(lord)) return false;   // every lord of the map asks, several times a tick
            var s = TacticalAIMod.Settings;
            return s != null && s.defenceHold && lord?.faction != null && DefenceLords.MayCharge(lord) && lord.CurLordToil is LordToil_DefendBase
                   && lord.Map != null && lord.faction.HostileTo(Faction.OfPlayer)   // DefendBase is only a base or site defending its own ground (the Lab builds one on its home map)
                   && !Temperament.IsWave(lord.faction) && Competence.KnowsLord(lord, Doctrine.ForceCheck);
        }

        /// <summary>Should this defence hold (the charge trigger does nothing)? Re-weighed every 250 ticks per lord.</summary>
        public static bool Hold(Lord lord)
        {
            // a walled town: nobody runs out into the open while the wall stands
            if (lord?.faction != null && lord.Map != null && TacticalAIMod.Settings?.defenceHold == true && lord.CurLordToil is LordToil_DefendBase && DefenceLords.MayCharge(lord)
                && lord.faction.HostileTo(Faction.OfPlayer) && !Temperament.IsWave(lord.faction) && TownWall.Walled(lord.Map, lord.faction)) return true;
            if (!Applies(lord)) return false;
            int now = Find.TickManager.TicksGame;
            if (cache.TryGetValue(lord.loadID, out var c) && now - c.tick < 250) return c.hold;
            var s = TacticalAIMod.Settings;
            Map map = lord.Map;
            IntVec3 center = lord.CurLordToil.FlagLoc;
            float def = 0f;
            foreach (Pawn p in lord.ownedPawns) if (p.Spawned && !p.Downed && !p.Dead) def += ForceEstimate.PawnScore(p);
            foreach (Building b in map.listerBuildings.allBuildingsNonColonist)
                if (b is Building_Turret t && t.Faction == lord.faction && ForceEstimate.TurretReady(t)) def += ForceEstimate.TurretScore(t);
            float att = 0f;
            foreach (Pawn p in map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
                if (!p.Downed && !p.Dead && (p.RaceProps.Humanlike || p.RaceProps.IsMechanoid) && (!center.IsValid || p.Position.DistanceTo(center) <= 80f))
                    att += ForceEstimate.PawnScore(p);
            float ratio = att > 0f ? def / att : 99f;
            // nobody near enough to counterattack: hold (full_base Lab run: "defence 772 vs attackers 0 -> may counterattack",
            // then a random charge trigger sent the whole base out at a squad still 60+ cells away)
            bool hold = att <= 0f || ratio < s.defenceCounterRatio;
            cache[lord.loadID] = (now, hold);
            LastWhy = "defence " + def.ToString("0") + " vs attackers " + att.ToString("0") + " = " + ratio.ToString("0.00") + (hold ? " -> hold" : " -> may counterattack");
            if (!hold && counterLogged.Add(lord.loadID)) { Counterattacks++; if (TaiLog.Summary) TaiLog.Msg(lord.faction.Name + " defenders: " + LastWhy); }
            return hold;
        }

        internal static bool Prefix(Lord lord, ref bool __result)
        {
            long t0 = Perf.Start();
            try { if (Hold(lord)) { Held++; __result = false; return false; } }
            catch (Exception e) { TaiLog.Caught("DefenceHold", e); }
            finally { Perf.Stop("base.hold", t0); }
            return true;
        }
    }

    [HarmonyPatch(typeof(Trigger_PawnHarmed), nameof(Trigger_PawnHarmed.ActivateOn))]
    public static class Patch_DefenceHoldHarmed { public static bool Prefix(Lord lord, ref bool __result) => DefenceHold.Prefix(lord, ref __result); }

    [HarmonyPatch(typeof(Trigger_FractionPawnsLost), nameof(Trigger_FractionPawnsLost.ActivateOn))]
    public static class Patch_DefenceHoldLost { public static bool Prefix(Lord lord, ref bool __result) => DefenceHold.Prefix(lord, ref __result); }

    [HarmonyPatch(typeof(Trigger_ChanceOnTickInterval), nameof(Trigger_ChanceOnTickInterval.ActivateOn))]
    public static class Patch_DefenceHoldChance { public static bool Prefix(Lord lord, ref bool __result) => DefenceHold.Prefix(lord, ref __result); }

    [HarmonyPatch(typeof(Trigger_ChanceOnPlayerHarmNPCBuilding), nameof(Trigger_ChanceOnPlayerHarmNPCBuilding.ActivateOn))]
    public static class Patch_DefenceHoldBuilding { public static bool Prefix(Lord lord, ref bool __result) => DefenceHold.Prefix(lord, ref __result); }

    [HarmonyPatch(typeof(Trigger_TicksPassed), nameof(Trigger_TicksPassed.ActivateOn))]
    public static class Patch_DefenceHoldTimer
    {
        public static bool Prefix(Lord lord, TriggerSignal signal, ref bool __result)
        {
            if (signal.type != TriggerSignalType.Tick || !DefenceLords.MayCharge(lord)) return true;
            return DefenceHold.Prefix(lord, ref __result);
        }
    }
}
