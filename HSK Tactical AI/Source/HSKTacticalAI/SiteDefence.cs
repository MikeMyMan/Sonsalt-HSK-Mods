using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// Which lords count as "defending a place" (playtest 2026-12-19: quest and event sites too). Until now only
    /// LordJob_DefendBase did - settlements, outposts, bandit and work camps. Other sites use:
    /// - LordJob_SitePawns (bandit gangs and the like): the same holding toil, then they hunt the visitors down;
    /// - LordJob_DefendPoint (guards set by quests and other mods' sites): they stand round a point and never charge.
    /// Both now get posts behind cover, crews for their guns, spotters and a fall-back. Only people, only hostile, and
    /// only away from the player's home; raids are never one of these.
    /// </summary>
    public static class DefenceLords
    {
        private static readonly FieldInfo fBase = AccessTools.Field(typeof(LordJob_DefendBase), "baseCenter");
        private static readonly FieldInfo fSite = AccessTools.Field(typeof(LordJob_SitePawns), "baseCenter");
        private static readonly FieldInfo fPoint = AccessTools.Field(typeof(LordJob_DefendPoint), "point");

        // KCSG (Vanilla Expanded Framework) has its own copy of LordJob_DefendBase for factions that don't eat: same toils, same fields
        private static readonly Type noEat = AccessTools.TypeByName("KCSG.LordJob_DefendBaseNoEat");
        private static readonly FieldInfo fNoEat = noEat == null ? null : AccessTools.Field(noEat, "baseCenter");
        private static bool IsBase(LordJob j) => j is LordJob_DefendBase || (noEat != null && noEat.IsInstanceOfType(j));

        public static bool IsDefence(Lord lord)
        {
            if (lord?.LordJob == null) return false;
            if (IsBase(lord.LordJob)) return true;
            if (!(lord.LordJob is LordJob_SitePawns) && !(lord.LordJob is LordJob_DefendPoint)) return false;
            var s = TacticalAIMod.Settings;
            return s != null && s.siteDefence && lord.faction != null && lord.faction.def.humanlikeFaction && lord.Map != null && !lord.Map.IsPlayerHome;
        }

        /// <summary>Holding the place (not charging, hunting or leaving).</summary>
        public static bool Holding(Lord lord) => IsDefence(lord) && (lord.CurLordToil is LordToil_DefendBase || lord.CurLordToil is LordToil_DefendPoint);

        /// <summary>Has charge triggers to hold back. A DefendPoint guard has none - only its panic, which stays vanilla's.</summary>
        public static bool MayCharge(Lord lord) => IsDefence(lord) && !(lord.LordJob is LordJob_DefendPoint);

        public static IntVec3 Center(Lord lord)
        {
            FieldInfo f = lord.LordJob is LordJob_DefendBase ? fBase : lord.LordJob is LordJob_SitePawns ? fSite : lord.LordJob is LordJob_DefendPoint ? fPoint : noEat != null && noEat.IsInstanceOfType(lord.LordJob) ? fNoEat : null;
            IntVec3 c = f != null ? (IntVec3)f.GetValue(lord.LordJob) : IntVec3.Invalid;
            return c.IsValid ? c : lord.CurLordToil?.FlagLoc ?? IntVec3.Invalid;
        }
    }

    /// <summary>
    /// The places the base generator's "settlement" symbol never sees, once their map stands:
    /// - sites whose hostile people were put there by a quest, an event or another mod get the camp kit (mines, sandbag
    ///   arcs, guard animals) round them;
    /// - settlements built from another mod's layout (KCSG and the like) get the crews, guns, mortars and traps of their
    ///   kind, but nothing of the layout is moved or removed.
    /// Maps that went through Fortify or the camp kit are left alone.
    /// </summary>
    public static class SiteDefence
    {
        public static int Sites, ForeignBases;
        public static string LastWhy = "";
        internal static readonly HashSet<int> handled = new HashSet<int>();

        public static void AfterMap(Map map)
        {
            var s = TacticalAIMod.Settings;
            if (s == null || !s.enabled || !s.baseFortify || map == null || map.IsPlayerHome || map.Parent == null || handled.Contains(map.uniqueID)) return;
            if (BaseFortify.LastKitMap == map.uniqueID) return;
            var lords = map.lordManager.lords.Where(l => l.faction != null && !l.faction.IsPlayer && l.faction.def.humanlikeFaction && l.faction.HostileTo(Faction.OfPlayer)
                                                         && DefenceLords.IsDefence(l)).ToList();
            if (lords.Count == 0) return;
            var big = lords.GroupBy(l => l.faction).OrderByDescending(g => g.Sum(l => l.ownedPawns.Count)).First();
            Faction f = big.Key;
            var people = big.SelectMany(l => l.ownedPawns).Where(p => p.Spawned && !p.Dead && p.RaceProps.Humanlike).ToList();
            if (people.Count < 2) return;
            handled.Add(map.uniqueID);
            if (map.Parent is Settlement)
            {
                CellRect rect = BuiltRect(map, f, DefenceLords.Center(big.First()));
                if (rect.Area < 64) return;
                ForeignBases++;
                BaseFortify.FortifyForeign(map, rect, f);
                LastWhy = "another mod's base layout: " + BaseFortify.LastWhy;
            }
            else if (map.Parent is Site && s.siteDefence)
            {
                var c = new IntVec3((int)people.Average(p => p.Position.x), 0, (int)people.Average(p => p.Position.z));
                int radius = Mathf.Clamp(Mathf.RoundToInt(people.Select(p => p.Position.DistanceTo(c)).OrderBy(d => d).ElementAt(people.Count * 3 / 4)), 6, 16);
                BaseFortify.CampKit(map, c, radius, f, people.Count);
                Sites++;
                LastWhy = f.def.defName + " at " + map.Parent.Label + " (" + string.Join(",", ((Site)map.Parent).parts.Select(x => x.def.defName)) + "), " + people.Count + " people: " + BaseFortify.CampLast;
            }
            else return;
            if (TaiLog.Summary) TaiLog.Msg("site defence: " + LastWhy);
        }

        /// <summary>The rectangle round the faction's buildings within 45 cells of its centre.</summary>
        private static CellRect BuiltRect(Map map, Faction f, IntVec3 center)
        {
            if (!center.IsValid) center = map.Center;
            int x0 = int.MaxValue, z0 = int.MaxValue, x1 = -1, z1 = -1;
            foreach (Building b in map.listerBuildings.allBuildingsNonColonist)
            {
                if (b.Faction != f || b is Building_Trap || b.Position.DistanceTo(center) > 45f) continue;
                x0 = Math.Min(x0, b.Position.x); z0 = Math.Min(z0, b.Position.z); x1 = Math.Max(x1, b.Position.x); z1 = Math.Max(z1, b.Position.z);
            }
            return x1 < 0 ? CellRect.Empty : CellRect.FromLimits(x0, z0, x1, z1);
        }
    }

    [HarmonyPatch(typeof(MapGenerator), nameof(MapGenerator.GenerateMap))]
    public static class Patch_SiteDefenceAfterMap
    {
        [HarmonyPriority(Priority.Low)]   // after Patch_CampsBare
        public static void Postfix(Map __result)
        {
            try { SiteDefence.AfterMap(__result); } catch (Exception e) { TaiLog.Caught("SiteDefence", e); }
        }
    }

    /// <summary>
    /// Ambushes at quest and event sites. Vanilla drops the attackers round your people in a puff of dust and sends them in
    /// as a raid. Now they are laid out as a caravan ambush is: in cover, by type, with your best scout's chance to see it
    /// coming. Only the hidden kind with people; manhunters, mechanoids, drop pods and groups that walk in from the edge
    /// stay vanilla's.
    /// </summary>
    [HarmonyPatch(typeof(SignalAction_Ambush), "DoAction")]
    public static class Patch_SiteAmbush
    {
        public static int Laid;
        private static readonly MethodInfo generate = AccessTools.Method(typeof(SignalAction_Ambush), "GenerateAmbushPawns");

        public static bool Prefix(SignalAction_Ambush __instance)
        {
            var s = TacticalAIMod.Settings;
            Map map = __instance.Map;
            if (s == null || !s.enabled || !s.ambushes || !s.siteAmbushes || map == null || map.IsPlayerHome || __instance.points <= 0f || generate == null) return true;
            if (__instance.ambushType != SignalActionAmbushType.Normal || __instance.spawnPawnsOnEdge || __instance.useDropPods) return true;
            List<Pawn> enemies = null;
            try
            {
                var ours = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Where(p => !p.Dead && p.RaceProps.Humanlike).ToList();
                if (ours.Count == 0) return true;
                enemies = ((IEnumerable<Pawn>)generate.Invoke(__instance, null)).ToList();
                if (enemies.Count == 0 || !enemies.Any(p => p.RaceProps.Humanlike)) { Discard(enemies); return true; }
                // round the one who walked into it: the nearest to the trigger
                IntVec3 at = ours.OrderBy(p => p.Position.DistanceToSquared(__instance.Position)).First().Position;
                Faction f = enemies[0].Faction;
                Ambush.Setup(map, enemies, f, at, site: true);
                Laid++;
                Find.LetterStack.ReceiveLetter("LetterLabelAmbushInExistingMap".Translate(),
                    "LetterAmbushInExistingMap".Translate(Faction.OfPlayer.def.pawnsPlural).CapitalizeFirst() + "\n\n" + (Ambush.LastDecoyHidden ? Ambush.LastTypeLabel : "HSKTAI_AmbushTypeLine".Translate(Ambush.LastTypeLabel).Resolve()),
                    LetterDefOf.ThreatBig, new LookTargets(enemies.Where(p => p.Spawned)));
                return false;
            }
            catch (Exception e)
            {
                TaiLog.Caught("Patch_SiteAmbush (vanilla ambush instead)", e);
                // some of them stand on the map already: they attack, and vanilla adds no second group
                var loose = enemies?.Where(p => p.Spawned && !p.Dead && p.GetLord() == null).ToList();
                Discard(enemies?.Where(p => !p.Spawned && !p.Destroyed).ToList());
                if (loose.NullOrEmpty()) return enemies == null || !enemies.Any(p => p.Spawned);
                LordMaker.MakeNewLord(loose[0].Faction, new LordJob_AssaultColony(loose[0].Faction), map, loose);
                return false;
            }
        }

        private static void Discard(List<Pawn> pawns)
        {
            if (pawns != null) foreach (Pawn p in pawns) if (!p.Spawned && !p.Destroyed) Find.WorldPawns.PassToWorld(p, PawnDiscardDecideMode.Discard);
        }
    }
}
