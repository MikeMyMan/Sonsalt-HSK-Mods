using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace HSKTacticalAI
{
    /// <summary>
    /// AI Lab only (playtest 2026-12-18: "why specifically with the mortar, the enemy is very, very inaccurate"): every aim
    /// report CE's mortar verb makes for a hostile gun is broken down into what makes up its scatter - distance, the gun's
    /// own circular error, the indirect-fire penalty (no sight or over 75 cells, no artillery marker), visibility, and the
    /// gunner's aiming accuracy and Shooting skill. Averages go into the Lab result, a few samples into the log.
    /// </summary>
    public static class LabMortarAim
    {
        public static int Samples, Marked, Indirect;
        public static double SumDist, SumCircular, SumIndirect, SumVisibility, SumAim, SumSkill, SumTotal;
        private static int logged;
        private static FieldInfo fDist, fCirc, fInd, fAim;
        private static PropertyInfo pVis;

        public static void Reset() { Samples = Marked = Indirect = logged = 0; SumDist = SumCircular = SumIndirect = SumVisibility = SumAim = SumSkill = SumTotal = 0; }

        internal static void Note(Verb verb, object report)
        {
            if (!AILab.Active || report == null || !(verb?.caster is Thing caster) || caster.Faction == null || !caster.Faction.HostileTo(Faction.OfPlayer)) return;
            var t = report.GetType();
            if (fDist == null)
            {
                fDist = AccessTools.Field(t, "shotDist"); fCirc = AccessTools.Field(t, "circularMissRadius");
                fInd = AccessTools.Field(t, "indirectFireShift"); fAim = AccessTools.Field(t, "aimingAccuracy");
                pVis = AccessTools.Property(t, "visibilityShift");
            }
            float dist = Convert.ToSingle(fDist?.GetValue(report) ?? 0f), circ = Convert.ToSingle(fCirc?.GetValue(report) ?? 0f);
            float ind = Convert.ToSingle(fInd?.GetValue(report) ?? 0f), aim = Convert.ToSingle(fAim?.GetValue(report) ?? 0f);
            float vis = Convert.ToSingle(pVis?.GetValue(report) ?? 0f);
            Pawn gunner = (caster as Building)?.TryGetComp<CompMannable>()?.ManningPawn ?? verb.CasterPawn;
            int skill = gunner?.skills?.GetSkill(SkillDefOf.Shooting)?.Level ?? -1;
            bool marked = Convert.ToBoolean(AccessTools.Field(verb.GetType(), "targetHasMarker")?.GetValue(verb) ?? false);
            Samples++; SumDist += dist; SumCircular += circ; SumIndirect += ind; SumVisibility += vis; SumAim += aim; SumSkill += skill; SumTotal += vis + circ + ind;
            if (ind > 0f) Indirect++;
            if (marked) Marked++;
            if (logged++ < 12)
                TaiLog.Lab("mortar aim: " + caster.def.defName + " gunner " + (gunner?.LabelShort ?? "?") + " Shooting " + skill + " | dist " + dist.ToString("0") + ", scatter radius "
                           + (vis + circ + ind).ToString("0.0") + " = visibility " + vis.ToString("0.0") + " + gun " + circ.ToString("0.0") + " + indirect " + ind.ToString("0.0")
                           + " | aim " + aim.ToString("0.00") + (marked ? " MARKED" : ""));
        }

        public static Dictionary<string, object> Result()
        {
            double n = Math.Max(1, Samples);
            return new Dictionary<string, object>
            {
                ["mortarAimSamples"] = Samples, ["mortarAimMarked"] = Marked, ["mortarAimIndirect"] = Indirect,
                ["mortarAvgDist"] = Math.Round(SumDist / n, 1), ["mortarAvgScatter"] = Math.Round(SumTotal / n, 1),
                ["mortarAvgGunError"] = Math.Round(SumCircular / n, 1), ["mortarAvgIndirect"] = Math.Round(SumIndirect / n, 1),
                ["spotterMarks"] = ArtillerySpotting.Marks, ["mortarMarkedPicks"] = ArtillerySpotting.MarkedPicks, ["baseMortarHeldUnmarked"] = ArtillerySpotting.HeldUnmarked,
                ["mortarAvgVisibility"] = Math.Round(SumVisibility / n, 1), ["mortarAvgAim"] = Math.Round(SumAim / n, 2), ["mortarAvgGunnerSkill"] = Math.Round(SumSkill / n, 1),
            };
        }
    }

    [HarmonyPatch]
    public static class Patch_LabMortarAim
    {
        public static bool Prepare() => TargetMethod() != null;
        public static MethodBase TargetMethod()
        {
            Type t = GenTypes.GetTypeInAnyAssembly("CombatExtended.Verb_ShootMortarCE");
            return t == null ? null : AccessTools.Method(t, "ShiftVecReportFor", new[] { typeof(LocalTargetInfo), typeof(IntVec3) });
        }
        public static void Postfix(Verb __instance, object __result) { try { LabMortarAim.Note(__instance, __result); } catch { } }
    }
}
