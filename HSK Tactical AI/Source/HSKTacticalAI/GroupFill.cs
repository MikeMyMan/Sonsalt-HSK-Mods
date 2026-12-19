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
    /// Groups of nobody (playtest 2026-12-19: "find why Waster groups spawn with 0 or 1 people").
    ///
    /// The group maker only takes pawn kinds up to a price limit that grows with the points (maxPawnCostPerTotalPointsCurve).
    /// HSK's pawns cost more than vanilla's, its pirate curves stay low (about 170 at 1500 points; they are also out of
    /// order in the XML, so the later points are never reached), and it marks the cheapest pirate, the Thrasher (130), as a
    /// faction leader - and a group gets one leader at most. In a group whose other kinds are all over the limit (the
    /// pirate settlement: Pirate 195 and up) the first pick is the Thrasher and then nothing is left to pick: one man for
    /// 1500 points. A group with only snipers (220) has nobody at all.
    ///
    /// When a faction's group comes out with at most one man and over half its points unspent, it is picked again with the
    /// price limit raised step by step until it fills. The same points buy it, the same seed gives the same group (a
    /// site's announced head count stays true), and groups that fill normally are never touched.
    /// </summary>
    [HarmonyPatch(typeof(PawnGroupMakerUtility), nameof(PawnGroupMakerUtility.ChoosePawnGenOptionsByPoints))]
    public static class Patch_GroupFill
    {
        public static int Refilled;
        public static string LastWhy = "";

        public static void Postfix(float pointsTotal, List<PawnGenOption> options, PawnGroupMakerParms groupParms, ref IEnumerable<PawnGenOptionWithXenotype> __result)
        {
            try
            {
                var s = TacticalAIMod.Settings;
                if (s == null || !s.enabled || !s.fillGroups || __result == null || groupParms?.faction == null || options.NullOrEmpty()) return;
                if (groupParms.faction.IsPlayer || !groupParms.faction.def.humanlikeFaction) return;
                var got = __result as List<PawnGenOptionWithXenotype> ?? __result.ToList();
                __result = got;
                float spent = got.Sum(o => o.Cost);
                if (got.Count > 1 || spent > pointsTotal * 0.5f) return;
                float limit = PawnGroupMakerUtility.MaxPawnCost(groupParms.faction, pointsTotal, groupParms.raidStrategy, groupParms.groupKind);
                foreach (float f in new[] { 1.25f, 1.5f, 2f, 3f })
                {
                    float cap = Mathf.Min(limit * f, pointsTotal * 0.5f);   // never one man for everything
                    if (cap <= limit) return;
                    var again = Pick(pointsTotal, options, groupParms, cap);
                    if (again.Count <= Math.Max(1, got.Count)) continue;
                    __result = again;
                    Refilled++;
                    LastWhy = groupParms.faction.def.defName + " " + groupParms.groupKind?.defName + " " + pointsTotal.ToString("0") + " points: " + got.Count + " -> " + again.Count
                              + " (price limit " + limit.ToString("0") + " -> " + cap.ToString("0") + ")";
                    if (TaiLog.Summary) TaiLog.Msg("group filled: " + LastWhy);
                    return;
                }
            }
            catch (Exception e) { TaiLog.Caught("Patch_GroupFill", e); }
        }

        /// <summary>Vanilla's own pick loop (weights, leader rule, seed), with the given price limit.</summary>
        private static List<PawnGenOptionWithXenotype> Pick(float total, List<PawnGenOption> options, PawnGroupMakerParms parms, float cap)
        {
            var chosen = new List<PawnGenOptionWithXenotype>();
            if (parms.seed.HasValue) Rand.PushState(parms.seed.Value);
            try
            {
                float left = total, highest = -1f;
                bool leader = false;
                while (chosen.Count < 500)
                {
                    var can = PawnGroupMakerUtility.GetOptions(parms, parms.faction.def, options, total, left, cap, chosen, leader).Where(o => o.Cost <= left && o.Cost > 0f).ToList();
                    if (can.Count == 0) break;
                    highest = Mathf.Max(highest, can.Max(o => o.Cost));
                    if (!can.TryRandomElementByWeight(o => o.SelectionWeight * Weight.Evaluate(o.Cost / highest), out var pick)) break;
                    chosen.Add(pick);
                    left -= pick.Cost;
                    if (pick.Option.kind.factionLeader) leader = true;
                }
            }
            finally { if (parms.seed.HasValue) Rand.PopState(); }
            return chosen;
        }

        private static readonly SimpleCurve Weight = new SimpleCurve { new CurvePoint(0.2f, 0.01f), new CurvePoint(0.3f, 0.3f), new CurvePoint(0.5f, 1f) };
    }
}
