using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace HSKTacticalAI
{
    /// <summary>
    /// AI Lab only (playtest 2026-12-18: "the attackers ... are not really shooting"): counts every burst shot per side and
    /// gives a per-pawn ammo readout (CE magazine, spare ammo in the pack, current job), so a silent fight can be traced
    /// to its cause - no ammo, our job orders, or the weapon.
    /// </summary>
    public static class LabShots
    {
        public static int PlayerShots, HostileShots;

        public static void Reset() { PlayerShots = 0; HostileShots = 0; }

        internal static void Count(Verb v)
        {
            if (!AILab.Active || !(v?.CasterPawn is Pawn p) || p.Faction == null) return;
            if (p.Faction.IsPlayer) PlayerShots++;
            else if (p.Faction.HostileTo(Faction.OfPlayer)) HostileShots++;
        }

        /// <summary>"Name: job, mag 0/30, pack 0 (ammo def)" for each pawn.</summary>
        public static string Readout(IEnumerable<Pawn> pawns)
        {
            var parts = new List<string>();
            foreach (Pawn p in pawns)
            {
                if (p == null || p.Dead || !p.Spawned) continue;
                ThingWithComps gun = p.equipment?.Primary;
                string mag = "-";
                int pack = 0;
                string ammoName = "?";
                if (gun != null)
                {
                    foreach (var comp in gun.AllComps)
                    {
                        if (comp.GetType().Name != "CompAmmoUser") continue;
                        object size = comp.props?.GetType().GetField("magazineSize")?.GetValue(comp.props);
                        object cur = comp.GetType().GetProperty("CurMagCount")?.GetValue(comp);
                        mag = cur + "/" + size;
                        // the ammo set's types: anything in the pack whose def is one of them
                        object set = comp.props?.GetType().GetField("ammoSet")?.GetValue(comp.props);
                        var list = set?.GetType().GetField("ammoTypes")?.GetValue(set) as System.Collections.IEnumerable;
                        var defs = new HashSet<ThingDef>();
                        if (list != null)
                            foreach (object link in list)
                                if (link?.GetType().GetField("ammo")?.GetValue(link) is ThingDef d) defs.Add(d);
                        if (p.inventory?.innerContainer != null) pack = p.inventory.innerContainer.Where(t => defs.Contains(t.def)).Sum(t => t.stackCount);
                        ammoName = defs.FirstOrDefault()?.defName ?? "none";
                        break;
                    }
                }
                parts.Add(p.LabelShort + ": " + (p.CurJobDef?.defName ?? "none") + ", " + (gun?.def.defName ?? "no gun") + " mag " + mag + ", pack " + pack + " (" + ammoName + ")");
            }
            return string.Join("; ", parts);
        }
    }

    [HarmonyPatch(typeof(Verb), "TryCastNextBurstShot")]
    public static class Patch_LabShotCount
    {
        public static void Prefix(Verb __instance) { try { LabShots.Count(__instance); } catch { } }
    }
}
