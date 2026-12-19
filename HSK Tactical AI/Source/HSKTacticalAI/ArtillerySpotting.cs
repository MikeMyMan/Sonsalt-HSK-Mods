using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// Enemy mortars that hit (playtest 2026-12-18: "why specifically with the mortar, the enemy is very, very inaccurate").
    ///
    /// Lab readout of CE's aim report for enemy mortars in a siege: scatter radius = distance (86-139 cells), almost all of it
    /// the indirect-fire penalty CE adds when the gun has no artillery marker on its target and the target is over 75 cells
    /// away or out of sight; gunners had Shooting 3-4. CE drops that penalty (and halves the gun's own error) only for a
    /// marked target - and the siege spotter marked what the mortar happened to be shooting at, which by then it had
    /// usually changed.
    ///
    /// Now the other way round: (1) a spotter marks the best player target he can see (a turret, else the one with most
    /// others near it), for sieges the existing forward observer, for a defended base its best shot among the defenders
    /// with sight of an attacker; (2) the faction's overhead guns pick a target their own side has marked, in range, before
    /// anything else (CE's TryFindNewTarget). Marks last 30 s and are renewed while the spotter sees the target.
    /// </summary>
    public static class ArtillerySpotting
    {
        public static int Marks, MarkedPicks, HeldUnmarked;
        private static ThingDef markerDef;
        private static bool resolved;
        private static FieldInfo fAim, fSights, fCaster;
        private static StatDef aimStat;
        private static readonly Dictionary<int, int> lastMarkBy = new Dictionary<int, int>();   // spotter thingID -> tick
        private static readonly Dictionary<int, (int first, int last)> watched = new Dictionary<int, (int, int)>();   // target thingID -> since when, and last marked
        public static void ResetForGame() { lastMarkBy.Clear(); watched.Clear(); }

        /// <summary>
        /// Zeroing in (balance, 2026-12-19): the first correction is rough (40% of the spotter's aim), the full one comes after
        /// 25 s on the same target. Who moves on or breaks the spotter's sight for 40 s starts the count again.
        /// </summary>
        private static float Zeroed(Thing target, int now)
        {
            if (!watched.TryGetValue(target.thingIDNumber, out var w) || now - w.last > 2400) w = (now, now);
            watched[target.thingIDNumber] = (w.first, now);
            return Mathf.Lerp(0.4f, 1f, (now - w.first) / 1500f);
        }

        internal static bool Resolve()
        {
            if (!resolved)
            {
                resolved = true;
                markerDef = DefDatabase<ThingDef>.GetNamedSilentFail("ArtilleryMarker");
                var t = markerDef?.thingClass;
                if (t != null) { fAim = AccessTools.Field(t, "aimingAccuracy"); fSights = AccessTools.Field(t, "sightsEfficiency"); fCaster = AccessTools.Field(t, "caster"); }
                aimStat = DefDatabase<StatDef>.GetNamedSilentFail("AimingAccuracy");
            }
            return markerDef != null && fAim != null;
        }

        private static Pawn MarkCaster(Thing marker) => fCaster?.GetValue(marker) as Pawn;

        /// <summary>A marker on (or under) this target placed by the given faction.</summary>
        public static bool MarkedBy(Thing target, Faction f)
        {
            if (!Resolve() || target == null || !target.Spawned) return false;
            foreach (Thing th in target.Position.GetThingList(target.Map))
                if (th.def == markerDef && MarkCaster(th)?.Faction == f) return true;
            if (target is ThingWithComps twc && twc.TryGetComp<CompAttachBase>() is CompAttachBase ab && ab.attachments != null)
                foreach (AttachableThing a in ab.attachments) if (a.def == markerDef && MarkCaster(a)?.Faction == f) return true;
            return false;
        }

        /// <summary>The best player target this pawn can see within 60 cells: a turret first, else the pawn with most others near it.</summary>
        public static Thing PickTarget(Pawn spotter)
        {
            Map map = spotter.Map;
            Thing best = null;
            float bs = -1f;
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
            {
                if (!(b is Building_Turret) || b.Position.DistanceTo(spotter.Position) > 60f || !GenSight.LineOfSight(spotter.Position, b.Position, map, true)) continue;
                float sc = 100f - b.Position.DistanceTo(spotter.Position) * 0.1f;
                if (sc > bs) { bs = sc; best = b; }
            }
            if (best != null) return best;
            var foes = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Where(p => !p.Downed && !p.Dead && (p.RaceProps.Humanlike || p.RaceProps.IsMechanoid)).ToList();
            foreach (Pawn p in foes)
            {
                if (p.Position.DistanceTo(spotter.Position) > 60f || !GenSight.LineOfSight(spotter.Position, p.Position, map, true)) continue;
                float sc = foes.Count(o => o.Position.DistanceTo(p.Position) <= 4f);
                if (sc > bs) { bs = sc; best = p; }
            }
            return best;
        }

        /// <summary>Mark it (CE's artillery marker with the spotter's aim, attached so it follows a pawn); at most every 60 ticks per spotter.</summary>
        public static bool Mark(Pawn spotter, Thing target)
        {
            if (!Resolve() || spotter == null || target == null || !target.Spawned) return false;
            TechLevel tech = spotter.Faction?.def.techLevel ?? TechLevel.Industrial;
            if (tech <= TechLevel.Neolithic) return false;   // tribes have no forward observers
            if (MarkedBy(target, spotter.Faction)) return true;
            int now = Find.TickManager.TicksGame;
            if (lastMarkBy.TryGetValue(spotter.thingIDNumber, out int t) && now - t < 60) return false;
            lastMarkBy[spotter.thingIDNumber] = now;
            try
            {
                Thing m = ThingMaker.MakeThing(markerDef);
                // a Medieval spotter (no optics, flags and shouting) gives half the aim of an Industrial or Spacer one
                fAim.SetValue(m, (aimStat != null ? spotter.GetStatValue(aimStat) : 1f) * (tech <= TechLevel.Medieval ? 0.5f : 1f) * Zeroed(target, now));
                fSights?.SetValue(m, 1f);
                fCaster?.SetValue(m, spotter);
                GenSpawn.Spawn(m, target.Position, target.Map);
                if (target.TryGetComp<CompAttachBase>() != null && m is AttachableThing at) at.AttachTo(target);
                Marks++;
                return true;
            }
            catch (Exception e) { TaiLog.Caught("ArtillerySpotting.Mark", e); return false; }
        }

        /// <summary>Base defence: the defender with the best aim among those who see an attacker marks for the base's mortars.</summary>
        public static void TickBases(Map map)
        {
            var s = TacticalAIMod.Settings;
            if (s == null || !s.artillerySpotting || !Resolve()) return;
            foreach (Lord lord in map.lordManager.lords)
            {
                if (lord.faction == null || !lord.faction.HostileTo(Faction.OfPlayer) || !DefenceLords.IsDefence(lord)) continue;
                bool hasMortar = map.listerBuildings.allBuildingsNonColonist.Any(b => b.Faction == lord.faction && b.def.building?.IsMortar == true);
                if (!hasMortar) continue;
                var eyes = lord.ownedPawns.Where(p => p.Spawned && !p.Downed && !p.Dead && p.RaceProps.Humanlike)
                                          .OrderByDescending(p => p.skills?.GetSkill(SkillDefOf.Shooting)?.Level ?? 0).Take(4);
                foreach (Pawn e in eyes)
                {
                    Thing t = PickTarget(e);
                    if (t != null && Mark(e, t)) break;
                }
            }
        }

        /// <summary>CE turret target choice: an overhead gun of a hostile faction takes a target its own side marked, in range.</summary>
        internal static void Prefer(Building_Turret turret, ref LocalTargetInfo result)
        {
            var s = TacticalAIMod.Settings;
            if (s == null || !s.artillerySpotting || turret?.Faction == null || turret.Faction.IsPlayer || !Resolve()) return;
            Verb v = turret.AttackVerb;
            if (v == null || !(v.GetType().Name.Contains("Mortar") || (Launchers.CurrentProjectile(v)?.projectile?.flyOverhead ?? false))) return;
            Map map = turret.Map;
            float range = v.verbProps.range, min = v.verbProps.minRange;
            Thing best = null;
            float bd = float.MaxValue;
            foreach (Thing m in map.listerThings.ThingsOfDef(markerDef))
            {
                if (MarkCaster(m)?.Faction != turret.Faction) continue;
                Thing tgt = (m as AttachableThing)?.parent ?? m.Position.GetFirstPawn(map) ?? (Thing)m.Position.GetFirstBuilding(map);
                IntVec3 c = tgt?.Position ?? m.Position;
                float d = c.DistanceTo(turret.Position);
                if (d > range || d < min || d >= bd) continue;
                bd = d;
                best = tgt ?? m;
            }
            if (best == null)
            {
                // a base's mortar with nothing marked holds its fire rather than throw its 20 shells at a 100-cell scatter
                // (Lab: base mortars firing at 106-139 cells, every shot unmarked) - a siege keeps up its harassment
                if (result.IsValid && map.lordManager.lords.Any(l => l.faction == turret.Faction && DefenceLords.IsDefence(l)))
                {
                    IntVec3 c = result.Cell;
                    if (c.DistanceTo(turret.Position) > 75f || !GenSight.LineOfSight(turret.Position, c, map, true)) { result = LocalTargetInfo.Invalid; HeldUnmarked++; }
                }
                return;
            }
            result = best;
            MarkedPicks++;
        }
    }

    [HarmonyPatch]
    public static class Patch_MortarPrefersMarked
    {
        public static bool Prepare() => TargetMethod() != null;
        public static MethodBase TargetMethod()
        {
            Type t = GenTypes.GetTypeInAnyAssembly("CombatExtended.Building_TurretGunCE");
            return t == null ? null : AccessTools.Method(t, "TryFindNewTarget");
        }
        public static void Postfix(Building_Turret __instance, ref LocalTargetInfo __result)
        {
            long t0 = Perf.Start();
            try { ArtillerySpotting.Prefer(__instance, ref __result); } catch (Exception e) { TaiLog.Caught("Patch_MortarPrefersMarked", e); }
            finally { Perf.Stop("base.mortarPick", t0); }
        }
    }
}
