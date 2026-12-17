using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>How much the mod writes to Player.log (setting logLevel).</summary>
    public enum TaiLogLevel { Off = 0, Summary = 1, Detailed = 2, Debug = 3 }

    /// <summary>
    /// The mod's one logger (0.5.0): every line of the mod in Player.log goes through here, so that a player's log lets
    /// the author reconstruct what each raid did and why.
    /// - Every line starts with "[HSK Tactical AI]". Raid lines carry "[raid #&lt;lord id&gt; &lt;faction&gt;]" and
    ///   "t=&lt;tick&gt; (&lt;date&gt;, &lt;hour&gt;h)": grep "[raid #12 " gives one raid's story.
    /// - Levels: Off (errors and warnings only), Summary (default: start-up block and 5-15 lines per raid), Detailed
    ///   (every phase and decision), Debug (duties and jobs per raider, rate-limited). An AI Lab run is at least Detailed.
    /// - Callers test the level before they build a string (TaiLog.Summary / Detailed / Debug are plain field reads).
    /// - Swallowed exceptions: Caught(site, e, lord), once per site and raid, never throws.
    /// </summary>
    public static class TaiLog
    {
        public const string Prefix = "[HSK Tactical AI] ";
        private const int SummaryLinesPerRaid = 13;   // + the withdraw and the end line, which are always written
        private const int HistoryPerRaid = 40;
        private const int RaidsKept = 20;

        // ---------------- level ----------------

        private static TaiLogLevel level = TaiLogLevel.Summary;

        public static TaiLogLevel Level => level;
        public static bool Summary => level >= TaiLogLevel.Summary;
        public static bool Detailed => level >= TaiLogLevel.Detailed;
        public static bool Debug => level >= TaiLogLevel.Debug;

        /// <summary>Reads the setting (an AI Lab run is at least Detailed) and switches the Debug-only job hook on or off.
        /// Called at load, when the setting changes and when the mod is switched on again.</summary>
        public static void ApplyLevel()
        {
            var s = TacticalAIMod.Settings;
            int l = s != null ? Mathf.Clamp(s.logLevel, 0, 3) : 1;
            if (AILab.Active && l < (int)TaiLogLevel.Detailed) l = (int)TaiLogLevel.Detailed;
            level = (TaiLogLevel)l;
            try { DebugJobHook.Set(Debug && s != null && s.enabled); }
            catch (Exception e) { Caught("TaiLog.ApplyLevel", e); }
        }

        public static string LevelName(int l) => ((TaiLogLevel)Mathf.Clamp(l, 0, 3)).ToString();

        // ---------------- plain lines ----------------

        /// <summary>A line that is not about one raid, at Summary level and above.</summary>
        public static void Msg(string text) { if (Summary) Verse.Log.Message(Prefix + text); }

        /// <summary>... at Detailed level and above (test TaiLog.Detailed before building the text).</summary>
        public static void Detail(string text) { if (Detailed) Verse.Log.Message(Prefix + text); }

        /// <summary>AI Lab lines: always written, as before 0.5.0.</summary>
        public static void Lab(string text) => Verse.Log.Message(Prefix + text);

        /// <summary>Warnings and errors are written at every level, Off included.</summary>
        public static void Warn(string text) => Verse.Log.Warning(Prefix + text);
        public static void Error(string text) => Verse.Log.Error(Prefix + text);

        // ---------------- raid tag and time stamp ----------------

        public static string Tag(AssaultPlan plan)
        {
            if (plan == null) return "[raid ?]";
            return plan.logTag ?? (plan.logTag = MakeTag(plan.lordId, plan.faction));
        }

        public static string Tag(Lord lord)
        {
            if (lord == null) return "[raid ?]";
            return AssaultPlanner.Plans.TryGetValue(lord.loadID, out var plan) ? Tag(plan) : MakeTag(lord.loadID, lord.faction);
        }

        private static string MakeTag(int lordId, Faction f)
        {
            string name = f?.Name ?? "?";
            name = name.Replace("]", ")").Replace("[", "(").Replace("\n", " ");
            if (name.Length > 28) name = name.Substring(0, 28).TrimEnd();
            return "[raid #" + lordId + " " + name + "]";
        }

        private static int stampHour = -1, stampMap = -1;
        private static string stampDate = "";

        /// <summary>"t=123456 (5th of Aprimay, 5501, 14h)": the game tick and the date at the map (cached per hour).</summary>
        public static string Stamp(Map map)
        {
            int now = 0;
            try
            {
                if (Current.Game == null || Find.TickManager == null) return "t=-";
                now = Find.TickManager.TicksGame;
                int hour = now / 2500, mapId = map != null ? map.uniqueID : -1;
                if (hour != stampHour || mapId != stampMap)
                {
                    stampHour = hour; stampMap = mapId;
                    Vector2 longLat = map != null ? Find.WorldGrid.LongLatOf(map.Tile) : Vector2.zero;
                    stampDate = GenDate.DateFullStringWithHourAt(Find.TickManager.TicksAbs, longLat);
                }
                return "t=" + now + " (" + stampDate + ")";
            }
            catch (Exception) { stampHour = -1; return "t=" + now; }   // no world yet (start-up): the tick alone
        }

        // ---------------- raid lines ----------------

        /// <summary>
        /// A Summary-level event of one raid. At Summary level a raid gets at most 13 of these plus its withdraw and end
        /// lines (`always`); what goes beyond is dropped with one note. The line is also kept in the raid's history for
        /// the support report. Test TaiLog.Summary before building the text.
        /// </summary>
        public static void Raid(AssaultPlan plan, string text, bool always = false)
        {
            if (!Summary || plan == null) return;
            if (level == TaiLogLevel.Summary && !always)
            {
                if (plan.logLines >= SummaryLinesPerRaid)
                {
                    if (!plan.logCapNoted)
                    {
                        plan.logCapNoted = true;
                        Write(plan, "further events of this raid are not written at log level Summary (set Detailed in the mod settings to see them all)", true);
                    }
                    return;
                }
                plan.logLines++;
            }
            Write(plan, text, true);
        }

        /// <summary>A Detailed-level line of one raid (phases, decisions). Test TaiLog.Detailed before building the text.</summary>
        public static void RaidDetail(AssaultPlan plan, string text)
        {
            if (Detailed && plan != null) Write(plan, text, false);
        }

        private static void Write(AssaultPlan plan, string text, bool keep)
        {
            string line = Tag(plan) + " " + Stamp(plan.map) + " " + text;
            if (keep)
            {
                if (plan.logHistory == null) plan.logHistory = new List<string>();
                if (plan.logHistory.Count < HistoryPerRaid) plan.logHistory.Add(line);
            }
            Verse.Log.Message(Prefix + line);
        }

        // ---------------- swallowed exceptions ----------------

        private static readonly HashSet<long> caught = new HashSet<long>();

        /// <summary>
        /// An exception the mod swallows (it carries on with its fallback): one line per site and raid, with the
        /// exception's type, message and first stack frame. `error`: written as an error (red in the dev log) instead
        /// of a warning. `fullStack`: the whole stack trace. Never throws.
        /// </summary>
        public static void Caught(string site, Exception e, int lordId = -1, bool error = false, bool fullStack = false, string note = null)
        {
            try
            {
                long key = ((long)(site ?? "").GetHashCode() << 32) ^ (uint)lordId;
                if (!caught.Add(key)) return;
                Exception inner = e;
                while (inner is TargetInvocationException && inner.InnerException != null) inner = inner.InnerException;
                string tag = "";
                if (lordId >= 0) tag = (AssaultPlanner.Plans.TryGetValue(lordId, out var plan) ? Tag(plan) : "[raid #" + lordId + "]") + " " + Stamp(plan?.map) + " ";
                string text = Prefix + tag + "exception in " + site + (note != null ? " (" + note + ")" : "") + ": "
                              + (inner != null ? inner.GetType().Name + ": " + inner.Message : "?")
                              + (fullStack ? "\n" + inner?.StackTrace : " " + FirstFrame(inner))
                              + (fullStack ? "" : " [logged once per raid; the mod carried on]");
                if (error) Verse.Log.Error(text); else Verse.Log.Warning(text);
            }
            catch (Exception) { }   // the logger itself must never break the game
        }

        public static void Caught(string site, Exception e, Lord lord, bool error = false, bool fullStack = false, string note = null) =>
            Caught(site, e, lord != null ? lord.loadID : -1, error, fullStack, note);

        public static void Caught(string site, Exception e, Pawn pawn, bool error = false)
        {
            int id = -1;
            try { Lord l = pawn?.GetLord(); if (l != null) id = l.loadID; }
            catch (Exception) { }
            Caught(site, e, id, error);
        }

        private static string FirstFrame(Exception e)
        {
            string st = e?.StackTrace;
            if (string.IsNullOrEmpty(st)) return "(no stack)";
            int nl = st.IndexOf('\n');
            string first = (nl >= 0 ? st.Substring(0, nl) : st).Trim();
            return first.Length > 200 ? first.Substring(0, 200) : first;
        }

        // ---------------- per-game state ----------------

        private static readonly Dictionary<int, IncidentParms> incoming = new Dictionary<int, IncidentParms>();
        private static readonly Dictionary<int, int> incomingTick = new Dictionary<int, int>();
        private static readonly Dictionary<int, long> lastDuty = new Dictionary<int, long>();
        private static readonly Dictionary<int, long> lastJob = new Dictionary<int, long>();
        private static int debugWindow = -1, debugInWindow, debugDropped, debugSinceReset;

        /// <summary>New game or load (GameComponent_RaidMemory.ResetStaticState). The finished raids of the session are kept
        /// for the support report; they are text only.</summary>
        public static void ResetForGame()
        {
            caught.Clear(); incoming.Clear(); incomingTick.Clear(); lastDuty.Clear(); lastJob.Clear();
            stampHour = -1;
            debugWindow = -1; debugInWindow = debugDropped = 0;
            OwnTransition = false;
        }

        // ---------------- raid lifecycle ----------------

        /// <summary>The raid incident, after the game resolved faction and strategy (the existing ResolveRaidStrategy postfix):
        /// kept by faction so that the arrival line can name strategy, arrival mode and points.</summary>
        public static void NoteIncoming(IncidentParms parms)
        {
            if (parms?.faction == null || Current.Game == null) return;
            incoming[parms.faction.loadID] = parms;
            incomingTick[parms.faction.loadID] = Find.TickManager.TicksGame;
        }

        public static string Band(float competence) => competence < 0.35f ? "dull" : competence < 0.7f ? "middling" : "sharp";

        /// <summary>"raid arrives" (or "raid resumed after a load"), written when the raid is first planned.</summary>
        public static void Arrives(AssaultPlan plan, Lord lord, List<Pawn> pawns)
        {
            if (!Summary || plan == null) return;
            if (plan.saved != null)
            {
                Raid(plan, "raid resumed after a load: " + pawns.Count + " raiders standing of " + plan.startCount + " (lost before the load " + plan.lostBefore
                           + "), first planned at t=" + plan.createdTick + ", goal " + plan.goal + ", intent " + plan.intent);
                return;
            }
            string strategy = "?", arrival = "?";
            float points = -1f;
            int fid = lord?.faction != null ? lord.faction.loadID : -1;
            if (fid >= 0 && incoming.TryGetValue(fid, out var parms) && incomingTick.TryGetValue(fid, out int t) && Find.TickManager.TicksGame - t < 5000)
            {
                strategy = parms.raidStrategy?.defName ?? "?";
                arrival = parms.raidArrivalMode?.defName ?? "?";
                points = parms.points;
            }
            float power = 0f;
            for (int i = 0; i < pawns.Count; i++) power += pawns[i].kindDef?.combatPower ?? 0f;
            Raid(plan, "raid arrives: strategy " + strategy + ", arrival " + arrival
                       + ", points " + (points >= 0f ? Mathf.RoundToInt(points).ToString() : "? (no raid incident seen)") + " (combat power " + Mathf.RoundToInt(power) + ")"
                       + ", " + pawns.Count + " raiders, tech " + (lord?.faction?.def != null ? lord.faction.def.techLevel.ToString() : "?")
                       + ", lord job " + (lord?.LordJob != null ? lord.LordJob.GetType().Name : "?")
                       + ", goal " + plan.goal + (plan.goal == RaidGoal.Assault ? "/" + plan.intent : "")
                       + ", competence " + Competence.Pct(plan.competence) + " (" + Band(plan.competence) + ")"
                       + (plan.competenceLeader != null ? ", leader " + plan.competenceLeader.LabelShort : ""));
        }

        /// <summary>"plan made": the mode and why, the odds, who defends.</summary>
        public static void PlanMade(AssaultPlan plan, Lord lord)
        {
            if (!Summary || plan == null) return;
            int drafted = 0, turrets = 0, turretsReady = 0;
            for (int i = 0; i < plan.defenders.Count; i++) if (plan.defenders[i] != null && plan.defenders[i].Drafted) drafted++;
            if (plan.map != null)
            {
                var buildings = plan.map.listerBuildings.allBuildingsColonist;
                for (int i = 0; i < buildings.Count; i++)
                    if (buildings[i] is Building_Turret tur) { turrets++; if (ForceEstimate.TurretReady(tur)) turretsReady++; }
            }
            string head = plan.phase == PlanPhase.Withdraw ? "plan made (withdrawing): " : plan.phase == PlanPhase.Converted ? "plan made (handed back to vanilla): " : "plan made: ";
            Raid(plan, head + "mode " + plan.mode
                       + (plan.pendingConvert ? " (a siege camp follows)" : "")
                       + (plan.crossing != CrossingMode.None ? ", crossing " + plan.crossing : "")
                       + ", " + Force(plan)
                       + ", defenders " + plan.defenders.Count + " (colonists who can fight " + plan.defenders.Count + ", drafted " + drafted
                       + ", turrets " + turretsReady + " ready of " + turrets + ")"
                       + (plan.mode == PlanMode.Breach ? ", breaches " + plan.breaches.Count : plan.mode == PlanMode.Walk || plan.mode == PlanMode.Standoff ? ", axes " + plan.axes.Count : "")
                       + (plan.op != RaidOp.None ? ", operation " + plan.op : "")
                       + ", objective " + plan.objective
                       + ", why: " + Clip(plan.capability, 400)
                       + (plan.goalWhy.Length > 0 ? "; goal: " + Clip(plan.goalWhy, 160) : ""));
        }

        /// <summary>"force 3.2/1.8 = 1.78 vs required 1.60" (attackers' score / defenders' score), or that it was not weighed.</summary>
        public static string Force(AssaultPlan plan)
        {
            if (plan.forceRatio < 0f) return "force not weighed";
            return "force " + (plan.forceA >= 0f ? plan.forceA.ToString("0.0") + "/" + plan.forceD.ToString("0.0") + " = " : "")
                   + plan.forceRatio.ToString("0.00") + " vs required " + plan.requiredRatio.ToString("0.00");
        }

        private static string Losses(Lord lord, AssaultPlan plan)
        {
            AssaultPlanner.Losses(lord, plan, out int lost, out int strength);
            AssaultPlanner.DefenderLosses(plan, out int down, out int total);
            return "losses " + lost + "/" + strength + ", defenders down " + down + "/" + total;
        }

        public static void HHour(AssaultPlan plan, Lord lord)
        {
            if (!Summary || plan == null) return;
            Raid(plan, "H-hour: " + plan.hHourReason + " (" + plan.mode + (plan.crossing != CrossingMode.None ? ", crossing " + plan.crossing : "")
                       + ", " + Force(plan) + ", " + Losses(lord, plan) + ", " + (Find.TickManager.TicksGame - plan.createdTick) + " ticks since arrival)");
        }

        /// <summary>A change of the plan: re-plan, conversion to a siege, hand-back to vanilla, a standoff that commits.</summary>
        public static void Change(AssaultPlan plan, Lord lord, string what)
        {
            if (!Summary || plan == null) return;
            Raid(plan, what + " (" + plan.mode + ", " + plan.phase + ", " + Force(plan) + ", " + Losses(lord, plan) + ")");
        }

        /// <summary>The last thing the planner noted about this raid (its notes are "a; b; c").</summary>
        public static string LastNote(AssaultPlan plan)
        {
            string c = plan?.capability;
            if (string.IsNullOrEmpty(c)) return "no note";
            int i = c.LastIndexOf("; ", StringComparison.Ordinal);
            return Clip(i >= 0 ? c.Substring(i + 2) : c, 240);
        }

        public static void Momentum(AssaultPlan plan, Lord lord, string text)
        {
            if (!Summary || plan == null) return;
            Raid(plan, text + " (" + plan.mode + ", " + plan.phase + ", " + Losses(lord, plan) + ", pressed on " + plan.pressOnTicks + " ticks so far)");
        }

        public static void Withdraws(AssaultPlan plan, Lord lord, string why)
        {
            if (!Summary || plan == null) return;
            Raid(plan, "withdraws: " + (why ?? "leaving") + " [" + plan.withdrawCause + "] (" + plan.mode + ", " + plan.phase + ", " + Losses(lord, plan)
                       + ", " + Force(plan) + ", " + (Find.TickManager.TicksGame - plan.createdTick) + " ticks since arrival"
                       + (plan.hHourTick >= 0 ? ", " + (Find.TickManager.TicksGame - plan.hHourTick) + " since H-hour" : ", before H-hour") + ")", always: true);
        }

        /// <summary>Is this the mod's own transition (the siege's "no artillery" memo sent by Momentum)?</summary>
        public static bool OwnTransition;

        /// <summary>A vanilla lord transition of a planned raid (or of the siege it became) that the mod did not cause.</summary>
        public static void VanillaTransition(Transition tr, Lord lord)
        {
            if (!Summary || OwnTransition || tr == null || lord == null) return;
            AssaultPlan plan = null;
            if (!AssaultPlanner.Plans.TryGetValue(lord.loadID, out plan))
                foreach (var kv in AssaultPlanner.Plans)
                    if (kv.Value.siegeLordId == lord.loadID) { plan = kv.Value; break; }
            if (plan == null) return;
            var sb = new StringBuilder();
            if (tr.triggers != null)
                for (int i = 0; i < tr.triggers.Count; i++)
                {
                    if (tr.triggers[i] == null) continue;
                    if (sb.Length > 0) sb.Append(" | ");
                    sb.Append(tr.triggers[i].GetType().Name);
                }
            Raid(plan, "vanilla transition: " + (lord.CurLordToil != null ? lord.CurLordToil.GetType().Name : "?") + " -> "
                       + (tr.target != null ? tr.target.GetType().Name : "?") + ", trigger " + (sb.Length > 0 ? sb.ToString() : "?")
                       + (tr.triggers != null && tr.triggers.Count > 1 ? " (one of these)" : "")
                       + " (lord job " + (lord.LordJob != null ? lord.LordJob.GetType().Name : "?") + ", plan " + plan.mode + ", " + plan.phase + ")");
        }

        // ---------------- raid end ----------------

        private class RaidStory { public string tag; public List<string> lines; }
        private static readonly List<RaidStory> finished = new List<RaidStory>();

        /// <summary>
        /// The end of a raid: its plan leaves the table (lord gone and nobody of it standing on the map, the map gone, or
        /// the planner switched off). One line: outcome, duration, what became of the raiders and the defenders, colony
        /// damage, what the faction's raid memory recorded. Built once per raid at any level, so that the support report
        /// has the last raids even when the log level was Off; written to the log from Summary up.
        /// </summary>
        public static void RaidEnd(AssaultPlan plan, string how = null)
        {
            if (plan == null || plan.endLogged) return;
            plan.endLogged = true;
            try
            {
                int n = 0, dead = 0, downed = 0, captured = 0, fled = 0, withLoot = 0, standing = 0;
                foreach (Pawn m in plan.members)
                {
                    if (m == null) continue;
                    n++;
                    if (m.Dead) dead++;
                    else if (m.IsPrisoner || (plan.faction != null && m.Faction != plan.faction)) captured++;
                    else if (m.MapHeld != plan.map) { fled++; if (plan.looters.Contains(m)) withLoot++; }
                    else if (m.Downed) downed++;
                    else standing++;
                }
                int defKilled = 0, defDowned = 0, defTaken = 0;
                for (int i = 0; i < plan.defenders.Count; i++)
                {
                    Pawn d = plan.defenders[i];
                    if (d == null) continue;
                    if (d.Dead) defKilled++;
                    else if (d.IsKidnapped() || d.Faction != Faction.OfPlayer) defTaken++;
                    else if (d.Downed) defDowned++;
                }
                int captives = Mathf.Max(plan.captives.Count, defTaken);
                string outcome =
                    how != null ? how
                    : n > 0 && fled == 0 && standing == 0 ? "wiped"
                    : plan.BeatenInCombat ? "beaten"
                    : plan.pressedOn && !plan.pressOnBroken ? "pressed on"
                    : plan.withdrawCause == WithdrawCause.PlunderSatisfied || plan.withdrawCause == WithdrawCause.SlavingDone || plan.withdrawCause == WithdrawCause.GoalComplete ? "left satisfied"
                    : plan.withdrawCause != WithdrawCause.None ? "withdrew"
                    : plan.mode == PlanMode.Siege ? "siege over"
                    : "ended";
                float damage = -1f;
                if (plan.map != null && plan.map.damageWatcher != null && plan.colonyDamageStart >= 0f)
                    damage = plan.map.damageWatcher.DamageTakenEver - plan.colonyDamageStart;
                int now = Find.TickManager.TicksGame;
                string memory = !TacticalAIMod.Settings.raidMemory ? "off"
                              : !plan.memoryDone ? "not written"
                              : plan.memoryOutcome.Length > 0 ? plan.memoryOutcome : "written";
                string lesson = null;
                if (plan.memoryDone && plan.faction != null) lesson = FactionMemory.Read(plan.faction)?.lastLesson;
                string text = "raid ends: " + outcome + " [" + plan.withdrawCause + "], " + plan.mode + ", lasted " + (now - plan.createdTick) + " ticks ("
                              + ((now - plan.createdTick) / 2500f).ToString("0.0") + " h)"
                              + (plan.hHourTick >= 0 ? ", H-hour at +" + (plan.hHourTick - plan.createdTick) : ", no H-hour")
                              + "; raiders " + (n + plan.lostBefore) + ": dead " + dead + ", downed " + downed + ", captured " + captured
                              + ", fled " + fled + " (" + withLoot + " with loot)" + (standing > 0 ? ", still standing " + standing : "")
                              + (plan.lostBefore > 0 ? ", lost before a load " + plan.lostBefore : "")
                              + ", captives taken " + captives
                              + "; defenders " + (plan.defenders.Count + plan.defendersDownBefore) + ": killed " + defKilled + ", downed " + defDowned
                              + (plan.defendersDownBefore > 0 ? ", down before a load " + plan.defendersDownBefore : "")
                              + "; colony damage " + (damage >= 0f ? Mathf.RoundToInt(damage).ToString() : "?") + (plan.saved != null ? " (since the load)" : "")
                              + (plan.pressedOn ? "; pressed on " + plan.pressOnTicks + " ticks" + (plan.pressOnBroken ? " (stopped by the defence)" : "") + ", escalations " + plan.escalations : "")
                              + "; memory: " + memory + (string.IsNullOrEmpty(lesson) ? "" : " | " + lesson);
                string line = Tag(plan) + " " + Stamp(plan.map) + " " + text;
                if (plan.logHistory == null) plan.logHistory = new List<string>();
                plan.logHistory.Add(line);
                finished.Add(new RaidStory { tag = Tag(plan), lines = plan.logHistory });
                if (finished.Count > RaidsKept) finished.RemoveAt(0);
                if (Summary) Verse.Log.Message(Prefix + line);
            }
            catch (Exception e) { Caught("TaiLog.RaidEnd", e, plan.lordId); }
        }

        // ---------------- start-up block ----------------

        public static readonly Dictionary<string, string> FailedPatchReasons = new Dictionary<string, string>();
        public static string CEBindingsResult = "not run";

        private static readonly string[][] Related =
        {
            // label, then lower-case fragments of the package id or the name (any one matches)
            new[] { "Combat Extended", "ceteam.combatextended" },
            new[] { "Hardcore SK core", "skyarkhangel.hsk" },
            new[] { "Enemy Self Preservation", "enemyselfpreservation", "enemy self preservation" },
            new[] { "Smarter Raid AI (pogo.ai)", "pogo.ai", "smarter raid ai" },
            new[] { "Raid Extension", "raidextension", "raid extension" },
            new[] { "Run and Gun", "runandgun", "run and gun" },
            new[] { "Yayo's Combat", "yayoscombat", "yayo's combat", "yayos combat" },
            new[] { "CAI 5000", "krkr.rule56", "cai 5000", "cai5000" },
            new[] { "Raid Tactics", "funstab.raidtactics", "raid tactics" },
        };

        private static void StartupLines(StringBuilder sb, string when)
        {
            var s = TacticalAIMod.Settings;
            Assembly asm = typeof(TacticalAIMod).Assembly;
            string info = null, built = null;
            try
            {
                foreach (object a in asm.GetCustomAttributes(false))
                {
                    if (a is AssemblyInformationalVersionAttribute iv) info = iv.InformationalVersion;
                    else if (a is AssemblyMetadataAttribute md && md.Key == "BuildDate") built = md.Value;
                }
            }
            catch (Exception e) { Caught("TaiLog.Startup.assembly", e); }
            Line(sb, "=== start-up: " + when + " ===");
            Line(sb, "mod: HSK Tactical AI " + TacticalAIMod.Version + ", assembly " + asm.GetName().Version + (info != null ? " (" + info + ")" : "")
                     + ", built " + (built ?? "?") + (s != null && s.enabled ? "" : " - SWITCHED OFF in the mod settings, nothing patched"));
            string ce = "not loaded";
            int own = -1, count = 0;
            var related = new List<string>();
            var incompatible = new List<string>();
            try
            {
                List<string> bad = TacticalAIMod.Content?.ModMetaData?.IncompatibleWith;
                var mods = LoadedModManager.RunningModsListForReading;
                count = mods.Count;
                for (int i = 0; i < mods.Count; i++) if (mods[i] == TacticalAIMod.Content) { own = i; break; }
                for (int i = 0; i < mods.Count; i++)
                {
                    ModContentPack m = mods[i];
                    if (m == null || i == own) continue;
                    string id = (m.PackageId ?? "").ToLowerInvariant(), name = (m.Name ?? "").ToLowerInvariant();
                    string where = " #" + (i + 1) + (own < 0 ? "" : i < own ? " (before)" : " (after)");
                    string ver = m.ModMetaData?.ModVersion;
                    for (int r = 0; r < Related.Length; r++)
                    {
                        bool hit = false;
                        for (int k = 1; k < Related[r].Length && !hit; k++) hit = id.Contains(Related[r][k]) || name.Contains(Related[r][k]);
                        if (!hit) continue;
                        related.Add(Related[r][0] + " [" + m.PackageId + (string.IsNullOrEmpty(ver) ? "" : " " + ver) + "]" + where);
                        if (r == 0) ce = (string.IsNullOrEmpty(ver) ? "loaded, no version in its About.xml" : ver) + " [" + m.PackageId + "]";
                        break;
                    }
                    if (bad != null)
                        for (int b = 0; b < bad.Count; b++)
                            if (bad[b] != null && id.StartsWith(bad[b].ToLowerInvariant(), StringComparison.Ordinal)) { incompatible.Add(m.Name + " [" + m.PackageId + "]" + where); break; }
                }
            }
            catch (Exception e) { Caught("TaiLog.Startup.mods", e); }
            Line(sb, "game: RimWorld " + VersionControl.CurrentVersionStringWithRev + "; Combat Extended: " + ce + "; CE bindings: " + CEBindingsResult);
            var failed = new List<string>();
            foreach (string f in TacticalAIMod.FailedPatches) failed.Add(f + " (" + (FailedPatchReasons.TryGetValue(f, out string why) ? why : "?") + ")");
            Line(sb, "Harmony: " + (TacticalAIMod.Patched ? TacticalAIMod.AppliedPatches + " patch classes applied" : "nothing patched (mod switched off)")
                     + "; skipped " + TacticalAIMod.SkippedPatches.Count
                     + (TacticalAIMod.SkippedPatches.Count > 0 ? " (target type or method not found: its optional mod is not loaded, or the mod renamed it): " + string.Join(", ", TacticalAIMod.SkippedPatches) : "")
                     + "; failed " + failed.Count + (failed.Count > 0 ? ": " + string.Join("; ", failed) : ""));
            Line(sb, "state: log level " + level + (s != null && (int)level != s.logLevel ? " (setting " + LevelName(s.logLevel) + ", raised for the AI Lab)" : "")
                     + "; AI Lab " + (AILab.Active ? "ACTIVE, run " + AILab.Config.runId : "inactive")
                     + "; dev mode " + (Prefs.DevMode ? "on" : "off")
                     + "; planned raids on the table " + AssaultPlanner.Plans.Count);
            Line(sb, "load order: Tactical AI is #" + (own + 1) + " of " + count + "; related mods: " + (related.Count > 0 ? string.Join(", ", related) : "none found")
                     + "; mods marked incompatible: " + (incompatible.Count > 0 ? "PRESENT: " + string.Join(", ", incompatible) : "none"));
            Line(sb, "settings changed from default: " + ChangedSettings(s));
        }

        private static string ChangedSettings(TacticalAISettings s)
        {
            if (s == null) return "?";
            var sb = new StringBuilder();
            int n = 0;
            try
            {
                var def = new TacticalAISettings();
                foreach (FieldInfo f in typeof(TacticalAISettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    object a = f.GetValue(s), b = f.GetValue(def);
                    if (!(a is bool || a is int || a is float || a is string)) continue;
                    if (a is float fa && b is float fb ? Mathf.Abs(fa - fb) < 0.00001f : Equals(a, b)) continue;
                    if (n++ > 0) sb.Append(", ");
                    sb.Append(f.Name).Append('=').Append(Val(a)).Append(" (default ").Append(Val(b)).Append(')');
                }
            }
            catch (Exception e) { Caught("TaiLog.ChangedSettings", e); }
            return n == 0 ? "none" : n + ": " + sb;
        }

        private static string Val(object o) =>
            o is float f ? f.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : o is bool b ? (b ? "on" : "off") : o?.ToString() ?? "null";

        private static void Line(StringBuilder sb, string text)
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(Prefix).Append(text);
        }

        /// <summary>The start-up block: once when the mod is loaded and once when a game is started or loaded.</summary>
        public static void Startup(string when)
        {
            if (!Summary) return;
            try
            {
                var sb = new StringBuilder();
                StartupLines(sb, when);
                Emit(sb.ToString());
            }
            catch (Exception e) { Caught("TaiLog.Startup", e); }
        }

        /// <summary>Lines that each start with the prefix, written as few log messages (RimWorld stops logging after 1000
        /// messages; one message per block also keeps the block together in Player.log).</summary>
        private static void Emit(string block)
        {
            const int max = 6000;
            int start = 0;
            while (start < block.Length)
            {
                int end = block.Length;
                if (end - start > max)
                {
                    end = block.LastIndexOf('\n', start + max, max);
                    if (end <= start) end = Mathf.Min(block.Length, start + max);
                }
                Verse.Log.Message(block.Substring(start, end - start));
                start = end < block.Length && block[end] == '\n' ? end + 1 : end;
            }
        }

        // ---------------- support report, raid dump ----------------

        /// <summary>
        /// The "Write support report" button: the start-up block, the raids now running and the last 20 finished raids
        /// of this session, in one block between two markers. Written at every log level. Returns the number of raids in it.
        /// </summary>
        public static int SupportReport()
        {
            int raids = 0;
            try
            {
                var sb = new StringBuilder();
                Line(sb, "=== HSK Tactical AI support report begin ===");
                StartupLines(sb, "support report");
                if (Current.Game != null && Current.ProgramState == ProgramState.Playing)
                {
                    Line(sb, "--- raids running now: " + AssaultPlanner.Plans.Count + " ---");
                    foreach (var plan in AssaultPlanner.Plans.Values)
                    {
                        raids++;
                        DumpPlan(sb, plan, members: false);
                        if (plan.logHistory != null) foreach (string l in plan.logHistory) Line(sb, "  " + l);
                    }
                }
                else Line(sb, "--- no game running ---");
                Line(sb, "--- finished raids of this session (last " + RaidsKept + " at most): " + finished.Count + " ---");
                foreach (var story in finished)
                {
                    raids++;
                    foreach (string l in story.lines) Line(sb, l);
                }
                Line(sb, "=== HSK Tactical AI support report end ===");
                string text = sb.ToString();
                Emit(text);
                try { GUIUtility.systemCopyBuffer = text; }
                catch (Exception) { }   // no clipboard: the log has it
            }
            catch (Exception e) { Caught("TaiLog.SupportReport", e, -1, true); }
            return raids;
        }

        private static void DumpPlan(StringBuilder sb, AssaultPlan plan, bool members)
        {
            Lord lord = null;
            if (plan.map?.lordManager != null)
                foreach (Lord l in plan.map.lordManager.lords) if (l.loadID == plan.lordId) { lord = l; break; }
            int now = Find.TickManager.TicksGame;
            Line(sb, Tag(plan) + " " + Stamp(plan.map) + " state: " + plan.mode + ", " + plan.phase + ", goal " + plan.goal + "/" + plan.intent
                     + ", lord " + (lord == null ? "gone" : (lord.LordJob?.GetType().Name ?? "?") + " in " + (lord.CurLordToil?.GetType().Name ?? "?") + ", " + lord.ownedPawns.Count + " pawns")
                     + ", age " + (now - plan.createdTick)
                     + (plan.hHourTick >= 0 ? ", H-hour +" + (plan.hHourTick - plan.createdTick) + " (" + plan.hHourReason + ")" : ", no H-hour (" + plan.hHourReason + ")")
                     + (plan.standoffTick >= 0 ? ", standing off since +" + (plan.standoffTick - plan.createdTick) : "")
                     + (plan.withdrawTick >= 0 ? ", withdrawing since +" + (plan.withdrawTick - plan.createdTick) : "")
                     + ", cause " + plan.withdrawCause + ", " + Force(plan) + ", " + Losses(lord, plan)
                     + ", competence " + Competence.Pct(plan.competence) + " (" + Band(plan.competence) + (plan.commandLost ? ", command lost" : "") + ")"
                     + ", momentum " + (plan.pressOn ? "high: " + plan.momentumWhy : plan.pressedOn ? "was high" : "no") + ", pressed on " + plan.pressOnTicks
                     + ", gather " + plan.gather + ", objective " + plan.objective + (plan.exitCell.IsValid ? ", exit " + plan.exitCell : ""));
            Line(sb, "  plan: " + plan.Describe());
            if (!members) return;
            foreach (Pawn p in plan.members)
            {
                if (p == null) continue;
                string state = p.Dead ? "dead" : p.Downed ? "downed" : !p.Spawned ? "off map" : p.GetLord() != lord ? "other lord (" + (p.GetLord()?.LordJob?.GetType().Name ?? "none") + ")" : "ok";
                PawnDuty duty = p.mindState?.duty;
                Line(sb, "  - " + p.LabelShort + " [" + (p.kindDef?.defName ?? "?") + "] " + state
                         + ", role " + (plan.roleOf.TryGetValue(p, out var role) ? role.ToString() : "-")
                         + (plan.axisOf.TryGetValue(p, out int axis) ? ", axis " + axis : "")
                         + (plan.breachOf.TryGetValue(p, out int bi) ? ", breach #" + bi + (plan.breachTeam.Contains(p) ? " (team)" : "") : "")
                         + (plan.entered.Contains(p) ? ", entered" : "")
                         + (p == plan.competenceLeader ? ", leader" : "")
                         + ", duty " + (duty?.def != null ? duty.def.defName + " @" + duty.focus : "-")
                         + ", job " + (p.CurJob != null ? p.CurJob.def.defName + (p.CurJob.targetA.IsValid ? " @" + p.CurJob.targetA : "") : "-")
                         + ", weapon " + (p.equipment?.Primary != null ? p.equipment.Primary.def.defName : "-")
                         + (p.Spawned ? ", at " + p.Position : ""));
            }
        }

        [DebugAction("HSK Tactical AI", "Dump raid state to log", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static void DumpRaidState()
        {
            try
            {
                Map map = Find.CurrentMap;
                var sb = new StringBuilder();
                int n = 0;
                Line(sb, "=== raid state dump begin (map " + (map != null ? map.uniqueID.ToString() : "?") + ") ===");
                foreach (var plan in AssaultPlanner.Plans.Values)
                {
                    if (plan.map != map) continue;
                    n++;
                    DumpPlan(sb, plan, members: true);
                }
                Line(sb, "=== raid state dump end: " + n + " planned raid(s) on this map, " + AssaultPlanner.Plans.Count + " in the game ===");
                Emit(sb.ToString());
            }
            catch (Exception e) { Caught("TaiLog.DumpRaidState", e, -1, true); }
        }

        // ---------------- Debug level: duties and jobs per raider ----------------

        /// <summary>At most 40 Debug lines per 60 ticks; what goes beyond is counted and reported in one line.</summary>
        private static bool DebugBudget()
        {
            int window = Find.TickManager.TicksGame / 60;
            if (window != debugWindow)
            {
                if (debugDropped > 0) Verse.Log.Message(Prefix + "debug: " + debugDropped + " line(s) dropped by the rate limit (40 per 60 ticks)");
                debugWindow = window; debugInWindow = 0; debugDropped = 0;
            }
            if (debugInWindow >= 40) { debugDropped++; return false; }
            debugInWindow++;
            // RimWorld stops logging after 1000 messages; a Debug-level session is asked for, so the count starts again
            if (++debugSinceReset >= 400) { debugSinceReset = 0; Verse.Log.ResetMessageCount(); }
            return true;
        }

        /// <summary>After the plan handed out duties: one line per raider whose duty changed. Test TaiLog.Debug first.</summary>
        public static void DebugDuties(Lord lord, AssaultPlan plan)
        {
            if (!Debug || lord == null || plan == null) return;
            var pawns = lord.ownedPawns;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                PawnDuty duty = p?.mindState?.duty;
                if (duty?.def == null) continue;
                long key = ((long)duty.def.shortHash << 32) ^ (uint)duty.focus.Cell.GetHashCode();
                if (lastDuty.TryGetValue(p.thingIDNumber, out long was) && was == key) continue;
                lastDuty[p.thingIDNumber] = key;
                if (!DebugBudget()) continue;
                Verse.Log.Message(Prefix + Tag(plan) + " " + Stamp(plan.map) + " debug duty: " + p.LabelShort + " -> " + duty.def.defName + " @" + duty.focus
                                  + " (role " + (plan.roleOf.TryGetValue(p, out var role) ? role.ToString() : "-") + ", " + plan.mode + ", " + plan.phase + ")");
            }
        }

        /// <summary>A raider of a planned raid starts a job (the Debug-only StartJob hook): one line when the job's kind
        /// changed, or every 250 ticks for the same kind.</summary>
        internal static void DebugJob(Pawn p, Job job, ThinkNode giver)
        {
            if (!Debug || p == null || job?.def == null || p.Faction == null || p.Faction == Faction.OfPlayer || AssaultPlanner.Plans.Count == 0) return;
            AssaultPlan plan = AssaultPlanner.PlanOf(p);
            if (plan == null) return;
            int now = Find.TickManager.TicksGame;
            long key = ((long)job.def.shortHash << 32) | (uint)(now / 250);
            if (lastJob.TryGetValue(p.thingIDNumber, out long was) && was == key) return;
            lastJob[p.thingIDNumber] = key;
            if (!DebugBudget()) return;
            PawnDuty duty = p.mindState?.duty;
            Verse.Log.Message(Prefix + Tag(plan) + " " + Stamp(plan.map) + " debug job: " + p.LabelShort + " starts " + job.def.defName
                              + (job.targetA.IsValid ? " @" + job.targetA : "") + " from " + (giver != null ? giver.GetType().Name : "?")
                              + " (duty " + (duty?.def != null ? duty.def.defName : "-") + ", at " + (p.Spawned ? p.Position.ToString() : "?") + ")");
        }

        private static string Clip(string s, int max) => s == null ? "" : s.Length <= max ? s : s.Substring(0, max) + "...";
    }

    /// <summary>
    /// Vanilla lord transitions of planned raids, with the trigger types of the transition that fired (0.5.0). A prefix on
    /// Transition.Execute: that runs only when a transition fires, not per tick.
    /// </summary>
    [HarmonyPatch(typeof(Transition), nameof(Transition.Execute))]
    public static class Patch_LogVanillaTransition
    {
        public static void Prefix(Transition __instance, Lord lord)
        {
            if (!TaiLog.Summary || TaiLog.OwnTransition || AssaultPlanner.Plans.Count == 0) return;
            try { TaiLog.VanillaTransition(__instance, lord); }
            catch (Exception e) { TaiLog.Caught("Patch_LogVanillaTransition", e, lord); }
        }
    }

    /// <summary>
    /// Debug level only: a postfix on Pawn_JobTracker.StartJob that names each job a planned raider starts. Applied when the
    /// log level is set to Debug and removed when it is lowered, so the other levels pay nothing for it. Not a
    /// [HarmonyPatch] class: the mod's patch-everything loop must not apply it.
    /// </summary>
    public static class DebugJobHook
    {
        private static bool on;
        private static MethodInfo target, postfix;

        public static void Set(bool want)
        {
            if (want == on || TacticalAIMod.Harmony == null) return;
            if (target == null) target = AccessTools.Method(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.StartJob));
            if (postfix == null) postfix = AccessTools.Method(typeof(DebugJobHook), nameof(Postfix));
            if (target == null || postfix == null) { TaiLog.Warn("debug job lines are off: Pawn_JobTracker.StartJob not found"); return; }
            if (want) TacticalAIMod.Harmony.Patch(target, postfix: new HarmonyMethod(postfix));
            else TacticalAIMod.Harmony.Unpatch(target, postfix);
            on = want;
        }

        /// <summary>The mod was switched off and every patch removed.</summary>
        public static void Forget() => on = false;

        public static void Postfix(Pawn ___pawn, Job newJob, ThinkNode jobGiver)
        {
            if (!TaiLog.Debug) return;
            try { TaiLog.DebugJob(___pawn, newJob, jobGiver); }
            catch (Exception e) { TaiLog.Caught("DebugJobHook", e, ___pawn); }
        }
    }
}
