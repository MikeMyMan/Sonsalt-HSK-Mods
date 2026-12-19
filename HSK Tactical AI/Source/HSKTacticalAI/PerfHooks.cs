using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace HSKTacticalAI
{
    /// <summary>
    /// AI Lab only, switched on with -Extra profileHooks (performance review, playtest 2026-12-19): times every Prefix and
    /// Postfix of the mod's own patches, so that a hook on something the game does thousands of times a tick cannot hide
    /// between the sections of Perf. The timer itself costs about a tenth of a microsecond per call: read the calls and the
    /// order, not the last digit, and compare the totals only between runs that both have it on. Hooks that run on the
    /// render threads are left out (the counters are not thread-safe); DrawBench measures those by themselves.
    /// </summary>
    public static class PerfHooks
    {
        public static bool On;
        private static readonly Dictionary<MethodBase, string> keys = new Dictionary<MethodBase, string>();
        private static readonly string[] threaded = { "Patch_TrapHiddenDraw", "Patch_TrapHiddenDrawComps", "Patch_TrapHiddenPrint", "Patch_TrapHiddenPrintComps", "Prone" };

        private static readonly (Type type, string[] names)[] Inner =
        {
            (typeof(AssaultPlanner), new[] { "Create", "Build", "PlanBreach", "TickBreach", "Adapt", "TryFindNewEntrance", "PlanAssaultRoutes", "StandoffCommit", "FragOut", "ForceRatio", "ApplyDuties", "Convert", "HandBackOrLeave", "RemoveFinishedPlans", "Log", "ChooseAxes", "ChooseStandoff", "Objective", "SnapObjective", "Losses", "DefendersDownShare" }),
            (typeof(ThreatPathing), new[] { "TryFindRoute" }),
            (typeof(Targeting), new[] { "Score", "FocusOn", "FirstHit", "Dangerous" }), (typeof(FireDoctrine), new[] { "InCover" }), (typeof(Suppression), new[] { "State", "Level", "Defenders" }), (typeof(Competence), new[] { "Knows", "Of" }),
            (typeof(Verb), new[] { "CanHitTargetFrom" }),
            (typeof(Reinforcements), new[] { "Tick" }), (typeof(Momentum), new[] { "Tick", "TryEscalate", "TickSieges" }), (typeof(FieldFight), new[] { "Tick" }),
            (typeof(RaidIntel), new[] { "Tick" }), (typeof(Operations), new[] { "Tick" }), (typeof(Withdrawal), new[] { "Tick", "Begin", "ShouldWithdraw" }), (typeof(Crossing), new[] { "Hold" }),
            (typeof(CrewWeapons), new[] { "Tick", "TickLeaving" }), (typeof(Competence), new[] { "CheckCommand" }), (typeof(Outworks), new[] { "Holding" }), (typeof(RaidGoals), new[] { "Tick", "Roll" }),
            (typeof(Plunder), new[] { "IdleWithdraw" }), (typeof(PositionFinder), new[] { "Flood" }), (typeof(DefenceLayers), new[] { "Reinforce", "StateFor" }), (typeof(ForceEstimate), new[] { "PawnScore" }),
            (typeof(PawnGroupMakerUtility), new[] { "ChoosePawnGenOptionsByPoints" }), (typeof(PawnGenerator), new[] { "GeneratePawn" }),
        };

        public static void Attach()
        {
            if (On || TacticalAIMod.Harmony == null) return;
            On = true;
            var pre = new HarmonyMethod(AccessTools.Method(typeof(PerfHooks), nameof(Pre)));
            var post = new HarmonyMethod(AccessTools.Method(typeof(PerfHooks), nameof(Post)));
            int done = 0, failed = 0;
            foreach (MethodBase target in TacticalAIMod.Harmony.GetPatchedMethods().ToList())
            {
                var info = Harmony.GetPatchInfo(target);
                if (info == null) continue;
                foreach (Patch p in info.Prefixes.Concat(info.Postfixes))
                {
                    MethodInfo m = p.PatchMethod;
                    if (p.owner != TacticalAIMod.Harmony.Id || m?.DeclaringType == null || keys.ContainsKey(m)) continue;
                    string cls = m.DeclaringType.Name;
                    if (cls.StartsWith("Patch_Perf") || cls.StartsWith("Patch_Lab") || cls == nameof(PerfHooks) || threaded.Any(t => t == "Prone" ? cls.Contains("Render") : cls == t)) continue;
                    try
                    {
                        TacticalAIMod.Harmony.Patch(m, pre, post);
                        keys[m] = "hook." + cls.Replace("Patch_", "") + "." + m.Name;
                        done++;
                    }
                    catch (Exception e) { failed++; TaiLog.Lab("profileHooks: " + cls + "." + m.Name + " not timed: " + e.Message); }
                }
            }
            // the steps inside the planner and the base defence, by method name ("in." keys; nested ones are counted in their callers too)
            foreach (var (type, names) in Inner)
                foreach (MethodInfo m in AccessTools.GetDeclaredMethods(type).Where(x => names.Contains(x.Name) && !x.IsAbstract && !x.ContainsGenericParameters))
                    try
                    {
                        if (keys.ContainsKey(m)) continue;
                        TacticalAIMod.Harmony.Patch(m, pre, post);
                        keys[m] = "in." + type.Name + "." + m.Name;
                        done++;
                    }
                    catch (Exception e) { failed++; TaiLog.Lab("profileHooks: " + type.Name + "." + m.Name + " not timed: " + e.Message); }
            TaiLog.Lab("profileHooks: " + done + " hooks timed, " + failed + " failed");
        }

        private static void Pre(out long __state) { __state = Perf.Start(); }
        private static void Post(MethodBase __originalMethod, long __state)
        {
            if (__state != 0L && keys.TryGetValue(__originalMethod, out string k)) Perf.Stop(k, __state);
        }

        /// <summary>Nanoseconds one call of the trap drawing check takes, and how many things the map draws each frame.</summary>
        public static string DrawBench(Map map)
        {
            Thing t = map?.mapPawns.AllPawnsSpawned.FirstOrDefault();
            if (t == null) return "";
            var sw = Stopwatch.StartNew();
            const int n = 2000000;
            int shown = 0;
            for (int i = 0; i < n; i++) if (!(t is Building_Trap)) shown++;
            sw.Stop();
            return "trap check " + (sw.Elapsed.TotalMilliseconds * 1000000.0 / n).ToString("0.0") + " ns, dynamic things on the map " + (map.dynamicDrawManager?.DrawThings.Count ?? 0) + (shown == n ? "" : "!");
        }
    }
}
