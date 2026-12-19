using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace HSKTacticalAI
{
    /// <summary>
    /// Hidden mines and IEDs (playtest 2026-12-18: "you can easily spot them, so your units will not run over them. Is there
    /// a way to make them hidden or harder to detect?").
    ///
    /// In vanilla an enemy trap is drawn like any building, so the player sees it and steers round it. Your colonists don't
    /// "know" enemy traps for their own pathing (Building_Trap.KnowsOfTrap) - the player's eye was the only warning. Now a
    /// trap of a faction hostile to you is not drawn, can't be clicked and shows no label until it is found:
    /// - spotted: every 2 seconds each of your colonists may spot a hidden trap within 5 cells - a chance by sight and
    ///   Intellectual/Shooting (a hunter's eye), higher the closer it is - with a message; it is then drawn, selectable, and
    ///   your colonists' pathing avoids it from then on (KnowsOfTrap);
    /// - or found the hard way: it goes off.
    /// Your own traps and those of friendly or no faction are untouched. Saved with the game.
    /// </summary>
    public static class TrapConcealment
    {
        internal static readonly HashSet<Thing> revealed = new HashSet<Thing>();
        public static int Spotted, DrawSkips;

        public static bool Hidden(Thing t)
        {
            if (!(t is Building_Trap) || t.Faction == null || t.Faction.IsPlayer || !t.Faction.HostileTo(Faction.OfPlayer)) return false;
            var s = TacticalAIMod.Settings;
            if (s == null || !s.enabled || !s.hiddenTraps) return false;
            return !revealed.Contains(t);
        }

        public static void Reveal(Thing t, Pawn by)
        {
            if (t == null || !revealed.Add(t)) return;
            if (t.Spawned) t.Map.mapDrawer.MapMeshDirty(t.Position, MapMeshFlagDefOf.Things);
            Spotted++;
            if (by != null && t.Spawned)
                Messages.Message("HSKTAI_TrapSpotted".Translate(by.LabelShort, t.LabelNoCount), new TargetInfo(t.Position, t.Map), MessageTypeDefOf.CautionInput, false);
        }

        public static void Tick(Map map)
        {
            var s = TacticalAIMod.Settings;
            if (s == null || !s.hiddenTraps) return;
            var traps = map.listerBuildings.allBuildingsNonColonist.Where(b => b is Building_Trap && Hidden(b)).ToList();
            if (traps.Count == 0) return;
            foreach (Pawn p in map.mapPawns.FreeColonistsSpawned)
            {
                if (p.Downed || !p.Awake() || p.health?.capacities == null) continue;
                float sight = p.health.capacities.GetLevel(PawnCapacityDefOf.Sight);
                if (sight <= 0.1f) continue;
                float eye = 0.5f + (p.skills?.GetSkill(SkillDefOf.Intellectual)?.Level ?? 0) * 0.025f + (p.skills?.GetSkill(SkillDefOf.Shooting)?.Level ?? 0) * 0.025f;
                foreach (Building t in traps)
                {
                    float d = t.Position.DistanceTo(p.Position);
                    if (d > 5f || revealed.Contains(t) || !GenSight.LineOfSight(p.Position, t.Position, map, true)) continue;
                    float chance = s.trapSpotChance * sight * eye * (1.4f - d / 5f);   // 2 cells: about 1.0x, 5 cells: 0.4x
                    if (Rand.Chance(chance)) Reveal(t, p);
                }
            }
        }
    }

    // ---- not drawn, not selectable, no label while hidden ----

    [HarmonyPatch(typeof(Thing), nameof(Thing.Print))]
    public static class Patch_TrapHiddenPrint
    {
        public static bool Prefix(Thing __instance) { if (__instance is Building_Trap && TrapConcealment.Hidden(__instance)) { TrapConcealment.DrawSkips++; return false; } return true; }
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.DynamicDrawPhaseAt))]
    public static class Patch_TrapHiddenDraw
    {
        public static bool Prefix(Thing __instance) { if (__instance is Building_Trap && TrapConcealment.Hidden(__instance)) { TrapConcealment.DrawSkips++; return false; } return true; }
    }

    // ThingWithComps overrides both (comps print and draw on top): those paths too
    [HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.Print))]
    public static class Patch_TrapHiddenPrintComps
    {
        public static bool Prefix(Thing __instance) { if (__instance is Building_Trap && TrapConcealment.Hidden(__instance)) { TrapConcealment.DrawSkips++; return false; } return true; }
    }

    [HarmonyPatch(typeof(ThingWithComps), "DrawAt")]
    public static class Patch_TrapHiddenDrawComps
    {
        public static bool Prefix(Thing __instance) { if (__instance is Building_Trap && TrapConcealment.Hidden(__instance)) { TrapConcealment.DrawSkips++; return false; } return true; }
    }

    [HarmonyPatch(typeof(ThingSelectionUtility), nameof(ThingSelectionUtility.SelectableByMapClick))]
    public static class Patch_TrapHiddenSelect
    {
        public static void Postfix(Thing t, ref bool __result) { if (__result && t is Building_Trap && TrapConcealment.Hidden(t)) __result = false; }
    }

    // LabelMouseover is declared on Entity, not Thing: patch the getter Thing inherits (the gate log: "Undefined target method")
    [HarmonyPatch]
    public static class Patch_TrapHiddenLabel
    {
        public static System.Reflection.MethodBase TargetMethod() => AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.LabelMouseover));
        public static void Postfix(Thing __instance, ref string __result) { if (__instance is Building_Trap && TrapConcealment.Hidden(__instance)) __result = ""; }
    }

    // ---- a found trap is known: your colonists' pathing avoids it ----

    [HarmonyPatch(typeof(Building_Trap), nameof(Building_Trap.KnowsOfTrap))]
    public static class Patch_TrapKnownOnceSpotted
    {
        public static void Postfix(Building_Trap __instance, Pawn p, ref bool __result)
        {
            if (!__result && p?.Faction != null && p.Faction.IsPlayer && TrapConcealment.revealed.Contains(__instance)) __result = true;
        }
    }

    /// <summary>The found traps, saved with the game.</summary>
    public class GameComponent_TrapConcealment : GameComponent
    {
        private List<Thing> saved = new List<Thing>();
        public GameComponent_TrapConcealment(Game game) { TrapConcealment.revealed.Clear(); }

        public override void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving) saved = TrapConcealment.revealed.Where(t => t != null && !t.Destroyed).ToList();
            Scribe_Collections.Look(ref saved, "revealedTraps", LookMode.Reference);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                TrapConcealment.revealed.Clear();
                if (saved != null) foreach (Thing t in saved) if (t != null) TrapConcealment.revealed.Add(t);
            }
        }
    }
}
