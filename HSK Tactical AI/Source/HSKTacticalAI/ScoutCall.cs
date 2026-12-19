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
    /// Scouts call in the raid (playtest 2026-12-18: "a scout appears on a map or a small group of scouts, and when they are
    /// satisfied ... they then call in the reinforcements, which also means that if the scouts are being driven off the
    /// map quickly, the reinforcements will not come ... it will be a full raid, either a siege raid or an attack raid ...
    /// sized ... a 3-to-1 or 5-to-1 advantage").
    ///
    /// A scouting party that has watched long enough (RaidGoals: scoutObserveTicks) without being hurt or losing a man, with
    /// its leader alive and with it, calls the main raid instead of going home:
    /// - size: the scouts measured the defence (the planner's force estimate: colonists who can fight, their gear, the
    ///   turrets ready, cover). The raid is sized to scoutCallRatio (3:1) of it, scoutCallFortifiedRatio (5:1) against a
    ///   fortified base (2+ turrets ready, or walls around the objective), in raid points scaled from the scouts' own
    ///   points-per-strength, between the scouts' points and scoutCallPointsFactor (1.5) x the storyteller's raid points now;
    /// - what to bring: the faction's memory gets the scouts' report at once - intel, and the turrets seen (the learned
    ///   anti-turret kit, HE crew gun) - so the main raid plans and equips for this base;
    /// - siege or assault: the main raid's own planner decides with that strength and intel (too strong a base: siege);
    /// - arrival: after scoutCallDelayTicks (1500; Spacer factions by drop pod after half that), from the scouts' edge;
    /// - the scouts stay at their posts until it arrives, then go home with their report.
    /// Neolithic factions have no way to call (no radio, no runners fast enough): they go home as before. A party that is
    /// driven off (hurt, a man lost) never calls - no raid follows.
    /// </summary>
    public static class ScoutCall
    {
        public static int Calls, Denied, Arrived;
        internal static readonly Dictionary<int, int> calledUntil = new Dictionary<int, int>();   // faction -> tick until which a raid of it is the called one

        /// <summary>The raid now planning is the one the scouts called (it comes to fight: no scouting or sabotage roll).</summary>
        public static bool IsCalledRaid(Faction f)
        {
            if (f == null || !calledUntil.TryGetValue(f.loadID, out int until) || Find.TickManager.TicksGame > until) return false;
            calledUntil.Remove(f.loadID);
            Arrived++;
            return true;
        }
        public static string LastWhy = "";

        /// <summary>True if the scouts called the raid (they then wait at their posts until it arrives).</summary>
        public static bool TryCall(Map map, Lord lord, AssaultPlan plan, List<Pawn> alive, int now)
        {
            var s = TacticalAIMod.Settings;
            if (!s.scoutCallIn || plan.scoutCalled || lord?.faction == null || map == null) return false;
            if (lord.faction.def.techLevel < TechLevel.Medieval) { Denied++; LastWhy = "no way to call (" + lord.faction.def.techLevel + ")"; return false; }
            Pawn cmd = plan.competenceLeader;
            if (cmd == null || cmd.Dead || cmd.Downed || !cmd.Spawned || cmd.Map != map) cmd = alive.FirstOrDefault(p => p.RaceProps.Humanlike);
            if (cmd == null) return false;
            float required;
            float ratio = AssaultPlanner.ForceRatio(map, plan, alive, 1, out required);
            if (ratio <= 0f) { Denied++; LastWhy = "no strength reading"; return false; }
            int turrets = map.listerBuildings.allBuildingsColonist.Count(b => b is Building_Turret t && ForceEstimate.TurretReady(t));
            bool walled = map.listerBuildings.allBuildingsColonist.Count(b => (b.def == ThingDefOf.Wall || b.def.IsDoor) && b.Position.DistanceTo(plan.objective) <= 30f) >= 20;
            bool fortified = turrets >= 2 || walled;
            float want = fortified ? s.scoutCallFortifiedRatio : s.scoutCallRatio;
            float scoutPts = Mathf.Max(60f, alive.Sum(p => p.kindDef?.combatPower ?? 50f));
            // capped at scoutCallPointsFactor (1.5) x the storyteller's raid points for this map now (playtest 2026-12-18: "1.5x
            // storyteller points instead of 10,000") - the called raid can be heavier than a normal one, not unbounded
            float cap = Mathf.Max(scoutPts, StorytellerUtility.DefaultThreatPointsNow(map) * s.scoutCallPointsFactor);
            float pts = Mathf.Clamp(scoutPts * want / ratio, scoutPts, cap);
            // the report: intel and what they saw, in the faction's memory now (the main raid plans and equips with it)
            var mem = GameComponent_RaidMemory.Instance?.For(lord.faction, true);
            if (mem != null)
            {
                mem.intel = Mathf.Max(mem.intel, 0.6f);
                if (turrets > 0) mem.scoutedTurrets = Mathf.Max(mem.scoutedTurrets, turrets);
            }
            var parms = new IncidentParms
            {
                target = map,
                faction = lord.faction,
                points = pts,
                raidStrategy = RaidStrategyDefOf.ImmediateAttack,
                raidArrivalMode = lord.faction.def.techLevel >= TechLevel.Spacer ? PawnsArrivalModeDefOf.EdgeDrop : PawnsArrivalModeDefOf.EdgeWalkIn,
                spawnCenter = plan.gather,
                forced = true,
            };
            int delay = lord.faction.def.techLevel >= TechLevel.Spacer ? s.scoutCallDelayTicks / 2 : s.scoutCallDelayTicks;
            Find.Storyteller.incidentQueue.Add(IncidentDefOf.RaidEnemy, now + delay, parms);
            calledUntil[lord.faction.loadID] = now + delay + 2500;
            plan.scoutCalled = true;
            plan.scoutCallArrives = now + delay;
            plan.goalEndTick = Math.Max(plan.goalEndTick, now + delay + 300);
            Calls++;
            LastWhy = (fortified ? "fortified (" + turrets + " turrets" + (walled ? ", walls" : "") + ")" : "open base") + ": defence read at "
                      + ratio.ToString("0.00") + " of their strength -> " + want.ToString("0") + ":1, raid of " + Mathf.RoundToInt(pts) + " points in "
                      + (delay / 60) + " s" + (lord.faction.def.techLevel >= TechLevel.Spacer ? " by drop pod" : "");
            plan.capability += "; scouts call the raid: " + LastWhy;
            if (TaiLog.Summary) TaiLog.Raid(plan, "scouts call the raid (" + cmd.LabelShort + "): " + LastWhy);
            if (!AILab.Active && Current.ProgramState == ProgramState.Playing)
                Messages.Message("HSKTAI_M_ScoutsCall".Translate(lord.faction.Name, cmd.LabelShort).ToString(), new LookTargets(alive), MessageTypeDefOf.ThreatBig, false);
            return true;
        }
    }
}
