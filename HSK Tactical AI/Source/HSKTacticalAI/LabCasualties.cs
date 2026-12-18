using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace HSKTacticalAI
{
    /// <summary>
    /// AI Lab: where and how raiders fall (role, before or after H-hour, distance to the nearest breach stack point and to the
    /// objective, in defender fire per the threat map, cause). Summed into the result as "casualties".
    /// </summary>
    public static class LabCasualties
    {
        public static readonly List<string> Lines = new List<string>();
        private static readonly Dictionary<string, int> counts = new Dictionary<string, int>();

        public static void Note(AssaultPlan plan, Pawn p, string cause)
        {
            try
            {
                string role = plan.breachTeam.Contains(p) ? "breacher" : plan.roleOf.TryGetValue(p, out var r) ? r.ToString() : "-";
                bool afterH = plan.hHourTick >= 0;
                float dStack = 999f;
                foreach (var bp in plan.breaches) if (bp.staging.IsValid) dStack = System.Math.Min(dStack, p.Position.DistanceTo(bp.staging));
                float dObj = plan.objective.IsValid ? p.Position.DistanceTo(plan.objective) : -1f;
                string band = dStack <= 5f ? "at stack" : dStack <= 15f ? "near stack" : dStack < 999f ? "far from stack" : "no stack";
                string key = (afterH ? "after" : "before") + "|" + role + "|" + band + "|" + cause;
                counts.TryGetValue(key, out int n);
                counts[key] = n + 1;
                if (Lines.Count < 80) Lines.Add((afterH ? "afterH" : "beforeH") + " " + role + " " + band + " (" + (int)dStack + ") obj " + (int)dObj + " " + cause + " phase " + plan.phase + " mode " + plan.mode);
            }
            catch (System.Exception e) { TaiLog.Caught("LabCasualties", e); }
        }

        public static string Summary() => string.Join("; ", counts.OrderByDescending(kv => kv.Value).Select(kv => kv.Value + "x " + kv.Key));
    }
}
