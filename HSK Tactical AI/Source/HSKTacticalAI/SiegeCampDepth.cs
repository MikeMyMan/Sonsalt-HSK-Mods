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
    /// Mortar-only sieges camp further back (playtest 2026-12-18: "Siege emplacements should be further if they have no direct
    /// fire weapons"). The camp spot (SiegeGuards.SiegeSpot) is planned for the shortest reach the faction's siege guns
    /// could have, direct-fire guns included, because vanilla only rolls which guns it builds when it places the
    /// blueprints (SiegeBlueprintPlacer.PlaceArtilleryBlueprints: 1-2 random "Artillery_BaseDestroyer" guns).
    ///
    /// Now the guns are rolled first, when the siege toil starts (same rule: points / 60, 1-2 guns, of the faction's tech
    /// or below), and handed to the blueprint placer. If none of them is a direct-fire gun, the camp centre moves back
    /// along the line from the colony to siegeCampMortarReach (0.8) of the shortest mortar reach (at most siegeCampMaxDist,
    /// 120 cells) - out of the defenders' guns; the siege's forward observer spots for the long shots. Sieges with a
    /// direct-fire gun keep their camp (it has to see the wall).
    /// </summary>
    public static class SiegeCampDepth
    {
        public static int MovedBack, Kept, GunsRolled;
        public static string LastWhy = "";
        [ThreadStatic] internal static List<ThingDef> pendingPicks;

        public static bool Overhead(ThingDef artyDef)
        {
            var vp = artyDef?.building?.turretGunDef?.Verbs?.FirstOrDefault(v => !v.IsMeleeAttack);
            if (vp == null) return false;
            return vp.verbClass?.Name.Contains("Mortar") == true || (vp.defaultProjectile?.projectile?.flyOverhead ?? false) || vp.ai_IsBuildingDestroyer && vp.requireLineOfSight == false;
        }

        private static float Reach(ThingDef artyDef) =>
            artyDef?.building?.turretGunDef?.Verbs?.FirstOrDefault(v => !v.IsMeleeAttack)?.range ?? 0f;

        /// <summary>The guns this siege will build (vanilla's rule, faction tech or below).</summary>
        /// <summary>
        /// The siege guns a faction brings: those of its own tech level, else of the highest level below it (Lab camp_pirate:
        /// Industrial pirates rolled a Tsar cannon and a medieval catapult from "this tech or below"), else all.
        /// </summary>
        public static List<ThingDef> Pool(Faction f)
        {
            var all = DefDatabase<ThingDef>.AllDefs.Where(d => d.building?.buildingTags != null && d.building.turretGunDef != null && d.building.buildingTags.Contains("Artillery_BaseDestroyer")).ToList();
            if (f == null) return all;
            var below = all.Where(d => d.techLevel <= f.def.techLevel).ToList();
            if (below.Count == 0) return all;
            // per kind of gun the most modern it has (playtest 2026-12-18: "I don't want catapults at the time when they can bring
            // mortars"): the overhead guns of the highest tech level that has any, and the direct-fire guns likewise. Industrial:
            // mortars + the best cannons below (200-pounder, ordnance rifle); no catapults or bombards once mortars exist.
            var over = below.Where(Overhead).ToList();
            var direct = below.Where(d => !Overhead(d)).ToList();
            var pool = new List<ThingDef>();
            // a kind whose best gun is more than one tech level behind the faction is left out (Lab pool_spa_big: Spacer
            // raiders built a medieval ordnance rifle - there is no Spacer direct-fire siege gun in the list)
            TechLevel own = f.def.techLevel;
            if (over.Count > 0) { var t = over.Max(d => d.techLevel); if (t >= own - 1) pool.AddRange(over.Where(d => d.techLevel == t)); }
            if (direct.Count > 0) { var t = direct.Max(d => d.techLevel); if (t >= own - 1) pool.AddRange(direct.Where(d => d.techLevel == t)); }
            return pool.Count > 0 ? pool : below;
        }

        /// <summary>
        /// How many guns: by the size of the siege (playtest 2026-12-18: "amount of siege weapons can differ depending on the
        /// size of siege") - one per siegePawnsPerGun (6) besiegers, at least vanilla's count (points / 60, 1-2), at most
        /// siegeMaxGuns (5).
        /// </summary>
        public static int GunCount(float points, int besiegers)
        {
            var s = TacticalAIMod.Settings;
            int vanilla = Mathf.Clamp(Mathf.RoundToInt(points / 60f), 1, 2);
            int bySize = Mathf.CeilToInt(besiegers / Mathf.Max(1f, s.siegePawnsPerGun));
            return Mathf.Clamp(Mathf.Max(vanilla, bySize), 1, Mathf.Max(1, s.siegeMaxGuns));
        }

        public static List<ThingDef> Roll(Faction f, float points, int besiegers = 0)
        {
            var mine = Pool(f);
            int n = GunCount(points, besiegers);
            // a mix where the pool has both: one gun that fires overhead (mortar), one direct (cannon, rockets); never the same twice
            var picks = new List<ThingDef>();
            var over = mine.Where(Overhead).ToList();
            var direct = mine.Where(d => !Overhead(d)).ToList();
            // alternate overhead and direct-fire where both exist, each gun type at most once until all have been used
            var usedOver = new List<ThingDef>(); var usedDirect = new List<ThingDef>();
            for (int i = 0; i < n; i++)
            {
                bool wantOver = over.Count > 0 && (direct.Count == 0 || i % 2 == 0);
                var src = wantOver ? over : direct;
                var used = wantOver ? usedOver : usedDirect;
                var fresh = src.Where(d => !used.Contains(d)).ToList();
                if (fresh.Count == 0) { used.Clear(); fresh = src; }
                var d = fresh.RandomElement();
                used.Add(d);
                picks.Add(d);
            }
            return picks;
        }

        /// <summary>Before the siege places its blueprints: roll the guns; mortar-only -> move the camp back.</summary>
        public static void BeforeInit(LordToil_Siege toil)
        {
            var s = TacticalAIMod.Settings;
            pendingPicks = null;
            if (s == null || !s.siegeGuards || !s.siegeCampDepth || toil?.lord?.faction == null) return;
            Map map = toil.Map;
            var data = toil.data as LordToilData_Siege;
            if (map == null || data == null || !map.IsPlayerHome || !toil.lord.faction.HostileTo(Faction.OfPlayer)) return;
            var picks = Roll(toil.lord.faction, data.blueprintPoints, toil.lord.ownedPawns.Count(p => p.RaceProps.Humanlike));
            if (picks.Count == 0) return;
            pendingPicks = picks;
            GunsRolled += picks.Count;
            if (picks.Any(p => !Overhead(p))) { Kept++; LastWhy = "direct-fire gun (" + string.Join(", ", picks.Select(p => p.defName)) + "): camp kept"; return; }
            float reach = picks.Min(Reach);
            if (reach <= 0f) return;
            // the colony point the camp faces: its building nearest the camp
            IntVec3 c0 = data.siegeCenter;
            Building near = null;
            float bd = float.MaxValue;
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
            {
                if (!b.Spawned) continue;
                float d = b.Position.DistanceToSquared(c0);
                if (d < bd) { bd = d; near = b; }
            }
            if (near == null) return;
            float now = near.Position.DistanceTo(c0);
            float want = Mathf.Min(reach * s.siegeCampMortarReach, s.siegeCampMaxDist);
            if (want <= now + 5f) { Kept++; LastWhy = "mortars, camp already " + Mathf.RoundToInt(now) + " cells out"; return; }
            Vector3 dir = (c0 - near.Position).ToVector3();
            if (dir.sqrMagnitude < 1f) return;
            dir = dir.normalized;
            IntVec3 best = IntVec3.Invalid;
            for (float d = want; d > now + 5f; d -= 5f)
            {
                IntVec3 c = (near.Position.ToVector3Shifted() + dir * d).ToIntVec3();
                if (!c.InBounds(map)) continue;
                IntVec3 spot = RCellFinder.FindSiegePositionFrom(c, map, errorOnFail: false);
                if (!spot.IsValid || spot.DistanceTo(near.Position) <= now + 5f) continue;
                if (!map.reachability.CanReach(spot, c0, PathEndMode.OnCell, TraverseMode.NoPassClosedDoors, Danger.Deadly)) continue;
                best = spot;
                break;
            }
            if (!best.IsValid) { Kept++; LastWhy = "mortars, no spot further back"; return; }
            data.siegeCenter = best;
            MovedBack++;
            LastWhy = "mortars only (" + string.Join(", ", picks.Select(p => p.defName)) + ", reach " + Mathf.RoundToInt(reach) + "): camp moved back from "
                      + Mathf.RoundToInt(now) + " to " + Mathf.RoundToInt(best.DistanceTo(near.Position)) + " cells";
            if (TaiLog.Summary) TaiLog.Msg("siege camp: " + LastWhy + " (" + toil.lord.faction.Name + ")");
        }
    }

    [HarmonyPatch(typeof(LordToil_Siege), nameof(LordToil_Siege.Init))]
    public static class Patch_SiegeCampDepth
    {
        public static void Prefix(LordToil_Siege __instance)
        {
            try { SiegeCampDepth.BeforeInit(__instance); }
            catch (Exception e) { SiegeCampDepth.pendingPicks = null; TaiLog.Caught("SiegeCampDepth (camp depth)", e); }
        }

        public static void Postfix() => SiegeCampDepth.pendingPicks = null;   // used (or not) by the blueprint placer in Init
    }

    /// <summary>
    /// The blueprint placer builds the guns rolled in SiegeCampDepth instead of rolling new random ones (vanilla's
    /// PlaceArtilleryBlueprints, with the rolled defs): spot (FindArtySpot - direct-fire guns go forward there), clear, place.
    /// </summary>
    [HarmonyPatch(typeof(SiegeBlueprintPlacer), "PlaceArtilleryBlueprints")]
    public static class Patch_SiegeArtyPick
    {
        private static readonly System.Reflection.MethodInfo FindArtySpot = AccessTools.Method(typeof(SiegeBlueprintPlacer), "FindArtySpot");
        private static readonly System.Reflection.MethodInfo ClearPlans = AccessTools.Method(typeof(SiegeBlueprintPlacer), "ClearHostilePlansAt");
        private static readonly System.Reflection.FieldInfo FactionField = AccessTools.Field(typeof(SiegeBlueprintPlacer), "faction");

        public static bool Prefix(Map map, ref IEnumerable<Blueprint_Build> __result)
        {
            var picks = SiegeCampDepth.pendingPicks;
            if (picks == null || picks.Count == 0 || FindArtySpot == null || ClearPlans == null || FactionField == null) return true;
            SiegeCampDepth.pendingPicks = null;
            __result = Place(new List<ThingDef>(picks), map);
            return false;
        }

        private static IEnumerable<Blueprint_Build> Place(List<ThingDef> picks, Map map)
        {
            var faction = FactionField.GetValue(null) as Faction;
            foreach (ThingDef def in picks)
            {
                Rot4 rot = Rot4.Random;
                IntVec3 root = (IntVec3)FindArtySpot.Invoke(null, new object[] { def, rot, map });
                if (!root.IsValid) continue;   // no spot for this one: the next may fit (vanilla stopped here)
                ClearPlans.Invoke(null, new object[] { root, rot, def, ThingDefOf.Steel, map });
                yield return GenConstruct.PlaceBlueprintForBuild(def, root, map, rot, faction, ThingDefOf.Steel);
            }
        }
    }
}