using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
#if !RW16
using System.Text.Json;
#endif
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// Settings of one automated lab run (Config\HSKTacticalAI_Lab.json). Every public field below is a JSON field of the
    /// same name (case-insensitive); a field left out keeps its default.
    ///
    /// Defender sizing (0.5.0). Up to 0.4.1 the Lab only knew `attackRatio`: the defenders were cut down to raid / 3, in
    /// the raid's own gear, with no turrets - a colony a third of the raid, which is why "assault only at 3:1" looked
    /// right in every Lab report and failed against real colonies. New fields:
    ///   "defenderSizing": "attackRatio" (default, as before: `defenders` spawned, cut to raid / `attackRatio`)
    ///                   | "colony" (a real HSK colony: `colonyDefenders` colonists whatever the raid's size, plus turrets;
    ///                     `attackRatio` and `defenders` are ignored)
    ///   "colonyDefenders": 8      colonists in "colony" sizing
    ///   "turrets": -1             powered turrets on the base's east side, facing the raid's entry, each with a charged
    ///                             battery beside it. -1 = the sizing's default (4 in "colony", 0 in "attackRatio");
    ///                             0 = none; any other number works in both sizings
    ///   "turretDef": ""           the turret's ThingDef; "" = Turret_MiniTurret, else the cheapest 1x1 unmanned gun turret
    ///   "defenderTier": ""        gear tier of the defenders: "" = `defenderGear` decides (matchRaid | fixed, as before)
    ///                             | "medieval" | "industrial" | "spacer": a gun and armour of that tier for everyone,
    ///                             independent of the raid (overrides matchRaid)
    /// Results gain "defenderSizing", "defenderTier", "turretsPlaced", "turretsReady" (powered / manned at the end of the
    /// run), "turretDef", and the planner's "standoffCommits" / "standoffReassessed".
    /// A realistic 0.5.0 check is {"defenderSizing":"colony","defenderTier":"industrial"} against raids of 1500-6000
    /// points: the raid should assault (planMode Walk or Breach), not stand off.
    ///
    /// Targets of opportunity (0.5.0, Momentum: a raid that meets little or no resistance presses on). To measure it the
    /// defence has to collapse while the raid is there:
    ///   "defenderCollapseTick": -1   this many ticks into the raid, all defenders but `defenderCollapseKeep` are downed
    ///                                (no bleeding), the ones nearest the raid first. -1 = never.
    ///   "defenderCollapseKeep": 1    how many stay on their feet (0 ends the run at once with "defendersDown" unless the
    ///                                raid is pressing on: then the Lab watches for 60 s more)
    /// Other ways to a weak defence: {"defenderMode":"lone"} (one colonist outside, alone), {"attackRatio":8} (a defender
    /// per eight raiders), {"defenders":1,"attackRatio":0}, or "defenderGear":"fixed" with a poor `defenderWeapon`.
    /// Scenarios to run: "colony" / "village" / "homestead" with {"defenderCollapseTick":1500} for the assault (expect
    /// momentumGained >= 1, pressOnTicks > 0, opportunityJobs > 0, no withdrawStartTick while it lasts, memoryOutcome
    /// "success"); the same with "settings":{"raidGoalOverride":"scout"} or "sabotage", or a raid too weak at planning
    /// (planMode Standoff), for escalations >= 1; "killbox" with a collapse for pressOnHotWays (raiders must not follow
    /// into the corridor while it is under fire). Compare each with "settings":{"pressOn":"false"}.
    /// Results gain "momentumGained", "momentumLost", "pressOnTicks" (planner ticks x 60 with momentum high, all raids),
    /// "escalations" (standoff / scout / sabotage / siege turned into an assault), "pressOnWhy" and "pressOnLostWhy" (the
    /// last reasons), "pressOnHeldExits" (planner ticks in which a raid would have left and did not),
    /// "opportunityJobs", "captureJobs", "doorJobs", "pressOnChases", "pressOnHotWays", "siegeAssaults", and
    /// "defendersCollapsed" (how many the Lab downed).
    ///
    /// Realistic bases (the player's colony screenshots, 2026-12-17: real bases are large, double-walled, with outworks, and
    /// their colonists are at work when the raid comes):
    ///   "scenario": "castle"       a 45x45 compound: outer wall with a door in each side, inner wall 4 cells in with its
    ///                              doors offset by 8 cells (the ring corridor between the walls is a second killing ground),
    ///                              a roofed house, stockpile and workshops inside, four outworks just beyond the outer
    ///                              corners (a turret behind sandbags with a battery). Turrets: `turrets` (-1 = 4 here in
    ///                              either sizing), in the outworks first, the rest on the inner corners.
    ///   "defenderStart": "work"    colonists start undrafted at work spots inside the base and are drafted
    ///                              `alertDelayTicks` (600) into the raid, then run to their posts ("posts" = as before)
    ///   "raidEdge": "random"       the raid's entry edge: east (as before) | north | south | west | random (by seed)
    ///   "batteryTopUp": true       the Lab's batteries are refilled every 2500 ticks (stand-in for generators)
    /// Results gain "defenderStart", "alertTick", "raidEdge", "outworks", "batteryTopUps".
    /// </summary>
    public class LabConfig
    {
        public string runId = "run";
        public string scenario = "killbox";   // killbox | open
        public float points = 1500f;
        public int seed = 12345;
        public bool tickSeed = false;
        public bool forceWave = false;          // the raid faction is a human-wave faction (Temperament)
        public string memoryPreset = "";        // "turrets": the raid faction already remembers turrets (survivors told it) - learned kits           // reseed Rand every tick from seed + tick (Patch_LabTickSeed): frame-rate independent dice
        public int defenders = 5;
        public int defenderShooting = 10;
        public string defenderWeapon = "";
        public string defenderGear = "matchRaid";   // matchRaid: defenders get the raiders' weapons, apparel and skills | fixed: defenderWeapon + defenderShooting
        public string faction = "";
        public int maxTicks = 60000;
        public string outDir = "";
        public bool quitWhenDone = true;
        public string speed = "ultrafast";    // game speed during the run: normal | fast | superfast | ultrafast
        public bool showcase = false;         // for recording: camera on the base, threat overlay on, windows left alone once it runs
        public bool aiEnabled = true;
        public bool forceRatioCheck = true;
        public int shields = 0;   // give this many raiders a body shield (one-handed gun if needed): shield-wall tests on any faction
        public float attackRatio = 3f;   // raiders per defender (playtest: "the attack ratio should be about 3 to 1"); 0 = keep `defenders`
        public string defenderSizing = "attackRatio";   // attackRatio: defenders = raid / attackRatio (as before) | colony: colonyDefenders colonists and turrets, whatever the raid
        public int colonyDefenders = 8;   // colony sizing: this many colonists
        public bool profileHooks;            // performance review: time every patch of the mod (PerfHooks)
        public string ambushType = "";     // caravanambush: LShaped, Linear, IED, Minefield (empty: the faction picks)
        public string ambushDetected = "";
        public string ambushToll = "";     // caravanambush, toll type: pay / refuse (empty: refuse) // caravanambush: yes / no (empty: the scout rolls)
        public string baseKind = "";       // assaultbase: camp, outpost, town or city (empty: by its defenders, as a settlement)
        public int baseSize = 40;         // assaultbase: the settlement's size in cells (colonyDefenders: the attacking squad)
        public int turrets = -1;          // powered turrets facing the raid: -1 = 4 in colony sizing, 0 otherwise
        public string turretDef = "";     // "" = Turret_MiniTurret, else the cheapest 1x1 unmanned gun turret
        public string defenderTier = "";  // "" = defenderGear decides | medieval | industrial | spacer
        public string startScenario = "NakedBrutality";   // ScenarioDef for the map (never Crashlanded: extra pawns)
        public Dictionary<string, string> settings = new Dictionary<string, string>();   // AI variant: setting name -> value (this run only)
        public Dictionary<string, float> memory = new Dictionary<string, float>();       // raid memory seed for the raid faction (FactionRaidMemory field -> value)
        public int leaderIntellectual = -1;   // tactical competence tests: the raid leader's Intellectual skill (-1 = as generated)
        public string leaderTrait = "";       // ... and this trait on the leader (TooSmart, SlowLearner, Dumb, ...), other intelligence traits removed
        public int traps = 0;                 // traps (IEDs and spike traps) on the raid's approach (east); killbox: some in the corridor
        public string defenderMode = "hold";   // hold | patrol | sally | door | lone | mix (LabDefenders)
        public float sallyRange = 6f;          // sally: how close the defenders go to the nearest raider
        public bool stripBreachMeans = false;  // take away the raid's own wall-breaking means before planning (breach kit tests)
        public int defenderCollapseTick = -1;  // this many ticks into the raid the defence collapses: all but defenderCollapseKeep are downed (Momentum tests)
        public int defenderCollapseKeep = 1;   // ... how many stay standing
        // realistic bases (0.5.0, the player's colony screenshots 2026-12-17)
        public string defenderStart = "posts"; // posts: drafted at their firing positions from the start (as before) | work: undrafted at
                                               // work spots inside the base, drafted alertDelayTicks into the raid, then they run to their posts
        public int alertDelayTicks = 600;      // work start: ticks from the raid's arrival to the draft
        public string raidEdge = "east";       // east (as before) | north | south | west | random (by seed): the edge the raid walks in from
        public string power = "room";          // room: the batteries stand in a roofed, walled power room inside the base and conduits
                                               // (under walls where they cross them) run to every turret - how players build it, and
                                               // what a raid can cut | local: a battery next to each turret, in the open (before 2026-12-17)
        public string raidRecord = "";         // A/B runs: file the raid's and the colonists' traits, skills and kit are written to (first
                                               // run) or rebuilt from (every later run) - the same raid in every variant (LabRaidRecord)
        public string generator = "";          // real generators for the power room: "" none | solar | wind | solarwind - placed in the open
                                               // next to the power room (both need open sky / free air), wired to it, sized to the turrets' draw.
                                               // HSK's fueled plants (steam, coal, chemfuel) need SK's fuel container and operating temperature,
                                               // the steam generator also water - not set up by the Lab. With a generator, batteryTopUp defaults off.
        public bool batteryTopUp = true;       // the Lab's batteries are refilled every 2500 ticks (a stand-in for the colony's generators:
                                               // a single charged battery ran flat after ~20k ticks and the turrets went dark)
    }

    /// <summary>
    /// Dev-only test harness. Active only when the game was started with -quicktest AND the lab config file exists,
    /// so it can never touch a normal game.
    /// </summary>
    public static class AILab
    {
        public static LabConfig Config { get; private set; }
        public static bool Active => Config != null;
        public static string ConfigPath => Path.Combine(GenFilePaths.ConfigFolderPath, "HSKTacticalAI_Lab.json");

        // ---------------- batches: several runs in one game launch (playtest 2026-12-18) ----------------
        // A Lab run took ~2 min, ~1.5 of it RimWorld start-up and map generation. Settings and Lab config need no restart
        // (the mod reads its settings live), only code and defs do. With HSKTacticalAI_LabBatch.json (a JSON array of Lab
        // configs) the runs follow one another in the same launch: after a run's result is written the counters are reset,
        // the settings put back as they were at the start, and a fresh quicktest game is started from the main menu.
        public static string BatchPath => Path.Combine(GenFilePaths.ConfigFolderPath, "HSKTacticalAI_LabBatch.json");
        public static List<string> Batch;
        public static int BatchIndex;
        public static bool PendingNewGame;
        private static Dictionary<System.Reflection.FieldInfo, object> settingsAtStart;

        /// <summary>The next run of the batch, if any: config, counters and settings prepared, a new game pending.</summary>
        public static bool AdvanceBatch()
        {
#if RW16
            return false;
#else
            if (Batch == null || BatchIndex + 1 >= Batch.Count) return false;
            BatchIndex++;
            Config = Parse(Batch[BatchIndex]);
            ResetCounters();
            PendingNewGame = true;
            TaiLog.Lab("AI Lab batch: run " + (BatchIndex + 1) + " of " + Batch.Count + " (" + Config.runId + ") - new game");
            return true;
#endif
        }

#if !RW16
        private static LabConfig Parse(string json)
        {
            var c = JsonSerializer.Deserialize<LabConfig>(json, new JsonSerializerOptions { IncludeFields = true, PropertyNameCaseInsensitive = true });
            if (c != null && string.IsNullOrEmpty(c.outDir)) c.outDir = Path.Combine(GenFilePaths.ConfigFolderPath, "HSKTacticalAI_LabResults");
            return c;
        }
#endif

        /// <summary>The settings as they were when the first run began; every later run starts from them again.</summary>
        public static void SnapshotOrRestoreSettings()
        {
            var s = TacticalAIMod.Settings;
            if (s == null) return;
            var fields = typeof(TacticalAISettings).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (settingsAtStart == null)
            {
                settingsAtStart = new Dictionary<System.Reflection.FieldInfo, object>();
                foreach (var f in fields) if (f.FieldType.IsValueType || f.FieldType == typeof(string)) settingsAtStart[f] = f.GetValue(s);
                return;
            }
            foreach (var kv in settingsAtStart) kv.Key.SetValue(s, kv.Value);
            if (!TacticalAIMod.Patched) TacticalAIMod.SetEnabled(true);
        }

        /// <summary>
        /// Counters between runs of a batch: every public static number of this assembly back to 0 (strings to ""), the few
        /// collections the results read cleared, and the fields that start elsewhere set back. Per-game state is reset by
        /// FactionMemory.ResetStaticState when the new game starts.
        /// </summary>
        public static void ResetCounters()
        {
            foreach (var t in typeof(AILab).Assembly.GetTypes())
            {
                if (t.IsGenericTypeDefinition || t == typeof(AILab)) continue;   // the batch's own index and state stay
                foreach (var f in t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                {
                    if (f.IsLiteral || f.IsInitOnly || (t == typeof(Perf) && f.Name == "Load")) continue;
                    try
                    {
                        if (f.FieldType == typeof(int)) f.SetValue(null, 0);
                        else if (f.FieldType == typeof(long)) f.SetValue(null, 0L);
                        else if (f.FieldType == typeof(float)) f.SetValue(null, 0f);
                        else if (f.FieldType == typeof(double)) f.SetValue(null, 0d);
                        else if (f.FieldType == typeof(string)) f.SetValue(null, "");
                    }
                    catch (Exception e) { TaiLog.Caught("AILab.ResetCounters " + t.Name + "." + f.Name, e); }
                }
            }
            AntiTurret.MinSmokeTurretDist = 999;
            AntiTurret.LineTargets.Clear();
            FireDoctrine.Decisions.Clear(); FireDoctrine.Skipped.Clear();
        }

        static AILab()
        {
            try
            {
                if (!GenCommandLine.CommandLineArgPassed("quicktest") || !File.Exists(ConfigPath)) return;
#if RW16
                Config = LabJson.ReadConfig(File.ReadAllText(ConfigPath));
#else
                Config = JsonSerializer.Deserialize<LabConfig>(File.ReadAllText(ConfigPath), new JsonSerializerOptions { IncludeFields = true, PropertyNameCaseInsensitive = true });
                if (File.Exists(BatchPath))
                {
                    using (var doc = JsonDocument.Parse(File.ReadAllText(BatchPath)))
                        Batch = doc.RootElement.EnumerateArray().Select(e => e.GetRawText()).ToList();
                    if (Batch.Count > 0) { BatchIndex = 0; Config = Parse(Batch[0]); }
                }
#endif
                if (Config != null && string.IsNullOrEmpty(Config.outDir)) Config.outDir = Path.Combine(GenFilePaths.ConfigFolderPath, "HSKTacticalAI_LabResults");
            }
            catch (Exception e)
            {
                TaiLog.Error("AI Lab config could not be read: " + e.Message);
                Config = null;
            }
        }
    }

    /// <summary>
    /// Lab runs: quicktest's setup with a deterministic world (seeded RNG) and a chosen start scenario instead of the
    /// hardcoded Crashlanded (which brings extra pawns and things that distract the raid). Default: Naked Brutality
    /// (HSK patches it into "Exiled": one naked colonist, some materials and ship debris scattered).
    /// </summary>
    [HarmonyPatch(typeof(Root_Play), nameof(Root_Play.SetupForQuickTestPlay))]
    public static class Patch_QuickTestSeed
    {
        public static bool Prefix()
        {
            if (!AILab.Active) return true;
            Rand.PushState(AILab.Config.seed);
            try
            {
                Current.ProgramState = ProgramState.Entry;
                Game.ClearCaches();
                Current.Game = new Game();
                Current.Game.InitData = new GameInitData();
                ScenarioDef sd = DefDatabase<ScenarioDef>.GetNamedSilentFail(AILab.Config.startScenario ?? "")
                                 ?? DefDatabase<ScenarioDef>.GetNamedSilentFail("NakedBrutality") ?? ScenarioDefOf.Crashlanded;
                Current.Game.Scenario = sd.scenario;
                Find.Scenario.PreConfigure();
                Current.Game.storyteller = new Storyteller(StorytellerDefOf.Cassandra, DifficultyDefOf.Rough);
                Current.Game.World = WorldGenerator.GenerateWorld(0.3f, GenText.RandomSeedString(), OverallRainfall.Normal, OverallTemperature.Normal, OverallPopulation.Normal, LandmarkDensity.Normal);
                Find.GameInitData.ChooseRandomStartingTile();
                Find.GameInitData.mapSize = 250;
                Find.Scenario.PostIdeoChosen();
                TaiLog.Lab("AI Lab start scenario: " + sd.defName);
            }
            finally { Rand.PopState(); }
            return false;
        }
    }

    public class GameComponent_AILab : GameComponent
    {
        private enum State { Waiting, Settling, Running, Done, Quitting, UiTest }

        // settings-window test (scenario "settingsui"): the real mod settings window, scrolled through, searched, the master
        // switch flipped off and on; drawing errors end up in the log
        private readonly Stopwatch uiClock = new Stopwatch();
        private int uiPhase = -1;
        public static string UiPhaseNote = "";

        private void UiTestUpdate()
        {
            var mod = LoadedModManager.GetMod<TacticalAIMod>();
            if (!uiClock.IsRunning) uiClock.Start();
            int phase = (int)(uiClock.Elapsed.TotalSeconds / 10.0);
            if (mod != null && !Find.WindowStack.Windows.Any(w => w is Dialog_ModSettings) && phase < 8) Find.WindowStack.Add(new Dialog_ModSettings(mod));
            if (phase == uiPhase) return;
            uiPhase = phase;
            switch (phase)
            {
                case 0: SettingsWindow.LabView(0f, ""); break;
                case 1: SettingsWindow.LabView(1200f, ""); break;
                case 2: SettingsWindow.LabView(99999f, ""); break;
                case 3: SettingsWindow.LabView(0f, "breach"); break;
                case 4: SettingsWindow.LabView(0f, ""); TacticalAIMod.Settings.assaultPlanner = false; break;
                case 5: TacticalAIMod.Settings.assaultPlanner = true; TacticalAIMod.SetEnabled(false); break;
                case 6: TacticalAIMod.SetEnabled(true); TacticalAIMod.Settings.equipRaiders = true; TacticalAIMod.Settings.maxAxes = 2; break;
                case 7: TacticalAIMod.Settings.equipRaiders = false; TacticalAIMod.Settings.maxAxes = 3; break;
                default:
                    foreach (var w in Find.WindowStack.Windows.Where(w => w is Dialog_ModSettings).ToList()) Find.WindowStack.TryRemove(w, false);
                    outcome = TacticalAIMod.Patched ? "uiOk" : "uiNotRepatched";
                    state = State.Done;
                    WriteResults();
                    return;
            }
            UiPhaseNote += phase + ":" + (TacticalAIMod.Patched ? "p" : "u") + " ";
            TaiLog.Lab("AI Lab settings UI phase " + phase);
        }

        private State state = State.Waiting;
        private Map map;
        private IntVec3 center;
        private CellRect killZone = CellRect.Empty;
        private readonly List<Pawn> defenders = new List<Pawn>();
        private readonly List<Pawn> raiders = new List<Pawn>();
        private readonly List<Pawn> livestock = new List<Pawn>();   // homestead: the colony's animals (plunder targets)
        private Faction raidFaction;
        private int stateTick, raidStartTick, firstDefenderDownTick = -1, firstRaiderDownTick = -1;
        private int doneFrames;
        private string outcome = "";
        private string notes = "";

        // metrics
        private double exposureSum;
        private long raiderTicksAlive, raiderTicksInFire, raiderTicksInKillZone;
        private long raiderProneTicks, raiderSuppressedTicks, raiderHunkerTicks;
        private double threatMsSum, threatMsMax;
        private long ticksRun;
        private readonly Stopwatch realTime = new Stopwatch();

        public GameComponent_AILab(Game game) { }

        private static TimeSpeed LabSpeed()
        {
            switch ((AILab.Config.speed ?? "").ToLowerInvariant())
            {
                case "normal": return TimeSpeed.Normal;
                case "fast": return TimeSpeed.Fast;
                case "superfast": return TimeSpeed.Superfast;
                default: return TimeSpeed.Ultrafast;
            }
        }

        private bool showcaseStarted;
        private static readonly System.Reflection.FieldInfo slowerField = HarmonyLib.AccessTools.Field(typeof(TimeSlower), "forceNormalSpeedUntil");

        public override void GameComponentUpdate()
        {
            if (!AILab.Active || Current.ProgramState != ProgramState.Playing || GameComponent_LabBaseAssault.Active || GameComponent_LabAmbush.Active || GameComponent_LabWorld.Active || GameComponent_LabCheckpoint.Active) return;
            bool showcase = AILab.Config.showcase;
            // keep the run moving: no pausing dialogs (a showcase leaves windows alone once the raid runs: settings, inspect)
            var ws = Find.WindowStack;
            if (state == State.UiTest) { UiTestUpdate(); return; }
            if (ws != null && (!showcase || state == State.Waiting || state == State.Settling))
            {
                foreach (Window w in ws.Windows.ToList())
                    if (w.forcePause || w.absorbInputAroundWindow) ws.TryRemove(w, false);
            }
            if (state == State.Settling || state == State.Running)
            {
                // the Lab's speed (ultrafast by default); a showcase may be paused or slowed by hand while recording
                if (!showcase && Find.TickManager.CurTimeSpeed != LabSpeed()) Find.TickManager.CurTimeSpeed = LabSpeed();
                // RimWorld drops to normal speed while colonists are under fire (TimeSlower): in a measurement run that caps
                // the game at 60 ticks/s and hides what the raid really costs (s1 suite: every fight read exactly 60)
                if (!showcase && slowerField != null && Find.TickManager.slower != null) slowerField.SetValue(Find.TickManager.slower, 0);
                if (showcase && !showcaseStarted && state == State.Running)
                {
                    showcaseStarted = true;
                    Find.TickManager.CurTimeSpeed = LabSpeed();
                    TacticalAIMod.Settings.showThreatOverlay = true;
                    if (map != null) Find.CameraDriver.JumpToCurrentMapLoc(center);
                }
                else if (showcase && state == State.Settling && Find.TickManager.CurTimeSpeed != TimeSpeed.Ultrafast) Find.TickManager.CurTimeSpeed = TimeSpeed.Ultrafast;
            }
            else if (state == State.Waiting && Find.TickManager.Paused)
            {
                Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;
            }
            if (state == State.Done && AILab.Config.quitWhenDone && ++doneFrames > 30)
            {
                state = State.Quitting;
                // a batch: the next run in a fresh quicktest game, same launch (Patch_LabBatchNext starts it from the menu)
                if (AILab.AdvanceBatch()) { GenScene.GoToMainMenu(); return; }
                TaiLog.Lab("AI Lab finished, quitting.");
                Root.Shutdown();
            }
        }

        public override void GameComponentTick()
        {
            if (!AILab.Active || GameComponent_LabBaseAssault.Active || GameComponent_LabAmbush.Active || GameComponent_LabWorld.Active || GameComponent_LabCheckpoint.Active) return;   // assaultbase, caravanambush: their own components
            try
            {
                int now = Find.TickManager.TicksGame;
                switch (state)
                {
                    case State.Waiting:
                        map = Find.CurrentMap;
                        if (map == null || now < 120) return;
                        BuildScenario();
                        state = State.Settling;
                        stateTick = now;
                        break;
                    case State.Settling:
                        if (now - stateTick < 300) return;
                        if (AILab.Config.scenario == "settingsui") { state = State.UiTest; return; }
                        // arrival tests: the threat map must have read the defence before the raid is sent (max 50 s)
                        if (!string.IsNullOrEmpty(TacticalAIMod.Settings.arrivalOverride) && now - stateTick < 3000
                            && (MapComponent_TacticalAI.For(map)?.Threat?.CompletedCycles ?? 0) == 0) return;
                        Perf.On = true; if (AILab.Config.profileHooks) PerfHooks.Attach();   // before the raid: its planning is the longest single step
                        SpawnRaid();
                        state = raiders.Count > 0 ? State.Running : State.Done;
                        if (raiders.Count == 0) { outcome = "noRaid"; WriteResults(); }
                        raidStartTick = now;
                        LabDefenders.Init(map, center, defenders);
                        realTime.Restart();
                        break;
                    case State.Running:
                        RunTick(now);
                        break;
                }
            }
            catch (Exception e)
            {
                TaiLog.Error("AI Lab error: " + e);
                outcome = "labError";
                notes += e.Message + " ";
                state = State.Done;
                WriteResults();
            }
        }

        // ---------------- scenario ----------------

        private void BuildScenario()
        {
            var cfg = AILab.Config;
            if (ColonySizing(cfg)) cfg.defenders = Math.Max(1, cfg.colonyDefenders);   // the scenario builders place `defenders` positions
            center = FindOpenCenter();
            var area = CellRect.CenteredOn(center, cfg.scenario == "village" ? 30 : cfg.scenario == "castle" ? 32 : 22).ClipInsideMap(map);
            ClearArea(area);
            ThingDef stuffWall = GenStuff.DefaultStuffFor(ThingDefOf.Wall);
            ThingDef sandbags = DefDatabase<ThingDef>.GetNamedSilentFail("Sandbags");
            var positions = new List<IntVec3>();

            if (cfg.scenario == "fortress")
            {
                // closed 15x15 walled base with a door (raiders can't open it): the raid has to breach
                var bx = CellRect.CenteredOn(center, 7);
                foreach (IntVec3 c in bx.EdgeCells)
                {
                    if (c.x == bx.maxX && c.z == center.z) continue;
                    Place(ThingDefOf.Wall, c, stuffWall);
                }
                Place(ThingDefOf.Door, new IntVec3(bx.maxX, 0, center.z), GenStuff.DefaultStuffFor(ThingDefOf.Door));
                for (int dz = -3; dz <= 3; dz++)
                {
                    if (sandbags != null && dz != 0) Place(sandbags, new IntVec3(bx.maxX - 3, 0, center.z + dz));
                    if (positions.Count < cfg.defenders) positions.Add(new IntVec3(bx.maxX - 4 - (Math.Abs(dz) % 2), 0, center.z + dz));
                }
                killZone = CellRect.Empty;
            }
            else if (cfg.scenario == "detour")
            {
                // a single wall between the raid and the defenders, open at both ends (~10 cells around):
                // breaking through it is pointless; a sensible raider walks around
                for (int dz = -10; dz <= 10; dz++) Place(ThingDefOf.Wall, center + new IntVec3(9, 0, dz), stuffWall);
                for (int dz = -6; dz <= 6; dz++)
                {
                    if (sandbags != null) Place(sandbags, center + new IntVec3(3, 0, dz));
                    if (Math.Abs(dz) % 2 == 0 && positions.Count < cfg.defenders) positions.Add(center + new IntVec3(2, 0, dz));
                }
                killZone = new CellRect(center.x + 8, center.z - 10, 3, 21).ClipInsideMap(map);
            }
            else if (cfg.scenario == "mountain")
            {
                // a base carved into a rock mass under thick roof: 37x37 rock, 13x13 room inside (every cell within 6.9 of a
                // roof holder, so the thick roof stays up), ONE 1-wide tunnel to the east (the funnel); defenders behind
                // sandbags facing the tunnel mouth
                ThingDef rock = NaturalRockDef();
                // asymmetric like real mountain bases: rock 4 thick to the west, 6 north/south, 12 on the tunnel side (east)
                var room = CellRect.CenteredOn(center, 6);
                var mass = CellRect.FromLimits(room.minX - 4, room.minZ - 6, room.maxX + 12, room.maxZ + 6).ClipInsideMap(map);
                foreach (IntVec3 c in mass)
                {
                    map.roofGrid.SetRoof(c, RoofDefOf.RoofRockThick);
                    bool tunnel = c.z == center.z && c.x > room.maxX;
                    if (room.Contains(c) || tunnel) continue;
                    if (rock != null) GenSpawn.Spawn(ThingMaker.MakeThing(rock), c, map);
                }
                for (int dz = -3; dz <= 3; dz++)
                {
                    if (sandbags != null && dz != 0) Place(sandbags, new IntVec3(room.maxX - 3, 0, center.z + dz));
                    if (positions.Count < cfg.defenders) positions.Add(new IntVec3(room.maxX - 4 - (Math.Abs(dz) % 2), 0, center.z + dz));
                }
                killZone = new CellRect(room.maxX - 3, center.z - 1, mass.maxX - room.maxX + 4, 3).ClipInsideMap(map);
                notes += "rock=" + (rock?.defName ?? "none") + " ";
            }
            else if (cfg.scenario == "bridge")
            {
                // a deep river across the whole map east of the defenders, one wooden bridge facing them and a shallow
                // ford 40 cells away; defenders behind sandbags facing the bridge
                TerrainDef deep = DefDatabase<TerrainDef>.GetNamedSilentFail("WaterDeep") ?? TerrainDefOf.WaterDeep;
                TerrainDef shallow = DefDatabase<TerrainDef>.GetNamedSilentFail("WaterShallow") ?? TerrainDefOf.WaterShallow;
                TerrainDef bridgeT = DefDatabase<TerrainDef>.GetNamedSilentFail("Bridge");
                int rx0 = center.x + 12, rx1 = center.x + 16;
                for (int z = 0; z < map.Size.z; z++)
                for (int x = rx0; x <= rx1; x++)
                {
                    var c = new IntVec3(x, 0, z);
                    if (!c.InBounds(map)) continue;
                    foreach (Thing t in c.GetThingList(map).ToList())
                        if (!(t is Pawn) && t.def.destroyable && !t.Destroyed) t.Destroy(DestroyMode.Vanish);
                    bool onBridge = Math.Abs(z - center.z) <= 1;
                    bool ford = Math.Abs(z - (center.z + 40)) <= 1 || Math.Abs(z - (center.z - 40)) <= 1;
                    map.terrainGrid.SetTerrain(c, onBridge && bridgeT != null ? bridgeT : ford ? shallow : deep);
                }
                for (int dz = -6; dz <= 6; dz++)
                {
                    if (sandbags != null) Place(sandbags, center + new IntVec3(5, 0, dz));
                    if (Math.Abs(dz) % 3 == 0 && positions.Count < cfg.defenders) positions.Add(center + new IntVec3(4, 0, dz));
                }
                killZone = new CellRect(rx0, center.z - 1, rx1 - rx0 + 1, 3).ClipInsideMap(map);
                notes += "bridge=" + (bridgeT?.defName ?? "none") + " ";
            }
            else if (cfg.scenario == "island" || cfg.scenario == "islanddoor")
            {
                // a base no raider can walk to (HSK dev question: "settling on a part of the map with deep water around and
                // using bridges at the tribal tech level" drops TPS): a ring of deep water 14-19 cells out. islanddoor: one
                // bridge to the east with a wall and a door across it - reachable only through the door
                TerrainDef deep = DefDatabase<TerrainDef>.GetNamedSilentFail("WaterDeep") ?? TerrainDefOf.WaterDeep;
                TerrainDef bridgeT = DefDatabase<TerrainDef>.GetNamedSilentFail("Bridge");
                bool door = cfg.scenario == "islanddoor";
                foreach (IntVec3 c in GenRadial.RadialCellsAround(center, 19.5f, true))
                {
                    if (!c.InBounds(map) || c.DistanceTo(center) < 14f) continue;
                    foreach (Thing t in c.GetThingList(map).ToList())
                        if (!(t is Pawn) && t.def.destroyable && !t.Destroyed) t.Destroy(DestroyMode.Vanish);
                    bool onBridge = door && bridgeT != null && c.x > center.x && Math.Abs(c.z - center.z) <= 1;
                    map.terrainGrid.SetTerrain(c, onBridge ? bridgeT : deep);
                }
                if (door && bridgeT != null)
                {
                    // the bridge's inner end: a wall across it with a door in the middle
                    int wx = center.x + 13;
                    for (int dz = -2; dz <= 2; dz++)
                    {
                        var c = new IntVec3(wx, 0, center.z + dz);
                        if (dz == 0) Place(ThingDefOf.Door, c, GenStuff.DefaultStuffFor(ThingDefOf.Door));
                        else Place(ThingDefOf.Wall, c, stuffWall);
                    }
                }
                // defenders behind sandbags in a ring around the middle
                foreach (IntVec3 c in GenRadial.RadialCellsAround(center, 6.5f, false))
                {
                    if (c.DistanceTo(center) < 6f) continue;
                    if (sandbags != null) Place(sandbags, c);
                }
                for (int i = 0; i < 8 && positions.Count < cfg.defenders; i++)
                {
                    float a = i * (float)Math.PI / 4f;
                    positions.Add(center + new IntVec3((int)Math.Round(Math.Cos(a) * 5.0), 0, (int)Math.Round(Math.Sin(a) * 5.0)));
                }
                notes += (door ? "island with a bridge and a door" : "island, no way across") + " ";
            }
            else if (cfg.scenario == "bunker")
            {
                // a closed, roofed 11x11 room with wooden floor and wooden furniture and one door (east): defenders
                // inside; for gas and heat tactics (and breaching)
                var bx = CellRect.CenteredOn(center, 5);
                TerrainDef woodFloor = DefDatabase<TerrainDef>.GetNamedSilentFail("WoodPlankFloor");
                ThingDef wood = DefDatabase<ThingDef>.GetNamedSilentFail("WoodLog");
                var edge = new HashSet<IntVec3>(bx.EdgeCells);
                foreach (IntVec3 c in bx)
                {
                    map.roofGrid.SetRoof(c, RoofDefOf.RoofConstructed);
                    if (edge.Contains(c))
                    {
                        if (c.x == bx.maxX && c.z == center.z) continue;
                        Place(ThingDefOf.Wall, c, stuffWall);
                    }
                    else if (woodFloor != null) map.terrainGrid.SetTerrain(c, woodFloor);
                }
                Place(ThingDefOf.Door, new IntVec3(bx.maxX, 0, center.z), GenStuff.DefaultStuffFor(ThingDefOf.Door));
                string[] furniture = { "Table2x2c", "DiningChair", "Shelf", "Bed" };
                for (int i = 0; i < furniture.Length; i++)
                {
                    ThingDef f = DefDatabase<ThingDef>.GetNamedSilentFail(furniture[i]);
                    if (f == null) continue;
                    bool woody = f.MadeFromStuff && wood != null && f.stuffCategories != null && f.stuffCategories.Contains(StuffCategoryDefOf.Woody);
                    try { Place(f, new IntVec3(bx.minX + 2 + i * 2, 0, bx.minZ + 2), woody ? wood : null); } catch { }
                }
                for (int dz = -2; dz <= 2; dz++)
                    if (positions.Count < cfg.defenders) positions.Add(new IntVec3(bx.maxX - 3, 0, center.z + dz));
                killZone = CellRect.Empty;
            }
            else if (cfg.scenario == "colony")
            {
                // defenders behind sandbags in the open, three wooden huts (north, south, west) and two ripening crop
                // fields: what an arson raid burns
                for (int dz = -6; dz <= 6; dz++)
                {
                    if (sandbags != null) Place(sandbags, center + new IntVec3(3, 0, dz));
                    if (Math.Abs(dz) % 3 == 0 && positions.Count < cfg.defenders) positions.Add(center + new IntVec3(2, 0, dz));
                }
                ThingDef woodWall = DefDatabase<ThingDef>.GetNamedSilentFail("ClapboardWall") ?? DefDatabase<ThingDef>.GetNamedSilentFail("LogWall") ?? ThingDefOf.Wall;
                ThingDef plank = DefDatabase<ThingDef>.GetNamedSilentFail("WoodPlank") ?? DefDatabase<ThingDef>.GetNamedSilentFail("WoodLog");
                ThingDef wallStuff = woodWall.MadeFromStuff ? (plank != null && GenStuff.AllowedStuffsFor(woodWall).Contains(plank) ? plank : GenStuff.DefaultStuffFor(woodWall)) : null;
                TerrainDef woodFloor = DefDatabase<TerrainDef>.GetNamedSilentFail("WoodPlankFloor");
                foreach (var off in new[] { new IntVec3(-4, 0, 14), new IntVec3(-4, 0, -14), new IntVec3(-16, 0, 0) })
                {
                    var hut = CellRect.CenteredOn(center + off, 2);
                    var hutEdge = new HashSet<IntVec3>(hut.EdgeCells);
                    foreach (IntVec3 c in hut)
                    {
                        if (!c.InBounds(map)) continue;
                        map.roofGrid.SetRoof(c, RoofDefOf.RoofConstructed);
                        if (hutEdge.Contains(c)) { if (c != new IntVec3(hut.maxX, 0, hut.CenterCell.z)) Place(woodWall, c, wallStuff); }
                        else if (woodFloor != null) map.terrainGrid.SetTerrain(c, woodFloor);
                    }
                    Place(ThingDefOf.Door, new IntVec3(hut.maxX, 0, hut.CenterCell.z), plank);
                }
                ThingDef crop = DefDatabase<ThingDef>.GetNamedSilentFail("Plant_Rice") ?? DefDatabase<ThingDef>.GetNamedSilentFail("Plant_Corn");
                if (crop != null)
                    foreach (var off in new[] { new IntVec3(-10, 0, 22), new IntVec3(-10, 0, -22) })
                    {
                        var field = CellRect.CenteredOn(center + off, 3).ClipInsideMap(map);
                        var zone = new Zone_Growing(map.zoneManager);
                        map.zoneManager.RegisterZone(zone);
                        zone.SetPlantDefToGrow(crop);
                        foreach (IntVec3 c in field)
                        {
                            if (!c.Standable(map) || c.GetPlant(map) != null) continue;
                            zone.AddCell(c);
                            var p = (Plant)ThingMaker.MakeThing(crop);
                            p.Growth = 0.8f;
                            GenSpawn.Spawn(p, c, map);
                        }
                    }
                killZone = CellRect.Empty;
                notes += "woodWall=" + woodWall.defName + "/" + (wallStuff?.defName ?? "-") + " crop=" + (crop?.defName ?? "none") + " ";
            }
            else if (cfg.scenario == "village")
            {
                // a larger, more realistic colony (playtest: "the tests with the open ground are somewhat very isolated"): a
                // walled 25x25 compound (stone) with doors east and west and sandbag lines behind them, a roofed wooden
                // house inside, a stockpile and workshops; outside two wooden huts, two crop fields, livestock and
                // scattered trees (cover for flanking). Defenders behind both door lines.
                var bx = CellRect.CenteredOn(center, 12);
                foreach (IntVec3 c in bx.EdgeCells)
                {
                    if ((c.x == bx.maxX || c.x == bx.minX) && c.z == center.z) continue;
                    Place(ThingDefOf.Wall, c, stuffWall);
                }
                Place(ThingDefOf.Door, new IntVec3(bx.maxX, 0, center.z), GenStuff.DefaultStuffFor(ThingDefOf.Door));
                Place(ThingDefOf.Door, new IntVec3(bx.minX, 0, center.z), GenStuff.DefaultStuffFor(ThingDefOf.Door));
                for (int dz = -4; dz <= 4; dz++)
                {
                    if (sandbags != null && dz != 0)
                    {
                        Place(sandbags, new IntVec3(bx.maxX - 4, 0, center.z + dz));
                        Place(sandbags, new IntVec3(bx.minX + 4, 0, center.z + dz));
                    }
                }
                foreach (int dz in new[] { -3, 3, -1, 1, -2, 2, 0, 4 })
                {
                    if (positions.Count < cfg.defenders) positions.Add(new IntVec3(bx.maxX - 5, 0, center.z + dz));
                    if (positions.Count < cfg.defenders) positions.Add(new IntVec3(bx.minX + 5, 0, center.z + dz));
                }
                // house (roofed, wooden walls) in the north half
                ThingDef logV = DefDatabase<ThingDef>.GetNamedSilentFail("WoodLog");
                var house = CellRect.CenteredOn(center + new IntVec3(0, 0, 6), 3);
                foreach (IntVec3 c in house)
                {
                    map.roofGrid.SetRoof(c, RoofDefOf.RoofConstructed);
                    if (house.EdgeCells.Contains(c) && c != new IntVec3(house.CenterCell.x, 0, house.minZ)) Place(ThingDefOf.Wall, c, logV);
                }
                Place(ThingDefOf.Door, new IntVec3(house.CenterCell.x, 0, house.minZ), logV);
                // stockpile and workshops in the south half
                var lootV = new (string def, int n)[] { ("Silver", 800), ("ComponentIndustrial", 20), ("MedicineIndustrial", 15), ("MealSurvivalPack", 30), ("Steel", 400) };
                for (int i = 0; i < lootV.Length; i++)
                {
                    ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(lootV[i].def);
                    if (d == null) continue;
                    Thing t = ThingMaker.MakeThing(d);
                    t.stackCount = Math.Min(lootV[i].n, d.stackLimit);
                    GenPlace.TryPlaceThing(t, new IntVec3(center.x - 4 + i * 2, 0, center.z - 6), map, ThingPlaceMode.Near);
                }
                string[] shopsV = { "TableMachining", "ElectricSmithy", "SolarGenerator", "Battery" };
                for (int i = 0; i < shopsV.Length; i++)
                {
                    ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(shopsV[i]);
                    if (d == null) continue;
                    try { Place(d, new IntVec3(center.x - 6 + i * 4, 0, center.z - 9), d.MadeFromStuff ? ThingDefOf.Steel : null); } catch { }
                }
                // outside: huts, fields, livestock, trees
                foreach (var off in new[] { new IntVec3(0, 0, 22), new IntVec3(0, 0, -22) })
                {
                    var hut = CellRect.CenteredOn(center + off, 2);
                    foreach (IntVec3 c in hut.EdgeCells)
                        if (c != new IntVec3(hut.maxX, 0, hut.CenterCell.z)) Place(ThingDefOf.Wall, c, logV);
                    Place(ThingDefOf.Door, new IntVec3(hut.maxX, 0, hut.CenterCell.z), logV);
                }
                ThingDef cropV = DefDatabase<ThingDef>.GetNamedSilentFail("Plant_Rice") ?? DefDatabase<ThingDef>.GetNamedSilentFail("Plant_Corn");
                if (cropV != null)
                    foreach (var off in new[] { new IntVec3(-22, 0, 14), new IntVec3(-22, 0, -14) })
                    {
                        var field = CellRect.CenteredOn(center + off, 3).ClipInsideMap(map);
                        var zone = new Zone_Growing(map.zoneManager);
                        map.zoneManager.RegisterZone(zone);
                        zone.SetPlantDefToGrow(cropV);
                        foreach (IntVec3 c in field)
                        {
                            if (!c.Standable(map) || c.GetPlant(map) != null) continue;
                            zone.AddCell(c);
                            var pl = (Plant)ThingMaker.MakeThing(cropV);
                            pl.Growth = 0.8f;
                            GenSpawn.Spawn(pl, c, map);
                        }
                    }
                foreach (var kind in new[] { "Muffalo", "Cow", "Chicken", "Chicken" })
                {
                    PawnKindDef k = DefDatabase<PawnKindDef>.GetNamedSilentFail(kind) ?? DefDatabase<PawnKindDef>.GetNamedSilentFail("Chicken");
                    if (k == null) continue;
                    try
                    {
                        Pawn a = PawnGenerator.GeneratePawn(k, Faction.OfPlayer);
                        GenSpawn.Spawn(a, CellFinder.RandomClosewalkCellNear(center + new IntVec3(-24, 0, 0), map, 4), map);
                        livestock.Add(a);
                    }
                    catch { }
                }
                ThingDef tree = DefDatabase<ThingDef>.GetNamedSilentFail("Plant_TreeOak") ?? DefDatabase<ThingDef>.GetNamedSilentFail("Plant_TreePoplar");
                if (tree != null)
                {
                    var rnd = new System.Random(cfg.seed * 31 + 7);
                    for (int i = 0; i < 40; i++)
                    {
                        float ang = (float)(rnd.NextDouble() * Math.PI * 2), r = 17f + (float)rnd.NextDouble() * 12f;
                        var c = new IntVec3(center.x + (int)(Math.Cos(ang) * r), 0, center.z + (int)(Math.Sin(ang) * r));
                        if (!c.InBounds(map) || !c.Standable(map) || c.GetPlant(map) != null || c.GetFirstBuilding(map) != null) continue;
                        try { var t = (Plant)ThingMaker.MakeThing(tree); t.Growth = 1f; GenSpawn.Spawn(t, c, map); } catch { }
                    }
                }
                killZone = new CellRect(bx.maxX - 4, center.z - 2, 10, 5).ClipInsideMap(map);
                notes += "village livestock=" + livestock.Count + " ";
            }
            else if (cfg.scenario == "homestead")
            {
                // plunder test: the defenders hold a walled, roofed 9x9 keep whose only way in is a 1-wide, 5-long corridor
                // (a funnel) on the east; around it, in the open: a stockpile of valuables (north), workshops and a generator
                // (south), two wooden huts, livestock (west) and two crop fields. Chasing the defenders means the funnel;
                // the colony itself is out of their field of fire.
                var keep = CellRect.CenteredOn(center, 4);
                foreach (IntVec3 c in keep)
                {
                    map.roofGrid.SetRoof(c, RoofDefOf.RoofConstructed);
                    if (keep.EdgeCells.Contains(c) && !(c.x == keep.maxX && c.z == center.z)) Place(ThingDefOf.Wall, c, stuffWall);
                }
                for (int dx = 1; dx <= 5; dx++)
                {
                    Place(ThingDefOf.Wall, new IntVec3(keep.maxX + dx, 0, center.z + 1), stuffWall);
                    Place(ThingDefOf.Wall, new IntVec3(keep.maxX + dx, 0, center.z - 1), stuffWall);
                    map.roofGrid.SetRoof(new IntVec3(keep.maxX + dx, 0, center.z), RoofDefOf.RoofConstructed);
                }
                for (int dz = -2; dz <= 2; dz++)
                {
                    if (sandbags != null && dz != 0) Place(sandbags, new IntVec3(keep.maxX - 2, 0, center.z + dz));
                    if (positions.Count < cfg.defenders) positions.Add(new IntVec3(keep.maxX - 3, 0, center.z + dz));
                }
                killZone = new CellRect(keep.maxX, center.z - 1, 7, 3).ClipInsideMap(map);
                // stockpile north of the keep
                var loot = new (string def, int n)[] { ("Silver", 600), ("ComponentIndustrial", 15), ("MedicineIndustrial", 12), ("MealSurvivalPack", 20), ("Gold", 40), ("Steel", 300) };
                for (int i = 0; i < loot.Length; i++)
                {
                    ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(loot[i].def);
                    if (d == null) continue;
                    Thing t = ThingMaker.MakeThing(d);
                    t.stackCount = Math.Min(loot[i].n, d.stackLimit);
                    GenPlace.TryPlaceThing(t, new IntVec3(center.x - 3 + i, 0, keep.maxZ + 4), map, ThingPlaceMode.Near);
                }
                // workshops south of the keep
                ThingDef steel = ThingDefOf.Steel;
                string[] shops = { "TableMachining", "ElectricSmithy", "SolarGenerator", "Battery", "FueledStove" };
                for (int i = 0; i < shops.Length; i++)
                {
                    ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(shops[i]);
                    if (d == null) continue;
                    try { Place(d, new IntVec3(center.x - 6 + i * 4, 0, keep.minZ - 6), d.MadeFromStuff ? steel : null); } catch { }
                }
                // two wooden huts (west), livestock, crops
                ThingDef plankH = DefDatabase<ThingDef>.GetNamedSilentFail("WoodLog");
                foreach (var off in new[] { new IntVec3(-14, 0, 8), new IntVec3(-14, 0, -8) })
                {
                    var hut = CellRect.CenteredOn(center + off, 2);
                    foreach (IntVec3 c in hut.EdgeCells)
                        if (c != new IntVec3(hut.maxX, 0, hut.CenterCell.z)) Place(ThingDefOf.Wall, c, plankH);
                    Place(ThingDefOf.Door, new IntVec3(hut.maxX, 0, hut.CenterCell.z), plankH);
                }
                foreach (var kind in new[] { "Muffalo", "Cow", "Chicken", "Chicken" })
                {
                    PawnKindDef k = DefDatabase<PawnKindDef>.GetNamedSilentFail(kind) ?? DefDatabase<PawnKindDef>.GetNamedSilentFail("Chicken");
                    if (k == null) continue;
                    try
                    {
                        Pawn a = PawnGenerator.GeneratePawn(k, Faction.OfPlayer);
                        GenSpawn.Spawn(a, CellFinder.RandomClosewalkCellNear(center + new IntVec3(-20, 0, 0), map, 4), map);
                        livestock.Add(a);
                    }
                    catch { }
                }
                ThingDef cropH = DefDatabase<ThingDef>.GetNamedSilentFail("Plant_Rice") ?? DefDatabase<ThingDef>.GetNamedSilentFail("Plant_Corn");
                if (cropH != null)
                    foreach (var off in new[] { new IntVec3(-8, 0, 18), new IntVec3(-8, 0, -18) })
                    {
                        var field = CellRect.CenteredOn(center + off, 3).ClipInsideMap(map);
                        var zone = new Zone_Growing(map.zoneManager);
                        map.zoneManager.RegisterZone(zone);
                        zone.SetPlantDefToGrow(cropH);
                        foreach (IntVec3 c in field)
                        {
                            if (!c.Standable(map) || c.GetPlant(map) != null) continue;
                            zone.AddCell(c);
                            var pl = (Plant)ThingMaker.MakeThing(cropH);
                            pl.Growth = 0.8f;
                            GenSpawn.Spawn(pl, c, map);
                        }
                    }
                notes += "homestead livestock=" + livestock.Count + " ";
            }
            else if (cfg.scenario == "castle")
            {
                BuildCastle(cfg, positions, stuffWall, sandbags);
            }
            else if (cfg.scenario == "open")
            {
                for (int dz = -6; dz <= 6; dz++)
                {
                    if (sandbags != null) Place(sandbags, center + new IntVec3(3, 0, dz));
                    if (Math.Abs(dz) % 2 == 0 && positions.Count < cfg.defenders) positions.Add(center + new IntVec3(2, 0, dz));
                }
                killZone = CellRect.Empty;
            }
            else // killbox
            {
                // 15x15 walled base with one open gap on the east wall (a classic killbox entrance: the only way in
                // without breaching), an 8-cell corridor leading to it, defenders behind sandbags facing the gap
                var bx = CellRect.CenteredOn(center, 7);
                foreach (IntVec3 c in bx.EdgeCells)
                {
                    if (c.x == bx.maxX && c.z == center.z) continue;
                    Place(ThingDefOf.Wall, c, stuffWall);
                }
                for (int dx = 1; dx <= 8; dx++)
                {
                    Place(ThingDefOf.Wall, new IntVec3(bx.maxX + dx, 0, center.z + 1), stuffWall);
                    Place(ThingDefOf.Wall, new IntVec3(bx.maxX + dx, 0, center.z - 1), stuffWall);
                }
                killZone = new CellRect(bx.maxX - 3, center.z - 2, 12, 5).ClipInsideMap(map);
                for (int dz = -3; dz <= 3; dz++)
                {
                    if (sandbags != null && dz != 0) Place(sandbags, new IntVec3(bx.maxX - 3, 0, center.z + dz));
                    if (positions.Count < cfg.defenders) positions.Add(new IntVec3(bx.maxX - 4 - (Math.Abs(dz) % 2), 0, center.z + dz));
                }
            }
            if (ColonySizing(cfg)) FillPositions(positions, cfg.defenders);   // scenarios with fewer firing positions than colonists
            SpawnDefenders(positions);
            if (cfg.scenario != "castle") PlaceTurrets(cfg, positions);   // the castle places its own (outworks)
            if (RoomPower(cfg)) BuildPowerRoom(center + (cfg.scenario == "castle" ? new IntVec3(-10, 0, 8) : new IntVec3(-12, 0, 0)), stuffWall);
            PlaceTraps(cfg);
            notes += "center=" + center + " start=" + (Find.Scenario?.name ?? "?") + " ";
            TacticalAIMod.Settings.smartBreaching = cfg.aiEnabled;   // A/B switch, this run only (not saved)
            TacticalAIMod.Settings.breachKit = cfg.aiEnabled;
            TacticalAIMod.Settings.assaultPlanner = cfg.aiEnabled;
            TacticalAIMod.Settings.forceRatioCheck = cfg.aiEnabled && cfg.forceRatioCheck;
            ApplyVariant(cfg);
            wallsAtStart = CountPlayerWalls();
            flammablesAtStart = CountFlammables();
            colonyBuildingsAtStart = CountColonyBuildings();
            barriersAtStart = BarrierCount();
            TrackWalls();
            MapComponent_TacticalAI.For(map)?.Threat.ForceRebuild();
        }

        private int wallsAtStart, barriersAtStart, firstBreachTick = -1;
        private int colonyBuildingsAtStart;

        /// <summary>Colony buildings that are worth something to lose (not walls, doors, sandbags).</summary>
        private int CountColonyBuildings() =>
            map == null ? 0 : map.listerBuildings.allBuildingsColonist.Count(b => b.Spawned && b.def != ThingDefOf.Wall && !b.def.IsDoor && b.def.defName != "Sandbags");
        private readonly Dictionary<Pawn, int> contactSectorOf = new Dictionary<Pawn, int>();
        private readonly Dictionary<Pawn, string> lastJobOf = new Dictionary<Pawn, string>();
        private readonly Dictionary<Pawn, IntVec3> lastPosOf = new Dictionary<Pawn, IntVec3>();
        private readonly HashSet<Pawn> casualtyLogged = new HashSet<Pawn>();
        private readonly List<Dictionary<string, object>> casualties = new List<Dictionary<string, object>>();
        private readonly Dictionary<int, int> firstContactBySector = new Dictionary<int, int>();
        private long wallAttackTicks;
        private int raidersLostBeforeHHour = -1;

        /// <summary>Player walls and doors: the first one gone marks the first breach.</summary>
        private int BarrierCount()
        {
            int n = 0;
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
                if (b.def == ThingDefOf.Wall || b.def.IsDoor) n++;
            return n;
        }

        private int CountPlayerWalls()
        {
            int n = 0;
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
                if (b.def == ThingDefOf.Wall) n++;
            return n;
        }

        private IntVec3 FindOpenCenter()
        {
            IntVec3 best = map.Center;
            int bestBad = int.MaxValue;
            for (int ox = -60; ox <= 60; ox += 10)
            for (int oz = -60; oz <= 60; oz += 10)
            {
                var c = map.Center + new IntVec3(ox, 0, oz);
                var r = CellRect.CenteredOn(c, 22);
                if (!r.InBounds(map)) continue;
                int bad = 0;
                foreach (IntVec3 cell in r)
                {
                    if (cell.GetTerrain(map).IsWater) bad += 3;
                    Building ed = cell.GetEdifice(map);
                    if (ed != null && ed.def.mineable) bad += 2;
                    if (cell.Roofed(map)) bad += 1;
                }
                bad += (Math.Abs(ox) + Math.Abs(oz)) / 10;
                if (bad < bestBad) { bestBad = bad; best = c; }
            }
            return best;
        }

        /// <summary>AI variant for A/B tests: overrides TacticalAISettings fields by name for this run (not saved).</summary>
        internal static void ApplyVariantStatic(LabConfig cfg) { new GameComponent_AILab(Current.Game).ApplyVariant(cfg); Perf.On = true; if (cfg.profileHooks) PerfHooks.Attach(); }
        private void ApplyVariant(LabConfig cfg)
        {
            AILab.SnapshotOrRestoreSettings();   // a batch: each run starts from the settings the first one found
            if (cfg.settings == null || cfg.settings.Count == 0) return;
            var s = TacticalAIMod.Settings;
            foreach (var kv in cfg.settings)
            {
                if (kv.Key == "enabled")
                {
                    // the master switch the way the settings window flips it: patches removed (or applied) in the running game
                    TacticalAIMod.SetEnabled(bool.Parse(kv.Value));
                    notes += "set enabled=" + kv.Value + " (patched " + TacticalAIMod.Patched + ") ";
                    continue;
                }
                var f = typeof(TacticalAISettings).GetField(kv.Key);
                if (f == null) { notes += "unknownSetting=" + kv.Key + " "; continue; }
                try
                {
                    object v = f.FieldType == typeof(bool) ? (object)bool.Parse(kv.Value)
                             : f.FieldType == typeof(int) ? int.Parse(kv.Value, System.Globalization.CultureInfo.InvariantCulture)
                             : f.FieldType == typeof(float) ? float.Parse(kv.Value, System.Globalization.CultureInfo.InvariantCulture)
                             : (object)kv.Value;
                    f.SetValue(s, v);
                    notes += "set " + kv.Key + "=" + kv.Value + " ";
                }
                catch (Exception e) { notes += "badSetting=" + kv.Key + "(" + e.GetType().Name + ") "; }
            }
        }

        /// <summary>The map's own natural rock (the Minerals mod replaces vanilla rock): the most common non-ore one.</summary>
        private ThingDef NaturalRockDef()
        {
            var counts = new Dictionary<ThingDef, int>();
            foreach (Building b in map.listerBuildings.allBuildingsNonColonist)
            {
                var bd = b.def.building;
                if (bd == null || !bd.isNaturalRock || bd.mineableThing != null && bd.mineableThing.IsStuff == false && bd.mineableThing.defName.IndexOf("Chunk", StringComparison.Ordinal) < 0) continue;
                counts[b.def] = counts.TryGetValue(b.def, out int n) ? n + 1 : 1;
            }
            if (counts.Count > 0) return counts.OrderByDescending(kv => kv.Value).First().Key;
            return DefDatabase<ThingDef>.GetNamedSilentFail("Granite")
                   ?? DefDatabase<ThingDef>.AllDefs.FirstOrDefault(d => d.building != null && d.building.isNaturalRock);
        }

        private void ClearArea(CellRect r)
        {
            foreach (IntVec3 c in r)
            {
                foreach (Thing t in c.GetThingList(map).ToList())
                    if (!(t is Pawn) && t.def.destroyable && !t.Destroyed) t.Destroy(DestroyMode.Vanish);
                if (map.roofGrid.RoofAt(c) != null) map.roofGrid.SetRoof(c, null);
                if (c.GetTerrain(map).IsWater) map.terrainGrid.SetTerrain(c, TerrainDefOf.Soil);
            }
        }

        private void Place(ThingDef def, IntVec3 c, ThingDef stuff = null)
        {
            if (def == null || !c.InBounds(map)) return;
            if (def.MadeFromStuff && stuff == null) stuff = GenStuff.DefaultStuffFor(def);
            Thing t = ThingMaker.MakeThing(def, def.MadeFromStuff ? stuff : null);
            if (t.def.CanHaveFaction) t.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(t, c, map, Rot4.North);
        }

        // ---------------- colony sizing (0.5.0) ----------------

        private static bool ColonySizing(LabConfig cfg) => string.Equals(cfg.defenderSizing, "colony", StringComparison.OrdinalIgnoreCase);

        private static int TurretCount(LabConfig cfg) => cfg.turrets >= 0 ? cfg.turrets : (ColonySizing(cfg) ? 4 : 0);

        private int turretsPlaced;
        private string turretDefUsed = "";
        private readonly List<Building_Turret> labTurrets = new List<Building_Turret>();

        /// <summary>More colonists than the scenario has firing positions: the rest stand inside the base, near its centre.</summary>
        private void FillPositions(List<IntVec3> positions, int want)
        {
            if (positions.Count >= want) return;
            IntVec3 anchor = positions.Count > 0 ? positions[0] : center;
            var walk = TraverseParms.For(TraverseMode.PassDoors);
            int n = GenRadial.NumCellsInRadius(9f);
            for (int i = 0; i < n && positions.Count < want; i++)
            {
                IntVec3 c = center + GenRadial.RadialPattern[i];
                if (!c.InBounds(map) || !c.Standable(map) || c.GetFirstBuilding(map) != null) continue;
                if (positions.Any(o => o.DistanceTo(c) < 1.9f)) continue;
                if (!map.reachability.CanReach(c, anchor, PathEndMode.OnCell, walk)) continue;
                positions.Add(c);
            }
            notes += "colonyPositions=" + positions.Count + "/" + want + " ";
        }

        private static bool FreeCell(Map map, IntVec3 c) => c.InBounds(map) && c.Standable(map) && c.GetFirstBuilding(map) == null;

        /// <summary>
        /// Turrets on the base's east side, where the raid comes from: per turret a row (spread 4 cells apart around the
        /// centre row, never the centre row itself - the killbox corridor), and in that row the first free cell just
        /// outside the outermost colony building; in an open scenario 9 cells east of the centre. A charged battery goes
        /// beside each turret that needs power (it connects by itself: within 6 cells).
        /// </summary>
        private void PlaceTurrets(LabConfig cfg, List<IntVec3> positions)
        {
            int want = TurretCount(cfg);
            if (want <= 0) return;
            try
            {
                if (!ResolveTurretDefs(cfg, out ThingDef td, out ThingDef battery, out bool needsPower)) return;
                var taken = new HashSet<IntVec3>(positions);
                for (int i = 0; i < want; i++)
                {
                    // rows -2, +2, -6, +6, -10, ... from the centre row
                    int row = (2 + 4 * (i / 2)) * (i % 2 == 0 ? -1 : 1);
                    int z = center.z + row;
                    IntVec3 cell = IntVec3.Invalid;
                    for (int x = center.x + 21; x >= center.x + 2 && !cell.IsValid; x--)
                    {
                        var c = new IntVec3(x, 0, z);
                        var west = new IntVec3(x - 1, 0, z);
                        if (!FreeCell(map, c) || taken.Contains(c) || !west.InBounds(map)) continue;
                        Building ed = west.GetFirstBuilding(map);
                        if (ed != null && ed.Faction == Faction.OfPlayer) cell = c;
                    }
                    if (!cell.IsValid)
                    {
                        var c = new IntVec3(center.x + 9, 0, z);
                        if (FreeCell(map, c) && !taken.Contains(c)) cell = c;
                    }
                    if (!cell.IsValid) { notes += "turretNoCell(row " + row + ") "; continue; }
                    // the battery: not east of the turret (not in its field of fire)
                    if (!SpawnTurret(td, battery, cell, Rot4.East, taken, b => b.x <= cell.x)) notes += "turretNoBattery(row " + row + ") ";
                }
                notes += "turrets=" + turretsPlaced + "x" + turretDefUsed + (battery != null ? "+" + battery.defName : needsPower ? "+noBatteryDef" : "") + " ";
            }
            catch (Exception e) { notes += "turretFail=" + e.GetType().Name + ":" + e.Message + " "; }
        }

        private readonly List<Thing> labBatteries = new List<Thing>();
        private int batteryTopUps;

        /// <summary>The turret def (`turretDef`, else the mini-turret, else the cheapest 1x1 unmanned gun turret) and the battery it needs.</summary>
        private bool ResolveTurretDefs(LabConfig cfg, out ThingDef td, out ThingDef battery, out bool needsPower)
        {
            battery = null; needsPower = false;
            // turretDef: one def, a list ("A,B,C" - the turrets take them in turn) or a preset (TurretPresets)
            turretMix.Clear();
            string spec = (cfg.turretDef ?? "").Trim();
            string[] names = TurretPresets.TryGetValue(spec, out var preset) ? preset : spec.Split(new[] { ',', ';', ' ', '+' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string n in names)
            {
                ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(n);
                if (d?.building?.turretGunDef != null) turretMix.Add(d);
                else notes += "turretDef?" + n + " ";
            }
            td = turretMix.FirstOrDefault();
            if (td == null) td = DefDatabase<ThingDef>.GetNamedSilentFail("Turret_MiniTurret");
            if (td == null)
                td = DefDatabase<ThingDef>.AllDefs
                    .Where(d => d.building != null && d.building.turretGunDef != null && !d.building.IsMortar && d.thingClass != null && typeof(Building_Turret).IsAssignableFrom(d.thingClass)
                                && d.size.x == 1 && d.size.z == 1 && (d.comps == null || !d.comps.Any(c => c.compClass == typeof(CompMannable))))
                    .OrderBy(d => d.BaseMarketValue).ThenBy(d => d.defName).FirstOrDefault();
            if (td == null) { notes += "turrets=noDef "; return false; }
            if (turretMix.Count == 0) turretMix.Add(td);
            turretDefUsed = string.Join("+", turretMix.Select(d => d.defName));
            needsPower = turretMix.Any(d => d.comps != null && d.comps.Any(c => c.compClass != null && typeof(CompPowerTrader).IsAssignableFrom(c.compClass)));
            battery = !needsPower ? null
                : DefDatabase<ThingDef>.GetNamedSilentFail("Battery")
                  ?? DefDatabase<ThingDef>.AllDefs.Where(d => d.comps != null && d.comps.Any(c => c.compClass == typeof(CompPowerBattery)))
                                          .OrderBy(d => d.size.x * d.size.z).ThenBy(d => d.defName).FirstOrDefault();
            return true;
        }

        // HSK auto turrets (Unified.xml, 2026-12-17): unmanned, by research tier. "early": sentry light turret and sandbag MG nest
        // (GunTurrets); "industrial": + sentry heavy turret (autocannon, D2) and sentry rocket launcher (D3, min range 30);
        // "spacer": heavy, laserbeam, charge blaster (E1), naval (D3); "fallout": the Vault-Tec turrets.
        private static readonly Dictionary<string, string[]> TurretPresets = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["early"] = new[] { "Turret_MiniTurret", "FT_Turret_BunkerF" },
            ["industrial"] = new[] { "Turret_MiniTurret", "FT_Turret_BunkerF", "Turret_Autocannon", "Turret_SentryRocketLauncher" },
            ["spacer"] = new[] { "Turret_Autocannon", "Turret_Sniper", "Turret_Blaster", "NavalGunTurretGun" },
            ["fallout"] = new[] { "Fallout_Turret_Turret", "Fallout_Turret_HeavyTurret", "Fallout_laser_Turret" },
        };
        private readonly List<ThingDef> turretMix = new List<ThingDef>();
        private int turretMixNext;

        /// <summary>A cell near `cell` where the def's whole footprint is free (2x2 and 3x3 turrets), or invalid.</summary>
        private IntVec3 FitFootprint(ThingDef def, IntVec3 cell, Rot4 rot, HashSet<IntVec3> taken)
        {
            foreach (IntVec3 c in GenRadial.RadialCellsAround(cell, 4.5f, true))
            {
                if (!c.InBounds(map)) continue;
                CellRect r = GenAdj.OccupiedRect(c, rot, def.size);
                if (r.Cells.All(f => f.InBounds(map) && FreeCell(map, f) && !taken.Contains(f))) return c;
            }
            return IntVec3.Invalid;
        }

        /// <summary>
        /// One turret near `cell` (the next of a mix; moved until its whole footprint is free; CE magazine filled) and, if it
        /// needs power and the power is local, a charged battery on the nearest free footprint that `batteryOk` allows (it
        /// connects by itself: within 6 cells). With the power room the batteries and conduits come later. False: not placed,
        /// or no room for a local battery.
        /// </summary>
        private bool SpawnTurret(ThingDef td, ThingDef battery, IntVec3 cell, Rot4 rot, HashSet<IntVec3> taken, Func<IntVec3, bool> batteryOk)
        {
            if (turretMix.Count > 0) td = turretMix[turretMixNext++ % turretMix.Count];   // a mix: in turn
            IntVec3 at = FitFootprint(td, cell, rot, taken);
            if (!at.IsValid) { notes += "turretNoFit(" + td.defName + " " + cell + ") "; return false; }
            cell = at;
            foreach (IntVec3 f in GenAdj.OccupiedRect(cell, rot, td.size)) taken.Add(f);
            if (RoomPower(AILab.Config) && battery != null) { roomBatteryDef = battery; battery = null; }   // power room: batteries and conduits come later (BuildPowerRoom)
            // the battery first (verification run v050, 2026-12-17: spawned after its turret, every turret had already
            // connected to the first battery placed - one 1000 Wd battery for four 700 W turrets, flat after ~21k ticks,
            // the other batteries idle). A turret spawned next to its own battery connects to it, the nearest transmitter.
            bool powered = battery == null;
            if (battery != null)
                foreach (IntVec3 b in GenRadial.RadialCellsAround(cell, 3f + Math.Max(td.size.x, td.size.z) / 2f, false))
                {
                    if (batteryOk != null && !batteryOk(b)) continue;
                    CellRect foot = GenAdj.OccupiedRect(b, Rot4.North, battery.size);
                    bool free = true;
                    foreach (IntVec3 f in foot) if (!FreeCell(map, f) || taken.Contains(f)) { free = false; break; }
                    if (!free) continue;
                    Thing bat = ThingMaker.MakeThing(battery, battery.MadeFromStuff ? GenStuff.DefaultStuffFor(battery) : null);
                    if (bat.def.CanHaveFaction) bat.SetFaction(Faction.OfPlayer);
                    GenSpawn.Spawn(bat, b, map, Rot4.North);
                    bat.TryGetComp<CompPowerBattery>()?.SetStoredEnergyPct(1f);
                    labBatteries.Add(bat);
                    foreach (IntVec3 f in foot) taken.Add(f);
                    powered = true;
                    break;
                }
            Thing t = ThingMaker.MakeThing(td, td.MadeFromStuff ? GenStuff.DefaultStuffFor(td) : null);
            if (t.def.CanHaveFaction) t.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(t, cell, map, rot);
            if (t is Building_Turret bt) labTurrets.Add(bt);
            turretsPlaced++;
            LoadCETurret(t);
            return powered;
        }

        // ---------------- power room (playtest, 2026-12-17: batteries belong in buildings - rain short-circuits them in the open,
        // SteadyEnvironmentEffects.RollForRainFire, and flame makes a charged battery explode - and a raid should be able to cut
        // the line) ----------------

        private ThingDef roomBatteryDef;
        private int conduitsPlaced;
        private CellRect powerRoom = CellRect.Empty;

        private static bool RoomPower(LabConfig cfg) => !string.Equals(cfg.power, "local", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// A 7x7 roofed room with stone walls and a door (5x5 inside), on a free site near `prefer`, holding one battery per
        /// turret; from it a conduit line (x first, then z) to each turret. Conduits lie under walls and sandbags where they
        /// cross them, as players lay them. Turrets connect to the nearest conduit by themselves.
        /// </summary>
        private void BuildPowerRoom(IntVec3 prefer, ThingDef stuffWall)
        {
            if (roomBatteryDef == null || labTurrets.Count == 0) return;
            ThingDef conduit = DefDatabase<ThingDef>.GetNamedSilentFail("PowerConduit");
            CellRect room = CellRect.Empty;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(prefer, 14f, true))
            {
                var r = CellRect.CenteredOn(c, 3);
                if (!r.InBounds(map)) continue;
                bool free = true;
                foreach (IntVec3 x in r) if (!FreeCell(map, x) || x.Roofed(map) || x.GetFirstPawn(map) != null || postOf.ContainsValue(x) || labTurrets.Any(t => t.Position == x)) { free = false; break; }
                if (free) { room = r; break; }
            }
            if (room.IsEmpty) { notes += "powerRoom=noSite "; return; }
            powerRoom = room;
            IntVec3 door = new IntVec3(room.CenterCell.x, 0, room.minZ);
            foreach (IntVec3 c in room)
            {
                map.roofGrid.SetRoof(c, RoofDefOf.RoofConstructed);
                if (room.EdgeCells.Contains(c) && c != door) Place(ThingDefOf.Wall, c, stuffWall);
            }
            Place(ThingDefOf.Door, door, GenStuff.DefaultStuffFor(ThingDefOf.Door));
            var inside = room.ContractedBy(1);
            var batCells = inside.Cells.OrderBy(c => c.z).ThenBy(c => c.x).ToList();
            int placed = 0, k = 0;
            for (int i = 0; i < labTurrets.Count && k < batCells.Count; k++)
            {
                IntVec3 b = batCells[k];
                CellRect foot = GenAdj.OccupiedRect(b, Rot4.North, roomBatteryDef.size);
                if (foot.Cells.Any(f => !inside.Contains(f) || !FreeCell(map, f))) continue;
                Thing bat = ThingMaker.MakeThing(roomBatteryDef, roomBatteryDef.MadeFromStuff ? GenStuff.DefaultStuffFor(roomBatteryDef) : null);
                if (bat.def.CanHaveFaction) bat.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(bat, b, map, Rot4.North);
                bat.TryGetComp<CompPowerBattery>()?.SetStoredEnergyPct(1f);
                labBatteries.Add(bat);
                placed++; i++;
            }
            if (conduit != null)
            {
                var laid = new HashSet<IntVec3>();
                // inside the room: a conduit under every cell so the batteries join one net
                foreach (IntVec3 c in inside) { Place(conduit, c); laid.Add(c); }
                foreach (Building_Turret t in labTurrets)
                {
                    IntVec3 from = inside.ClosestCellTo(t.Position), to = t.Position;
                    IntVec3 c = from;
                    while (c != to)
                    {
                        if (c.x != to.x) c = new IntVec3(c.x + Math.Sign(to.x - c.x), 0, c.z);
                        else c = new IntVec3(c.x, 0, c.z + Math.Sign(to.z - c.z));
                        if (c == to || !c.InBounds(map) || laid.Contains(c)) continue;
                        Place(conduit, c);
                        laid.Add(c);
                        conduitsPlaced++;
                    }
                }
            }
            notes += "powerRoom=" + room.CenterCell + " batteries=" + placed + "x" + roomBatteryDef.defName + " conduits=" + conduitsPlaced + " ";
            if (conduit != null) PlaceGenerators(AILab.Config, room, conduit);
        }

        private readonly List<Thing> labGenerators = new List<Thing>();

        /// <summary>
        /// `generator`: solar panels and/or wind turbines in the open next to the power room, enough for the turrets' draw
        /// (solar counted at 1000 W - day and night average below its peak -, wind at its rated output), each wired to the
        /// room with a conduit line. Placed where the whole footprint is free and unroofed; wind turbines want free air
        /// in front and behind, which is not checked (a blocked turbine just makes less).
        /// </summary>
        private void PlaceGenerators(LabConfig cfg, CellRect room, ThingDef conduit)
        {
            string g = (cfg.generator ?? "").ToLowerInvariant();
            if (g.Length == 0 || g == "none") return;
            float draw = 0f;
            foreach (Building_Turret t in labTurrets)
            {
                var pt = t.TryGetComp<CompPowerTrader>();
                if (pt != null) draw += Math.Max(0f, pt.Props.PowerConsumption);
            }
            var plan = new List<(ThingDef def, float watt)>();
            ThingDef solar = DefDatabase<ThingDef>.GetNamedSilentFail("SolarGenerator");
            ThingDef wind = DefDatabase<ThingDef>.GetNamedSilentFail("WindTurbine");
            if ((g == "solar" || g == "solarwind") && solar != null) plan.Add((solar, 1000f));
            if ((g == "wind" || g == "solarwind") && wind != null) plan.Add((wind, 700f));
            if (plan.Count == 0) { notes += "generator?" + g + " "; return; }
            float per = plan.Sum(p => p.watt);
            int sets = Math.Min(6, Math.Max(1, (int)Math.Ceiling(draw * 1.2f / per)));
            var laid = new HashSet<IntVec3>();
            int placed = 0;
            for (int i = 0; i < sets; i++)
                foreach (var (def, _) in plan)
                {
                    IntVec3 at = IntVec3.Invalid;
                    foreach (IntVec3 c in GenRadial.RadialCellsAround(room.CenterCell, 25f, false))
                    {
                        if (!c.InBounds(map)) continue;
                        CellRect r = GenAdj.OccupiedRect(c, Rot4.North, def.size);
                        if (r.ExpandedBy(1).Cells.Any(f => !f.InBounds(map) || f.Roofed(map) || !FreeCell(map, f) || f.GetFirstPawn(map) != null || postOf.ContainsValue(f))) continue;
                        at = c; break;
                    }
                    if (!at.IsValid) { notes += "generatorNoSite(" + def.defName + ") "; continue; }
                    Thing gen = ThingMaker.MakeThing(def, def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null);
                    if (gen.def.CanHaveFaction) gen.SetFaction(Faction.OfPlayer);
                    GenSpawn.Spawn(gen, at, map, Rot4.North);
                    labGenerators.Add(gen);
                    placed++;
                    // a conduit from the room to the generator
                    IntVec3 c0 = room.ContractedBy(1).ClosestCellTo(at), to = gen.OccupiedRect().ClosestCellTo(c0);   // from inside the room (its conduits), through the wall
                    for (IntVec3 c = c0; c != to;)
                    {
                        c = c.x != to.x ? new IntVec3(c.x + Math.Sign(to.x - c.x), 0, c.z) : new IntVec3(c.x, 0, c.z + Math.Sign(to.z - c.z));
                        if (c.InBounds(map) && laid.Add(c) && !c.GetThingList(map).Any(t => t.def == conduit)) { Place(conduit, c); conduitsPlaced++; }
                    }
                }
            notes += "generators=" + placed + "x" + string.Join("+", plan.Select(p => p.def.defName)) + " for " + draw.ToString("0") + " W ";
        }

        /// <summary>Output of the Lab's generators now (W), for the results.</summary>
        private float GeneratorOutput() => labGenerators.Where(gn => gn != null && gn.Spawned).Sum(gn => Math.Max(0f, gn.TryGetComp<CompPowerTrader>()?.PowerOutput ?? 0f));

        /// <summary>The top-up stand-in runs unless real generators were asked for (then only if the run sets batteryTopUp explicitly... it is on by default, so: off with a generator).</summary>
        private static bool TopUpOn(LabConfig cfg) => cfg.batteryTopUp && (string.IsNullOrEmpty(cfg.generator) || cfg.generator == "none");

        /// <summary>`batteryTopUp`: every 2500 ticks the Lab's batteries that still stand are refilled (the colony's generators).</summary>
        private void TopUpBatteries(int now)
        {
            if (!TopUpOn(AILab.Config) || labBatteries.Count == 0 || (now - raidStartTick) % 2500 != 0) return;
            foreach (Thing b in labBatteries)
            {
                if (b == null || b.Destroyed || !b.Spawned) continue;
                b.TryGetComp<CompPowerBattery>()?.SetStoredEnergyPct(1f);
            }
            batteryTopUps++;
        }

        // ---------------- castle (realistic base, 2026-12-17) ----------------

        private int outworks;

        /// <summary>
        /// the player's castle-type colonies: a 45x45 compound, outer wall (doors in the middle of each side), inner wall 4 cells
        /// in (doors offset 8 cells along the side, so the ring corridor between the walls has to be crossed under the inner
        /// wall's fire), a roofed house, stockpile and workshops inside, four outworks on the diagonals 28 cells out (turret
        /// behind sandbags with its battery). Posts: 2 cells inside each inner door behind sandbags, then the inner corners
        /// of the ring corridor.
        /// </summary>
        private void BuildCastle(LabConfig cfg, List<IntVec3> positions, ThingDef stuffWall, ThingDef sandbags)
        {
            var outer = CellRect.CenteredOn(center, 22);
            var inner = CellRect.CenteredOn(center, 18);
            ThingDef doorStuff = GenStuff.DefaultStuffFor(ThingDefOf.Door);
            // outer wall: doors in the middle of each side
            var outerDoors = new HashSet<IntVec3> { new IntVec3(outer.maxX, 0, center.z), new IntVec3(outer.minX, 0, center.z), new IntVec3(center.x, 0, outer.maxZ), new IntVec3(center.x, 0, outer.minZ) };
            foreach (IntVec3 c in outer.EdgeCells) { if (!outerDoors.Contains(c)) Place(ThingDefOf.Wall, c, stuffWall); }
            foreach (IntVec3 d in outerDoors) Place(ThingDefOf.Door, d, doorStuff);
            // inner wall: doors offset 8 cells along each side (east north of centre, west south, north west, south east)
            var innerDoors = new List<IntVec3> { new IntVec3(inner.maxX, 0, center.z + 8), new IntVec3(inner.minX, 0, center.z - 8), new IntVec3(center.x - 8, 0, inner.maxZ), new IntVec3(center.x + 8, 0, inner.minZ) };
            var innerDoorSet = new HashSet<IntVec3>(innerDoors);
            foreach (IntVec3 c in inner.EdgeCells) { if (!innerDoorSet.Contains(c)) Place(ThingDefOf.Wall, c, stuffWall); }
            foreach (IntVec3 d in innerDoors) Place(ThingDefOf.Door, d, doorStuff);
            // posts: 2 cells inside each inner door, sandbags 1 cell inside it (not in the doorway)
            foreach (IntVec3 d in innerDoors)
            {
                IntVec3 inward = new IntVec3(Math.Sign(center.x - d.x) * (d.x == inner.maxX || d.x == inner.minX ? 1 : 0), 0, Math.Sign(center.z - d.z) * (d.z == inner.maxZ || d.z == inner.minZ ? 1 : 0));
                IntVec3 side = new IntVec3(inward.z, 0, inward.x);
                if (sandbags != null) { Place(sandbags, d + inward * 2 + side); Place(sandbags, d + inward * 2 - side); }
                if (positions.Count < cfg.defenders) positions.Add(d + inward * 3 + side);
                if (positions.Count < cfg.defenders) positions.Add(d + inward * 3 - side);
            }
            // house (roofed, stone) north-east of the centre; stockpile and workshops south-west; solar generator inside
            var house = CellRect.CenteredOn(center + new IntVec3(6, 0, 6), 3);
            foreach (IntVec3 c in house)
            {
                map.roofGrid.SetRoof(c, RoofDefOf.RoofConstructed);
                if (house.EdgeCells.Contains(c) && c != new IntVec3(house.CenterCell.x, 0, house.minZ)) Place(ThingDefOf.Wall, c, stuffWall);
            }
            Place(ThingDefOf.Door, new IntVec3(house.CenterCell.x, 0, house.minZ), doorStuff);
            var loot = new (string def, int n)[] { ("Silver", 1000), ("ComponentIndustrial", 25), ("MedicineIndustrial", 20), ("MealSurvivalPack", 40), ("Steel", 500) };
            for (int i = 0; i < loot.Length; i++)
            {
                ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(loot[i].def);
                if (d == null) continue;
                Thing t = ThingMaker.MakeThing(d);
                t.stackCount = Math.Min(loot[i].n, d.stackLimit);
                GenPlace.TryPlaceThing(t, new IntVec3(center.x - 10 + i * 2, 0, center.z - 6), map, ThingPlaceMode.Near);
            }
            string[] shops = { "TableMachining", "ElectricSmithy", "SolarGenerator" };
            for (int i = 0; i < shops.Length; i++)
            {
                ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(shops[i]);
                if (d == null) continue;
                try { Place(d, new IntVec3(center.x - 10 + i * 5, 0, center.z - 11), d.MadeFromStuff ? ThingDefOf.Steel : null); } catch { }
            }
            // turrets: outworks on the diagonals first, the rest on the inner wall's inside corners
            int want = cfg.turrets >= 0 ? cfg.turrets : 4;
            if (want > 0 && ResolveTurretDefs(cfg, out ThingDef td, out ThingDef battery, out bool needsPower))
            {
                var taken = new HashSet<IntVec3>(positions);
                var diag = new[] { new IntVec3(1, 0, 1), new IntVec3(1, 0, -1), new IntVec3(-1, 0, -1), new IntVec3(-1, 0, 1) };
                for (int i = 0; i < want; i++)
                {
                    if (i < 4)
                    {
                        IntVec3 dir = diag[i];
                        IntVec3 cell = CellFinder.StandableCellNear(center + new IntVec3(dir.x * 27, 0, dir.z * 27), map, 2f);   // 5 cells beyond the outer corner
                        if (!cell.IsValid || !FreeCell(map, cell)) { notes += "outworkNoCell(" + i + ") "; continue; }
                        // the turret (any size), then sandbags on the outward sides of its footprint; a local battery on the inward side
                        int before = labTurrets.Count;
                        SpawnTurret(td, battery, cell, Rot4.East, taken, b => (b.x - cell.x) * dir.x <= 0 && (b.z - cell.z) * dir.z <= 0);
                        if (labTurrets.Count == before) continue;
                        CellRect tr = labTurrets[labTurrets.Count - 1].OccupiedRect();
                        IntVec3 tc = tr.CenterCell;
                        if (sandbags != null)
                            foreach (IntVec3 s in tr.ExpandedBy(1).EdgeCells)
                            {
                                bool outward = (s.x - tc.x) * dir.x > 0 || (s.z - tc.z) * dir.z > 0;
                                if (outward && FreeCell(map, s) && !taken.Contains(s)) { Place(sandbags, s); taken.Add(s); }
                            }
                        outworks++;
                    }
                    else
                    {
                        IntVec3 dir = diag[(i - 4) % 4];
                        IntVec3 cell = new IntVec3(dir.x > 0 ? inner.maxX - 1 : inner.minX + 1, 0, dir.z > 0 ? inner.maxZ - 1 : inner.minZ + 1);
                        if (!FreeCell(map, cell)) continue;
                        SpawnTurret(td, battery, cell, Rot4.East, taken, b => inner.ContractedBy(1).Contains(b));
                    }
                }
                notes += "turrets=" + turretsPlaced + "x" + turretDefUsed + (battery != null ? "+" + battery.defName : needsPower ? "+noBatteryDef" : "") + " ";
            }
            killZone = CellRect.Empty;
            notes += "castle outworks=" + outworks + " ";
        }

        /// <summary>Combat Extended turrets start with an empty magazine: fill it (reflection, CE stays optional).</summary>
        private void LoadCETurret(Thing turret)
        {
            try
            {
                Thing gun = turret.GetType().GetProperty("Gun")?.GetValue(turret) as Thing ?? (turret as Building_TurretGun)?.gun;
                if (!(gun is ThingWithComps g)) return;
                foreach (var comp in g.AllComps)
                {
                    if (comp.GetType().Name != "CompAmmoUser") continue;
                    object size = comp.props?.GetType().GetField("magazineSize")?.GetValue(comp.props);
                    var cur = comp.GetType().GetProperty("CurMagCount");
                    if (size != null && cur != null && cur.CanWrite) cur.SetValue(comp, Convert.ToInt32(size));
                    return;
                }
            }
            catch (Exception e) { notes += "turretAmmo?" + e.GetType().Name + " "; }
        }

        /// <summary>Turrets that can fire now (ForceEstimate's test: powered, manned if they need a gunner).</summary>
        private int TurretsReady() => labTurrets.Count(t => ForceEstimate.TurretReady(t));

        /// <summary>
        /// Per turret at the end of the run, for "why is a turret not ready": destroyed or not, power on, its net's stored
        /// energy and draw, flick switch, CE magazine. E.g. "(120,0,98) on, net 812/1000 Wd draw 700 W, mag 30".
        /// </summary>
        /// <summary>
        /// EMP probe (end of run): an EMP blast like an EMP grenade's (radius 3, 110) on the first surviving Lab turret, and
        /// the stun it reads right after - checks that EMP stuns turrets in this mod setup at all.
        /// </summary>
        /// <summary>Lab: smoke and EMP grenades still carried by hostile pawns on the map at the end ("smoke 3, emp 4").</summary>
        private static string CarriedAtEnd()
        {
            try
            {
                int smoke = 0, emp = 0;
                foreach (Map m in Find.Maps)
                    foreach (Pawn p in m.mapPawns.AllPawnsSpawned)
                    {
                        if (p.Faction == null || !p.Faction.HostileTo(Faction.OfPlayer) || p.inventory == null) continue;
                        foreach (Thing t in p.inventory.innerContainer)
                        {
                            if (Grenades.IsSmoke(t.def)) smoke += t.stackCount;
                            else if (AntiTurret.IsEmp(t.def)) emp += t.stackCount;
                        }
                    }
                return "smoke " + smoke + ", emp " + emp;
            }
            catch (Exception e) { return "failed: " + e.Message; }
        }

        private string EmpProbe()
        {
            try
            {
                Building_Turret t = labTurrets.FirstOrDefault(x => x != null && x.Spawned && !x.Destroyed);
                if (t == null) return "no turret";
                var c = t.TryGetComp<CompStunnable>();
                if (c == null) return t.def.defName + ": no CompStunnable";
                int before = c.StunHandler?.StunTicksLeft ?? -1;
                // direct damage (an explosion spreads its damage over the following ticks)
                t.TakeDamage(new DamageInfo(DamageDefOf.EMP, 55f));
                int after = c.StunHandler?.StunTicksLeft ?? -1;
                return t.def.defName + ": stun ticks " + before + " -> " + after + ", stunned " + (c.StunHandler?.Stunned ?? false)
                       + ", AntiTurret.Stunned " + AntiTurret.Stunned(t);
            }
            catch (Exception e) { return "probe failed: " + e.GetType().Name + " " + e.Message; }
        }

        private string TurretStates()
        {
            var parts = new List<string>();
            foreach (Building_Turret t in labTurrets)
            {
                if (t == null) continue;
                if (t.Destroyed || !t.Spawned) { parts.Add("destroyed"); continue; }
                string s = t.Position.ToString();
                try
                {
                    var power = t.TryGetComp<CompPowerTrader>();
                    if (power != null)
                    {
                        s += power.PowerOn ? " on" : " OFF";
                        s += " draw " + (-power.PowerOutput).ToString("0") + " W";
                        var net = power.PowerNet;
                        if (net == null) s += ", no net";
                        else s += ", net stored " + net.CurrentStoredEnergy().ToString("0") + " Wd of " + net.batteryComps.Sum(b => b.Props.storedEnergyMax).ToString("0")
                                  + ", gain " + net.CurrentEnergyGainRate().ToString("0.00") + "/tick, batteries " + net.batteryComps.Count;
                    }
                    var flick = t.TryGetComp<CompFlickable>();
                    if (flick != null && !flick.SwitchIsOn) s += ", switched off";
                    var brk = t.TryGetComp<CompBreakdownable>();
                    if (brk != null && brk.BrokenDown) s += ", broken down";
                    if (t.IsBrokenDown()) s += ", IsBrokenDown";
                    s += ", hp " + t.HitPoints + "/" + t.MaxHitPoints;
                }
                catch (Exception e) { s += " ?" + e.GetType().Name; }
                parts.Add(s);
            }
            return string.Join("; ", parts);
        }

        // gear tiers: guns and armour by name where the def exists (vanilla names; HSK keeps most), else by tech level
        private static readonly Dictionary<string, (TechLevel tech, string[] guns, string[] apparel)> Tiers =
            new Dictionary<string, (TechLevel, string[], string[])>(StringComparer.OrdinalIgnoreCase)
            {
                ["medieval"] = (TechLevel.Medieval, new[] { "Bow_Great", "Bow_Recurve" }, new string[0]),
                ["industrial"] = (TechLevel.Industrial, new[] { "Gun_BoltActionRifle", "Gun_AssaultRifle" }, new[] { "Apparel_FlakVest", "Apparel_FlakPants", "Apparel_AdvancedHelmet" }),
                ["spacer"] = (TechLevel.Spacer, new[] { "Gun_ChargeRifle", "Gun_AssaultRifle" }, new[] { "Apparel_PowerArmor", "Apparel_PowerArmorHelmet" }),
            };

        /// <summary>`defenderTier`: one gun and one set of armour of that tier for a defender. False: unknown tier.</summary>
        private bool ApplyTier(Pawn p, string tier)
        {
            if (!Tiers.TryGetValue(tier ?? "", out var kit)) return false;
            ThingDef gunDef = null;
            foreach (string name in kit.guns) { gunDef = DefDatabase<ThingDef>.GetNamedSilentFail(name); if (gunDef != null) break; }
            if (gunDef == null)
            {
                // the middle of that tech level's guns by value (deterministic)
                var pool = DefDatabase<ThingDef>.AllDefs.Where(d => d.IsRangedWeapon && d.equipmentType == EquipmentType.Primary && d.techLevel == kit.tech && !d.destroyOnDrop && !OneShot(d)
                                                                    && !d.Verbs.Any(v => v.defaultProjectile?.projectile?.explosionRadius > 0f || (v.defaultProjectile?.projectile?.flyOverhead ?? false)))
                                                        .OrderBy(d => d.BaseMarketValue).ThenBy(d => d.defName).ToList();
                if (pool.Count > 0) gunDef = pool[pool.Count / 2];
            }
            if (gunDef != null)
            {
                p.equipment.DestroyAllEquipment();
                var gun = (ThingWithComps)ThingMaker.MakeThing(gunDef, gunDef.MadeFromStuff ? GenStuff.DefaultStuffFor(gunDef) : null);
                p.equipment.AddEquipment(gun);
                GiveCEAmmo(p, gun, 200);
            }
            foreach (string name in kit.apparel)
            {
                ThingDef ad = DefDatabase<ThingDef>.GetNamedSilentFail(name);
                if (ad?.apparel == null || p.apparel == null || !ad.apparel.PawnCanWear(p) || !ApparelUtility.HasPartsToWear(p, ad)) continue;
                try
                {
                    var a = (Apparel)ThingMaker.MakeThing(ad, ad.MadeFromStuff ? GenStuff.DefaultStuffFor(ad) : null);
                    p.apparel.Wear(a, false);   // drops what is in the way
                }
                catch (Exception e) { notes += "tierApparel?" + name + ":" + e.GetType().Name + " "; }
            }
            return true;
        }

        private void SpawnDefenders(List<IntVec3> positions)
        {
            var cfg = AILab.Config;
            var existing = map.mapPawns.FreeColonistsSpawned.ToList();
            ThingDef weapon = PickWeapon(cfg.defenderWeapon);
            notes += "weapon=" + (weapon?.defName ?? "none") + " ";
            bool atWork = WorkStart(cfg);
            var workSpots = atWork ? WorkSpots(positions, positions.Count) : null;
            for (int i = 0; i < positions.Count; i++)
            {
                Pawn p = null;
                while (existing.Count > 0 && p == null)
                {
                    var e = existing[0];
                    existing.RemoveAt(0);
                    if (!e.WorkTagIsDisabled(WorkTags.Violent)) { p = e; p.DeSpawn(); }
                }
                for (int tries = 0; p == null && tries < 20; tries++)
                {
                    var g = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
                    if (!g.WorkTagIsDisabled(WorkTags.Violent)) p = g;
                }
                if (p == null) continue;
                IntVec3 spawnAt = atWork && i < workSpots.Count ? workSpots[i] : positions[i];
                GenSpawn.Spawn(p, spawnAt, map);
                postOf[p] = positions[i];
                if (weapon != null)
                {
                    p.equipment.DestroyAllEquipment();
                    var gun = (ThingWithComps)ThingMaker.MakeThing(weapon, weapon.MadeFromStuff ? GenStuff.DefaultStuffFor(weapon) : null);
                    p.equipment.AddEquipment(gun);
                    GiveCEAmmo(p, gun, 200);
                }
                if (!string.IsNullOrEmpty(cfg.defenderTier) && !ApplyTier(p, cfg.defenderTier) && i == 0) notes += "unknownTier=" + cfg.defenderTier + " ";
                var sk = p.skills?.GetSkill(SkillDefOf.Shooting);
                if (sk != null) sk.Level = cfg.defenderShooting;
                if (p.drafter != null) p.drafter.Drafted = !atWork;
                defenders.Add(p);
            }
            if (atWork) notes += "defenderStart=work (" + workSpots.Count + " spots, alert after " + cfg.alertDelayTicks + ") ";
            // everything else that could distract the raid is removed: remaining starting colonists, the scenario's
            // animals, and friendly visitors (only the defenders and the raid remain)
            foreach (var e in existing) if (e.Spawned) e.DeSpawn();
            foreach (Pawn p in map.mapPawns.AllPawnsSpawned.ToList())
            {
                if (defenders.Contains(p) || livestock.Contains(p)) continue;
                bool ours = p.Faction == Faction.OfPlayer;
                bool visitor = p.Faction != null && !p.Faction.HostileTo(Faction.OfPlayer) && p.RaceProps.Humanlike;
                if ((ours || visitor) && p.Spawned) p.DeSpawn();
            }
        }

        // ---------------- defenders at work, raid edge (realistic bases, 2026-12-17) ----------------

        private readonly Dictionary<Pawn, IntVec3> postOf = new Dictionary<Pawn, IntVec3>();
        private int alertTick = -1;

        private static bool WorkStart(LabConfig cfg) => string.Equals(cfg.defenderStart, "work", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Where the colonists are when the raid comes: random cells (by seed) within 16 of the centre that they can walk
        /// to their posts from, roofed cells (rooms) preferred, at least 2 cells apart.
        /// </summary>
        private List<IntVec3> WorkSpots(List<IntVec3> posts, int want)
        {
            var rnd = new System.Random(AILab.Config.seed * 6151 + 17);
            var walk = TraverseParms.For(TraverseMode.PassDoors);
            IntVec3 anchor = posts.Count > 0 ? posts[0] : center;
            var cells = GenRadial.RadialCellsAround(center, 16f, true)
                .Where(c => c.InBounds(map) && c.Standable(map) && c.GetFirstBuilding(map) == null && !posts.Contains(c)
                            && map.reachability.CanReach(c, anchor, PathEndMode.OnCell, walk))
                .OrderBy(c => (c.Roofed(map) ? 0 : 1000) + rnd.Next(1000)).ToList();
            var spots = new List<IntVec3>();
            foreach (IntVec3 c in cells)
            {
                if (spots.Count >= want) break;
                if (spots.Any(o => o.DistanceTo(c) < 2f)) continue;
                spots.Add(c);
            }
            return spots;
        }

        /// <summary>Work start: `alertDelayTicks` into the raid the colonists are drafted and run to their posts.</summary>
        private void Alert(int now)
        {
            var cfg = AILab.Config;
            if (alertTick >= 0 || !WorkStart(cfg) || now - raidStartTick < cfg.alertDelayTicks) return;
            alertTick = now - raidStartTick;
            foreach (Pawn d in defenders)
            {
                if (!d.Spawned || d.Dead || d.Downed || !postOf.TryGetValue(d, out IntVec3 post)) continue;
                LabDefenders.OrderGoto(d, post);
            }
        }

        private IntVec3 entryCached = IntVec3.Invalid;
        private string entryEdge = "";

        /// <summary>The cell the raid walks in from: on the `raidEdge` edge, as near the centre's line as a reachable cell is.</summary>
        private IntVec3 EntryCell()
        {
            if (entryCached.IsValid) return entryCached;
            string e = (AILab.Config.raidEdge ?? "east").ToLowerInvariant();
            if (e == "random") e = new[] { "east", "north", "south", "west" }[EdgeIndex(AILab.Config.seed)];
            entryEdge = e;
            entryCached = EdgeCell(e);
            if (!entryCached.IsValid && e != "east") { entryEdge = "east"; entryCached = EdgeCell("east"); }
            return entryCached;
        }

        /// <summary>0-3 from the seed, well mixed (System.Random's first value follows the seed: seeds 1-3 all gave south).</summary>
        private static int EdgeIndex(int seed)
        {
            unchecked
            {
                uint h = (uint)seed * 2654435761u;
                h ^= h >> 16; h *= 0x85ebca6bu; h ^= h >> 13;
                return (int)((h >> 7) % 4u);
            }
        }

        private IntVec3 EdgeCell(string e)
        {
            bool vertical = e == "east" || e == "west";   // the edge runs along z
            int fixedC = e == "east" ? map.Size.x - 1 : e == "north" ? map.Size.z - 1 : 0;
            int mid = vertical ? center.z : center.x, len = vertical ? map.Size.z : map.Size.x;
            for (int d = 0; d < len / 2; d++)
                foreach (int v in new[] { mid + d, mid - d })
                {
                    var c = vertical ? new IntVec3(fixedC, 0, v) : new IntVec3(v, 0, fixedC);
                    if (!c.InBounds(map) || !c.Standable(map)) continue;
                    if (map.reachability.CanReach(c, center, PathEndMode.OnCell, TraverseParms.For(TraverseMode.PassDoors))) return c;
                }
            return IntVec3.Invalid;
        }

        private static ThingDef PickWeapon(string wanted)
        {
            if (!string.IsNullOrEmpty(wanted))
            {
                var d = DefDatabase<ThingDef>.GetNamedSilentFail(wanted);
                if (d != null) return d;
            }
            foreach (var name in new[] { "Gun_AssaultRifle", "Gun_BoltActionRifle", "Gun_AK47" })
            {
                var d = DefDatabase<ThingDef>.GetNamedSilentFail(name);
                if (d != null) return d;
            }
            return DefDatabase<ThingDef>.AllDefs.Where(d => d.IsRangedWeapon && d.equipmentType == EquipmentType.Primary && d.techLevel == TechLevel.Industrial && !d.destroyOnDrop)
                .OrderByDescending(d => d.BaseMarketValue).FirstOrDefault();
        }

        /// <summary>Combat Extended guns need ammo in the inventory; found by reflection so CE stays optional.</summary>
        internal static void GiveCEAmmo(Pawn p, ThingWithComps gun, int count)
        {
            foreach (var comp in gun.AllComps)
            {
                if (comp.GetType().Name != "CompAmmoUser") continue;
                object props = comp.props;
                object ammoSet = props?.GetType().GetField("ammoSet")?.GetValue(props);
                var list = ammoSet?.GetType().GetField("ammoTypes")?.GetValue(ammoSet) as System.Collections.IList;
                if (list == null || list.Count == 0) return;
                var ammo = list[0]?.GetType().GetField("ammo")?.GetValue(list[0]) as ThingDef;
                if (ammo == null) return;
                Thing t = ThingMaker.MakeThing(ammo);
                t.stackCount = count;
                p.inventory.innerContainer.TryAdd(t);
                // and a full magazine: a CE gun made by ThingMaker starts empty, and a drafted pawn under orders did not
                // reload it - Lab colonists and the assaultbase squad fired almost nothing (2026-12-18 shot counter: 0 / 9)
                try { comp.GetType().GetMethod("ResetAmmoCount")?.Invoke(comp, new object[] { ammo }); }
                catch (Exception e) { TaiLog.Caught("AILab.GiveCEAmmo (fill magazine)", e); }
                // CE finds reload ammo in its inventory comp's cached ammo list, refreshed on its own schedule: ammo put
                // straight into the pack was invisible to it, so the pawn tried to reload over and over (the player's
                // screenshot: "Reloading R3 Menstruum!" with 180 cartridges in the pack, never used)
                try
                {
                    foreach (var pc in p.AllComps)
                        if (pc.GetType().Name == "CompInventory") { pc.GetType().GetMethod("UpdateInventory")?.Invoke(pc, null); break; }
                }
                catch (Exception e) { TaiLog.Caught("AILab.GiveCEAmmo (inventory cache)", e); }
                return;
            }
        }

        /// <summary>Raid memory seed (two-run memory tests: run B starts with what run A learned).</summary>
        private void SeedMemory(Faction f)
        {
            var cfg = AILab.Config;
            if (cfg.memory == null || cfg.memory.Count == 0) return;
            var mem = GameComponent_RaidMemory.Instance?.For(f, true);
            if (mem == null) { notes += "memorySeed=noComponent "; return; }
            foreach (var kv in cfg.memory)
            {
                var fi = typeof(FactionRaidMemory).GetField(kv.Key, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (fi == null) { notes += "memorySeed?" + kv.Key + " "; continue; }
                if (fi.FieldType == typeof(float)) fi.SetValue(mem, kv.Value);
                else if (fi.FieldType == typeof(int)) fi.SetValue(mem, (int)kv.Value);
            }
            mem.lastDecayTick = Find.TickManager.TicksGame;
            notes += "memorySeed=[" + mem.Describe() + "] ";
        }

        private void SpawnRaid()
        {
            var cfg = AILab.Config;
            // same helper the vanilla raid uses: a hostile faction that can field a combat group at these points;
            // some factions fail to generate a raid - retry with another one (up to 5 attempts)
            notes += "hostiles=" + string.Join("|", Find.FactionManager.AllFactionsListForReading.Where(f => !f.IsPlayer && f.def.humanlikeFaction && f.HostileTo(Faction.OfPlayer)).Select(f => f.def.defName).Distinct()) + " ";
            var tried = new HashSet<Faction>();
            Rand.PushState(cfg.seed * 7 + 3);   // same faction choice in every variant of a seed
            try {
            for (int attempt = 0; attempt < 5 && raiders.Count == 0; attempt++)
            {
                bool Wanted(Faction f) => !tried.Contains(f) && (f.def.humanlikeFaction || !string.IsNullOrEmpty(cfg.faction))
                                          && (string.IsNullOrEmpty(cfg.faction) ? f.def.techLevel >= TechLevel.Industrial : f.def.defName == cfg.faction);
                if (!PawnGroupMakerUtility.TryGetRandomFactionForCombatPawnGroup(cfg.points, out raidFaction, Wanted, allowNonHumanlike: !string.IsNullOrEmpty(cfg.faction))
                    && !PawnGroupMakerUtility.TryGetRandomFactionForCombatPawnGroup(cfg.points, out raidFaction, f => !tried.Contains(f) && f.def.humanlikeFaction, allowNonHumanlike: false))
                {
                    notes += "noHostileFaction ";
                    return;
                }
                tried.Add(raidFaction);
                TrySpawnRaidFrom(raidFaction);
            }
            } finally { Rand.PopState(); }
        }

        private void TrySpawnRaidFrom(Faction faction)
        {
            var cfg = AILab.Config;
            raidFaction = faction;
            SeedMemory(raidFaction);   // before the incident too: escalation, intent and the raid letter read it there
            var before = new HashSet<Pawn>(map.mapPawns.SpawnedPawnsInFaction(raidFaction));
            var parms = new IncidentParms
            {
                target = map,
                points = cfg.points,
                faction = raidFaction,
                raidStrategy = RaidStrategyDefOf.ImmediateAttack,
                raidArrivalMode = PawnsArrivalModeDefOf.EdgeWalkIn,
                spawnCenter = EntryCell(),
                forced = true
            };
            // memory preset: the faction already lost raiders to the turrets, and survivors got home to tell it
            if (cfg.memoryPreset == "turrets" && GameComponent_RaidMemory.Instance != null)
            {
                var mem = GameComponent_RaidMemory.Instance.For(raidFaction, true);
                mem.intel = Math.Max(mem.intel, 0.6f);
                mem.hitTurret = Math.Max(mem.hitTurret, 3f);
                notes += "memoryPreset=turrets ";
            }
            // same raid (faction pick aside) in every variant of a seed: seed the pawn generation
            Rand.PushState(cfg.seed * 104729 + raidFaction.loadID);
            bool ok;
            try { ok = IncidentDefOf.RaidEnemy.Worker.TryExecute(parms); }
            finally { Rand.PopState(); }
            foreach (Pawn p in map.mapPawns.SpawnedPawnsInFaction(raidFaction))
                if (!before.Contains(p)) raiders.Add(p);
            notes += "faction=" + raidFaction.def.defName + " raidOk=" + ok + " entry=" + parms.spawnCenter + " ";
            // the same raid in every variant (LabRaidRecord): rebuild the raiders from the record, or write it
            bool replayed = false;
            if (!string.IsNullOrEmpty(cfg.raidRecord) && raiders.Count > 0)
            {
                string note = LabRaidRecord.RecordOrReplay(cfg.raidRecord, raiders, "raid");
                notes += note + " ";
                replayed = note.Contains("replayed");
            }
            bool leaderChanged = raiders.Count > 0 && (ApplyLeaderIntel(cfg) | replayed);
            // a gear tier is the colony's own kit: it overrides "the raid's weaker half" (0.5.0)
            bool matchRaid = cfg.defenderGear == "matchRaid" && string.IsNullOrEmpty(cfg.defenderTier);
            // 3 to 1: the defenders are a third of the raid (at least one). Not in colony sizing (0.5.0): a colony does not
            // shrink because the raid is small.
            if (ColonySizing(cfg)) notes += "defenders=" + defenders.Count + " (colony sizing, raid " + raiders.Count + ", turrets " + turretsPlaced + ") ";
            else if (raiders.Count > 0 && cfg.attackRatio > 0f)
            {
                int want = Math.Max(1, (int)Math.Round(raiders.Count(r => r.RaceProps.Humanlike || r.RaceProps.IsMechanoid) / cfg.attackRatio));
                while (defenders.Count > want) { var d = defenders[defenders.Count - 1]; defenders.RemoveAt(defenders.Count - 1); if (d.Spawned) d.DeSpawn(); }
                notes += "defenders=" + defenders.Count + " (raid " + raiders.Count + ", ratio " + cfg.attackRatio + ") ";
            }
            if (raiders.Count > 0 && matchRaid) MatchDefendersToRaid();
            // shields after matching: defenders get the raid's original guns, never the shields or the swapped one-handers
            if (raiders.Count > 0 && cfg.shields > 0) GiveShields(cfg.shields);
            // ... and the same colonists (after they copied the raid's kit)
            if (!string.IsNullOrEmpty(cfg.raidRecord) && defenders.Count > 0)
                notes += LabRaidRecord.RecordOrReplay(cfg.raidRecord + ".defenders", defenders, "defender") + " ";
            if (raiders.Count > 0 && matchRaid) MapComponent_TacticalAI.For(map)?.Threat.RebuildNow();
            else MapComponent_TacticalAI.For(map)?.Threat.ForceRebuild();
            if (raiders.Count > 0 && matchRaid)
            {
                // the raid planned the moment it spawned, against the old defenders: plan again against the matched ones
                Lord lord = raiders[0].GetLord();
                SeedMemory(raidFaction);   // after the defenders copied the raid's kit: the re-plan adapts from memory
                if (lord != null && AssaultPlanner.Plans.Remove(lord.loadID)) lord.CurLordToil?.UpdateAllDuties();
            }
            else if (leaderChanged)
            {
                Lord lord = raiders[0].GetLord();
                if (lord != null && AssaultPlanner.Plans.Remove(lord.loadID)) lord.CurLordToil?.UpdateAllDuties();
            }
            attackerScore = ForceEstimate.Attackers(raiders);
            defenderScore = defenders.Sum(ForceEstimate.PawnScore);
            attackerGear = raiders.Sum(GearValue);
            defenderGear = defenders.Sum(GearValue);
        }

        private float attackerScore, defenderScore, attackerGear, defenderGear;
        private int trapsAtStart;
        private string leaderNote = "";

        private static readonly string[] IntelTraits = { "TooSmart", "SlowLearner", "FastLearner", "Dumb", "Ignorant", "ChaoticGenius" };

        /// <summary>Tactical competence tests: set the raid leader's Intellectual skill and intelligence trait. True if changed.</summary>
        private bool ApplyLeaderIntel(LabConfig cfg)
        {
            if (cfg.leaderIntellectual < 0 && string.IsNullOrEmpty(cfg.leaderTrait)) return false;
            Pawn leader = Competence.PickLeader(raiders.Where(r => r.Spawned && !r.Downed).ToList());
            if (leader?.skills == null || leader.story?.traits == null) { notes += "leaderIntel=none "; return false; }
            if (cfg.leaderIntellectual >= 0)
            {
                var sk = leader.skills.GetSkill(SkillDefOf.Intellectual);
                if (sk != null) { sk.Level = Math.Min(20, cfg.leaderIntellectual); sk.xpSinceLastLevel = 0f; }
            }
            if (!string.IsNullOrEmpty(cfg.leaderTrait))
            {
                foreach (var t in leader.story.traits.allTraits.Where(t => IntelTraits.Contains(t.def.defName)).ToList()) leader.story.traits.RemoveTrait(t);
                TraitDef td = cfg.leaderTrait == "none" ? null : DefDatabase<TraitDef>.GetNamedSilentFail(cfg.leaderTrait);   // "none": no intelligence trait
                if (td != null) leader.story.traits.GainTrait(new Trait(td, td.degreeDatas[0].degree, true));
                else if (cfg.leaderTrait != "none") notes += "unknownTrait=" + cfg.leaderTrait + " ";
            }
            leader.Notify_DisabledWorkTypesChanged();
            StatDefOf.GlobalLearningFactor.Worker.ClearCacheForThing(leader);
            leaderNote = leader.LabelShort + " (" + leader.kindDef.defName + ") Intellectual " + (leader.skills.GetSkill(SkillDefOf.Intellectual)?.Level ?? -1)
                         + " traits " + string.Join(",", leader.story.traits.allTraits.Select(t => t.def.defName));
            notes += "leaderIntel=[" + leaderNote + "] ";
            return true;
        }

        /// <summary>Traps (IEDs, spike traps) on the raid's approach: a band east of the base, the killbox corridor too.</summary>
        private void PlaceTraps(LabConfig cfg)
        {
            if (cfg.traps <= 0) return;
            ThingDef ied = DefDatabase<ThingDef>.GetNamedSilentFail("TrapIED_HighExplosive");
            ThingDef spike = DefDatabase<ThingDef>.GetNamedSilentFail("TrapSpike");
            var rnd = new System.Random(cfg.seed * 13 + 5);
            var cells = new List<IntVec3>();
            if (cfg.scenario == "killbox")
                for (int dx = 2; dx <= 8; dx += 3) cells.Add(new IntVec3(center.x + 7 + dx, 0, center.z));   // the corridor (base wall at +7)
            // a band across the way in: on the walking route from the raid's entry, 12-34 cells out, every 2nd cell, 2 cells to
            // either side too (a minefield the straight way in crosses)
            IntVec3 entry = EntryCell();
            if (entry.IsValid)
                using (PawnPath path = map.pathFinder.FindPathNow(entry, center, TraverseParms.For(TraverseMode.PassDoors, Danger.Deadly), null, PathEndMode.Touch))
                    if (path != null && path.Found)
                    {
                        var nodes = path.NodesReversed.Where(n => n.DistanceTo(center) >= 12f && n.DistanceTo(center) <= 34f).ToList();
                        for (int i = 0; i < nodes.Count && cells.Count < cfg.traps; i += 2)
                            foreach (int dz in new[] { 0, 2, -2 })
                            {
                                var c = nodes[i] + new IntVec3(0, 0, dz);
                                if (c.InBounds(map) && c.Standable(map) && c.GetFirstBuilding(map) == null && !cells.Contains(c)) cells.Add(c);
                            }
                    }
            for (int i = 0; i < 400 && cells.Count < cfg.traps; i++)
            {
                var c = new IntVec3(center.x + 12 + rnd.Next(0, 24), 0, center.z + rnd.Next(-16, 17));
                if (!c.InBounds(map) || !c.Standable(map) || c.GetFirstBuilding(map) != null || cells.Any(o => o.DistanceTo(c) < 2.5f)) continue;
                cells.Add(c);
            }
            int n = 0;
            foreach (var c in cells.Take(cfg.traps))
            {
                ThingDef d = (n % 2 == 0 ? ied : spike) ?? ied ?? spike;
                if (d == null || !c.Standable(map)) continue;
                try
                {
                    Thing t = ThingMaker.MakeThing(d, d.MadeFromStuff ? GenStuff.DefaultStuffFor(d) : null);
                    t.SetFaction(Faction.OfPlayer);
                    GenSpawn.Spawn(t, c, map);
                    n++;
                }
                catch (Exception e) { notes += "trapFail=" + e.Message + " "; break; }
            }
            trapsAtStart = n;
            notes += "traps=" + n + " ";
        }

        private int TrapsLeft() => map == null ? 0 : map.listerBuildings.allBuildingsColonist.Count(b => b is Building_Trap && b.Spawned);
        private long defenderSuppressedTicks, defenderHunkerTicks;
        private int withdrawStartTick = -1, lostAfterWithdraw;
        private readonly HashSet<int> throwsSeen = new HashSet<int>();   // CE opportunistic throws (ours and CE's own), by job id
        private int flammablesAtStart;

        /// <summary>Arson targets: flammable colony buildings and crops in growing zones.</summary>
        private int CountFlammables()
        {
            int n = 0;
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
                if (b.Spawned && b.GetStatValue(StatDefOf.Flammability) >= 0.5f) n++;
            foreach (Zone z in map.zoneManager.AllZones)
                if (z is Zone_Growing)
                    foreach (IntVec3 c in z.Cells) if (c.GetPlant(map) is Plant p && p.Spawned) n++;
            return n;
        }

        private static float GearValue(Pawn p) =>
            (p.equipment?.Primary?.MarketValue ?? 0f) + (p.apparel?.WornApparel.Sum(a => a.MarketValue) ?? 0f);

        /// <summary>
        /// Realistic odds: each defender takes the kit of one of the raid's best-armed raiders (ranged first, by weapon value)
        /// - a copy of the weapon (with CE ammo), the apparel it can wear, and the Shooting / Melee skill levels.
        /// </summary>
        /// <summary>
        /// A gun a colony facing this raid would own: tech level up to the faction's (at least Industrial for gun
        /// factions, Medieval for low-tech raids), value closest to the raid's mean weapon value. Deterministic.
        /// </summary>
        private static ThingDef ColonyGunFor(Faction f, List<Pawn> armed)
        {
            float target = armed.Count > 0 ? armed.Average(r => r.equipment.Primary.MarketValue) : 300f;
            TechLevel tech = f?.def.techLevel ?? TechLevel.Industrial;
            if (tech < TechLevel.Medieval) tech = TechLevel.Medieval;
            // the faction's own gun pool (weapon tags its pawn kinds spawn with); else common gun tags
            var tags = new HashSet<string>();
            foreach (var gm in f?.def.pawnGroupMakers ?? new List<PawnGroupMaker>())
                foreach (var o in gm.options)
                    if (o.kind?.weaponTags != null) foreach (var t in o.kind.weaponTags) tags.Add(t);
            bool Gun(ThingDef d) => d.IsRangedWeapon && d.equipmentType == EquipmentType.Primary && !d.destroyOnDrop && !OneShot(d) && d.techLevel <= tech
                                     && d.techLevel >= TechLevel.Medieval && d.weaponTags != null && !d.defName.Contains("Flare")
                                     && !d.Verbs.Any(v => v.defaultProjectile?.projectile?.explosionRadius > 0f || (v.defaultProjectile?.projectile?.flyOverhead ?? false));
            var pool = DefDatabase<ThingDef>.AllDefs.Where(d => Gun(d) && d.weaponTags.Any(tags.Contains)).ToList();
            if (pool.Count == 0)
                pool = DefDatabase<ThingDef>.AllDefs.Where(d => Gun(d) && d.weaponTags.Any(t => t == "SimpleGun" || t == "IndustrialGunAdvanced")).ToList();
            return pool
                .OrderBy(d => Math.Abs(d.BaseMarketValue - target)).ThenBy(d => d.defName).FirstOrDefault();
        }

        /// <summary>A thrown or one-use weapon (grenades, rocket launchers): never a defender's main gun.</summary>
        private static bool OneShot(ThingDef d) =>
            d.Verbs.Any(v => (v.verbClass?.Name.Contains("OneUse") ?? false) || (v.verbClass?.Name.Contains("Throw") ?? false)) || d.IsStuff;

        private void MatchDefendersToRaid()
        {
            // fair test (playtest: "defenders still have better weapons than attackers"): defenders are never better armed than
            // the raid - kits only from the weaker half of the raid's guns (median and below), Shooting / Melee capped at the
            // raid's median, never a grenade or other one-shot as the "gun"; their only edge is the fortification
            // donors: the weaker half of the whole raid by fighting value (the planner's force score: weapon, skill, armour),
            // not of its gunners only - tl1 showed defenders kitted from the weaker half of the guns still scored twice the
            // raid's average per head (its melee fighters, grenadiers and medics pull the average down). A melee donor gives
            // a melee kit: the raid's own brawlers can't shoot either.
            var armed = raiders.Where(r => r.RaceProps.Humanlike && r.equipment?.Primary != null && !OneShot(r.equipment.Primary.def)).ToList();
            var donors = armed.OrderBy(ForceEstimate.PawnScore).ThenBy(r => r.thingIDNumber).Take(Math.Max(1, (armed.Count + 1) / 2)).ToList();
            if (donors.Count == 0) return;
            bool raidHasGuns = armed.Any(r => r.equipment.Primary.def.IsRangedWeapon);
            int MedianSkill(SkillDef sk)
            {
                var lv = raiders.Where(r => r.skills != null).Select(r => r.skills.GetSkill(sk)?.Level ?? 0).OrderBy(x => x).ToList();
                return lv.Count == 0 ? 20 : lv[lv.Count / 2];
            }
            int medShoot = MedianSkill(SkillDefOf.Shooting), medMelee = MedianSkill(SkillDefOf.Melee);
            Rand.PushState(AILab.Config.seed * 7919);
            try
            {
                ThingDef colonyGun = !raidHasGuns ? ColonyGunFor(raidFaction, armed) : null;   // guns only if the raid has none at all
                for (int i = 0; i < defenders.Count; i++)
                {
                    // spread over the weaker half, weakest first; more defenders than donors: cycle
                    int di = donors.Count >= defenders.Count ? Math.Min(donors.Count - 1, (int)((i + 0.5f) * donors.Count / defenders.Count)) : i % donors.Count;
                    Pawn d = defenders[i], src = donors[di];
                    try
                    {
                        var w = src.equipment.Primary;
                        d.equipment.DestroyAllEquipment();
                        // a raid without guns (melee / bows only): the colony's own gun of the raid's tech level and value
                        bool own = colonyGun != null;
                        var gun = own ? (ThingWithComps)ThingMaker.MakeThing(colonyGun, colonyGun.MadeFromStuff ? GenStuff.DefaultStuffFor(colonyGun) : null)
                                      : (ThingWithComps)ThingMaker.MakeThing(w.def, w.Stuff);
                        if (!own && w.TryGetQuality(out QualityCategory q)) gun.TryGetComp<CompQuality>()?.SetQuality(q, ArtGenerationContext.Outsider);
                        d.equipment.AddEquipment(gun);
                        if (gun.def.IsRangedWeapon) GiveCEAmmo(d, gun, 200);
                        d.apparel?.DestroyAll();
                        foreach (var a in src.apparel?.WornApparel ?? new List<Apparel>())
                        {
                            if (!a.def.apparel.PawnCanWear(d) || !ApparelUtility.HasPartsToWear(d, a.def)) continue;
                            if (a is Apparel && a.GetType().Name == "Apparel_Shield") continue;   // defenders fight from cover: never a raider's shield
                            var copy = (Apparel)ThingMaker.MakeThing(a.def, a.Stuff);
                            if (a.TryGetQuality(out QualityCategory aq)) copy.TryGetComp<CompQuality>()?.SetQuality(aq, ArtGenerationContext.Outsider);
                            if (d.apparel.CanWearWithoutDroppingAnything(copy.def)) d.apparel.Wear(copy, false);
                        }
                        foreach (var sk in new[] { SkillDefOf.Shooting, SkillDefOf.Melee })
                        {
                            var to = d.skills?.GetSkill(sk);
                            var from = src.skills?.GetSkill(sk);
                            if (to != null && from != null) to.Level = Math.Min(from.Level, sk == SkillDefOf.Shooting ? medShoot : medMelee);
                        }
                    }
                    catch (Exception e) { notes += "matchError(" + e.GetType().Name + ") "; }
                }
            }
            finally { Rand.PopState(); }
            notes += "defenderGear=matchRaid [" + string.Join(", ", defenders.Select(d => (d.equipment?.Primary?.def.defName ?? "none") + "/" + (d.equipment?.PrimaryEq?.PrimaryVerb?.GetType().Name ?? "noVerb") + (d.equipment?.PrimaryEq?.PrimaryVerb?.IsMeleeAttack == true ? "(melee)" : "") + (d.drafter?.Drafted == true ? "" : "(undrafted)"))) + "] ";
        }

        /// <summary>
        /// Shield-wall tests: n raiders (one-handed gunners first, then the rest) get a body shield of the faction's tech
        /// (CE ballistic shield, else the best other body shield); two-handed guns are swapped for the best one-handed gun
        /// the faction could own. Seeded.
        /// </summary>
        private void GiveShields(int n)
        {
            TechLevel tech = raidFaction?.def.techLevel ?? TechLevel.Industrial;
            ThingDef shield = DefDatabase<ThingDef>.GetNamedSilentFail("CE_Apparel_BallisticShield");
            if (shield == null || shield.techLevel > tech)
                shield = DefDatabase<ThingDef>.AllDefs.Where(d => d.IsApparel && ShieldWall.IsBodyShield(d) && d.techLevel <= tech)
                    .OrderByDescending(d => d.BaseMarketValue).ThenBy(d => d.defName).FirstOrDefault();
            if (shield == null) { notes += "shields=none "; return; }
            bool OneHanded(ThingDef d) => d.weaponTags?.Contains("CE_OneHandedWeapon") ?? false;
            var oneHands = DefDatabase<ThingDef>.AllDefs
                .Where(d => d.IsRangedWeapon && OneHanded(d) && d.equipmentType == EquipmentType.Primary && !d.destroyOnDrop && d.techLevel <= tech && d.techLevel >= TechLevel.Medieval
                            && !d.Verbs.Any(v => v.defaultProjectile?.projectile?.explosionRadius > 0f) && !d.defName.Contains("Flare"))
                .OrderBy(d => d.defName).ToList();
            // the one-handed gun closest in value to the gun it replaces (the raid must not get stronger)
            ThingDef OneHandFor(ThingDef old) => oneHands.OrderBy(d => Math.Abs(d.BaseMarketValue - old.BaseMarketValue)).FirstOrDefault();
            ThingDef oneHand = null;
            var cands = raiders.Where(r => r.RaceProps.Humanlike && r.apparel != null && r.equipment?.Primary != null && r.equipment.Primary.def.IsRangedWeapon && !ShieldWall.HasBodyShield(r))
                               .OrderBy(r => OneHanded(r.equipment.Primary.def) ? 0 : 1).ThenBy(r => r.equipment.Primary.MarketValue).ThenBy(r => r.thingIDNumber).Take(n).ToList();
            int given = 0;
            foreach (var r in cands)
            {
                try
                {
                    if (!OneHanded(r.equipment.Primary.def))
                    {
                        oneHand = OneHandFor(r.equipment.Primary.def);
                        if (oneHand == null) continue;
                        r.equipment.DestroyAllEquipment();
                        var gun = (ThingWithComps)ThingMaker.MakeThing(oneHand, oneHand.MadeFromStuff ? GenStuff.DefaultStuffFor(oneHand) : null);
                        r.equipment.AddEquipment(gun);
                        GiveCEAmmo(r, gun, 200);
                    }
                    var sh = (Apparel)ThingMaker.MakeThing(shield, shield.MadeFromStuff ? GenStuff.DefaultStuffFor(shield) : null);
                    r.apparel.Wear(sh, false);
                    given++;
                }
                catch (Exception e) { notes += "shieldError(" + e.GetType().Name + ") "; }
            }
            notes += "shields=" + given + "x" + shield.defName + (oneHand != null ? "/" + oneHand.defName : "") + " ";
        }

        // ---------------- run & metrics ----------------

        private bool labDownDone, labCarryDone;
        private bool labCollapseDone;
        private int labCollapsed;
        private int defendersDownSince = -1;
        private int labCarryAt = int.MaxValue;
        private Pawn labDowned;

        private void RunTick(int now)
        {
            ticksRun++;
            if (now % 60 == 0) LabDefenders.Tick(map, center, defenders, raiders, now);
            Alert(now);
            TopUpBatteries(now);
            // targets of opportunity (Momentum): the defence collapses - all but a few defenders go down, nearest the raid first
            int collapseAt = AILab.Config.defenderCollapseTick;
            if (collapseAt >= 0 && !labCollapseDone && now - raidStartTick >= collapseAt)
            {
                labCollapseDone = true;
                IntVec3 from = AssaultPlanner.Centre(raiders.Where(r => r.Spawned && !r.Downed && !r.Dead).ToList());
                if (!from.IsValid) from = center;
                var standing = defenders.Where(d => d.Spawned && !d.Dead && !d.Downed).OrderBy(d => d.Position.DistanceToSquared(from)).ToList();
                int n = Math.Max(0, standing.Count - Math.Max(0, AILab.Config.defenderCollapseKeep));
                for (int i = 0; i < n; i++)
                {
                    try { HealthUtility.DamageUntilDowned(standing[i], false); labCollapsed++; }
                    catch (Exception e) { notes += "collapseFailed=" + e.Message + " "; }
                }
                notes += "defendersCollapsed=" + labCollapsed + "@" + (now - raidStartTick) + " ";
            }
            // rescue / covering-fire tests: down the raider most in the defenders' fire, nearest the base (no bleeding)
            int downAt = TacticalAIMod.Settings.labDownRaiderTick;
            if (downAt > 0 && !labDownDone && now - raidStartTick >= downAt && now % 30 == 0)
            {
                // the first raider from then on who is in a defender's fire or sight (waits up to 50 s for one)
                Pawn victim = raiders.Where(r => r.Spawned && !r.Downed && !r.Dead && CoverCarry.InFire(map, r.Position))
                                     .OrderBy(r => r.Position.DistanceToSquared(center)).FirstOrDefault();
                if (victim != null || now - raidStartTick >= downAt + 3000) { labDownDone = true; downAt = now - raidStartTick; labCarryAt = now + 60; }
                if (victim != null)
                {
                    HealthUtility.DamageUntilDowned(victim, false);
                    notes += "labDowned=" + victim.LabelShort + "@" + victim.Position + " ";
                    labDowned = victim;
                }
            }
            // ... and a second later the nearest healthy raider carries him off toward the raid's edge (as a withdrawal
            // carrier does), so the covering fire has something to cover
            if (labDowned != null && !labCarryDone && now >= labCarryAt)
            {
                labCarryDone = true;
                if (labDowned.Spawned && labDowned.Downed)
                {
                    Pawn carrier = raiders.Where(r => r != labDowned && r.Spawned && !r.Downed && !r.Dead && !r.InMentalState && r.carryTracker?.CarriedThing == null
                                                      && r.CanReserveAndReach(labDowned, PathEndMode.Touch, Danger.Deadly))
                                          .OrderBy(r => r.Position.DistanceToSquared(labDowned.Position)).FirstOrDefault();
                    IntVec3 edge = EntryCell();
                    if (carrier != null && edge.IsValid)
                    {
                        Job carry = JobMaker.MakeJob(JobDefOf.Kidnap, labDowned, edge);
                        carry.count = 1;
                        carrier.jobs.StartJob(carry, JobCondition.InterruptForced);
                        notes += "labCarrier=" + carrier.LabelShort + " ";
                    }
                }
            }
            var tm = MapComponent_TacticalAI.For(map)?.Threat;
            if (tm != null)
            {
                threatMsSum += tm.LastTickMs;
                if (tm.LastTickMs > threatMsMax) threatMsMax = tm.LastTickMs;
            }
            int raidersActive = 0, raidersLost = 0;
            foreach (Pawn r in raiders)
            {
                if ((r.Dead || r.Downed) && casualtyLogged.Add(r)) LogCasualty(r, now, tm);
                if (r.Dead || !r.Spawned || r.Downed) { if (r.Downed && firstRaiderDownTick < 0) firstRaiderDownTick = now - raidStartTick; if (r.Dead || r.Downed) raidersLost++; continue; }
                raidersActive++;
                lastJobOf[r] = r.CurJobDef?.defName ?? "none";
                if (r.CurJobDef?.defName == "OpportunisticAttack" && r.CurJob != null) throwsSeen.Add(r.CurJob.loadID);
                lastPosOf[r] = r.Position;
                // contact direction: first time this raider gets within 12 cells of the defenders
                if (!contactSectorOf.ContainsKey(r) && r.Position.DistanceTo(center) <= 12f)
                {
                    int sector = (int)(AssaultPlanner.Bearing(center, r.Position) / 60f) % 6;
                    contactSectorOf[r] = sector;
                    if (!firstContactBySector.ContainsKey(sector)) firstContactBySector[sector] = now - raidStartTick;
                }
                // hitting the player's walls
                Job cj = r.CurJob;
                if (cj != null && cj.targetA.Thing is Building wb && wb.Faction == Faction.OfPlayer && wb.def == ThingDefOf.Wall) wallAttackTicks++;
                raiderTicksAlive++;
                if (Posture.IsProne(r)) raiderProneTicks++;
                int rs = Suppression.State(r);
                if (rs >= 1) raiderSuppressedTicks++;
                if (rs == 2) raiderHunkerTicks++;
                float f = tm?.FireAt(r.Position) ?? 0f;
                exposureSum += f;
                if (f > 0.5f) raiderTicksInFire++;
                if (killZone.Contains(r.Position)) raiderTicksInKillZone++;
            }
            var plan = AssaultPlanner.LastPlan;
            if (plan != null && plan.hHourTick >= 0 && raidersLostBeforeHHour < 0) raidersLostBeforeHHour = raidersLost;
            if (withdrawStartTick < 0 && ((plan != null && plan.withdrawTick >= 0)
                || raiders.Any(r => r.Spawned && (r.MentalStateDef == MentalStateDefOf.PanicFlee || r.GetLord()?.CurLordToil is LordToil_PanicFlee))))
                withdrawStartTick = now - raidStartTick;
            if ((now - raidStartTick) % 300 == 0) Snapshot(now, tm);
            if ((now - raidStartTick) % 1500 == 0)
                TaiLog.Lab("shots t=" + (now - raidStartTick) + ": raiders " + LabShots.HostileShots + ", colony " + LabShots.PlayerShots + " | raiders: " + LabShots.Readout(raiders.Take(8)));
            if (firstBreachTick < 0 && (now - raidStartTick) % 30 == 0 && BarrierCount() < barriersAtStart) firstBreachTick = now - raidStartTick;
            int defendersActive = 0;
            foreach (Pawn d in defenders)
            {
                if (d.Dead || d.Downed) { if (firstDefenderDownTick < 0) firstDefenderDownTick = now - raidStartTick; continue; }
                defendersActive++;
                int sup = Suppression.State(d);
                if (sup >= 1) defenderSuppressedTicks++;
                if (sup == 2) defenderHunkerTicks++;
            }
            if (raidersActive == 0)
            {
                // how the raid ended (fn2 / vg1: raiders that carried off downed colonists or left after enough damage were
                // scored as beaten): the lord's last transition decides - kidnap, satisfied (colony damage), planned withdrawal
                string last = Patch_LabTransitions.Last ?? "";
                outcome = last.Contains("Kidnap") ? "raidKidnap"
                        : last.Contains("FractionColonyDamageTaken") ? "raidSatisfied"
                        : Withdrawal.Started > 0 ? "raidWithdrew"
                        : "raidDefeated";
            }
            else if (defendersActive == 0)
            {
                // slaving / punitive tests: what the raid does after the defence is down is the point - run on up to 60 s
                if (defendersDownSince < 0) defendersDownSince = now;
                // ... and a raid that presses on (Momentum): what it takes once nobody stands is the point too
                bool watchAfter = plan != null && (plan.intent != RaidIntent.Plunder || plan.pressOn) && now - defendersDownSince < 3600;
                if (!watchAfter) outcome = "defendersDown";
            }
            else if (now - raidStartTick > AILab.Config.maxTicks)
                outcome = AssaultPlanner.LastPlan != null && AssaultPlanner.LastPlan.mode == PlanMode.Siege ? "siege" : "timeout";
            if (outcome.Length > 0)
            {
                // raid memory: write what the faction learned now (the Lab ends here; the game would do it when the last raider leaves)
                foreach (var pl in AssaultPlanner.Plans.Values) if (pl.map == map) FactionMemory.TryFinish(pl, force: true);
                realTime.Stop();
                state = State.Done;
                WriteResults();
            }
        }

        private readonly List<Dictionary<string, object>> timeline = new List<Dictionary<string, object>>();
        private int lastSampleT;
        private double lastSampleReal, lastSamplePerf;

        /// <summary>Every 300 ticks: where the raiders are, how exposed, and what they're doing.</summary>
        private void Snapshot(int now, ThreatMap tm)
        {
            int active = 0, inZone = 0, inFire = 0;
            double dist = 0;
            var jobs = new Dictionary<string, int>();
            var toils = new Dictionary<string, int>();
            var targets = new Dictionary<string, int>();
            foreach (Pawn r in raiders)
            {
                if (r.Dead || !r.Spawned || r.Downed) continue;
                active++;
                if (killZone.Contains(r.Position)) inZone++;
                if ((tm?.FireAt(r.Position) ?? 0f) > 0.5f) inFire++;
                dist += r.Position.DistanceTo(center);
                string j = r.CurJobDef?.defName ?? "none";
                jobs[j] = jobs.TryGetValue(j, out int n) ? n + 1 : 1;
                string t = r.GetLord()?.CurLordToil?.GetType().Name ?? "noLord";
                toils[t] = toils.TryGetValue(t, out int m) ? m + 1 : 1;
                string tg = TargetKind(r);
                if (tg != null) targets[tg] = targets.TryGetValue(tg, out int k) ? k + 1 : 1;
            }
            // game speed since the last sample (ticks per real second) and our share of it: TPS per phase of the raid
            double realNow = realTime.Elapsed.TotalSeconds, perfNow = Perf.TotalMs;
            int dt = (now - raidStartTick) - lastSampleT;
            double tps = realNow - lastSampleReal > 0.01 ? Math.Round(dt / (realNow - lastSampleReal), 1) : 0;
            double aiMs = dt > 0 ? Math.Round((perfNow - lastSamplePerf) / dt, 4) : 0;
            lastSampleT = now - raidStartTick; lastSampleReal = realNow; lastSamplePerf = perfNow;
            timeline.Add(new Dictionary<string, object>
            {
                ["t"] = now - raidStartTick,
                ["tps"] = tps,
                ["aiMs"] = aiMs,
                ["active"] = active,
                ["inKillZone"] = inZone,
                ["inFire"] = inFire,
                ["threatSources"] = tm?.LastSourceCount ?? -1,
                ["maxFire"] = tm != null ? Math.Round(tm.MaxFire, 2) : -1,
                ["meanDistToBase"] = active > 0 ? Math.Round(dist / active, 1) : 0,
                ["jobs"] = jobs,
                ["lordToils"] = toils,
                ["attackTargets"] = targets,
                ["wallDamage"] = WallDamage()
            });
        }

        /// <summary>What an attacking raider is hitting: pawn, one of the player's buildings, rock, plant, other.</summary>
        private static string TargetKind(Pawn r)
        {
            var job = r.CurJob;
            if (job == null || (job.def != JobDefOf.AttackMelee && job.def != JobDefOf.AttackStatic && job.def != JobDefOf.UseVerbOnThing)) return null;
            Thing t = job.targetA.Thing;
            if (t == null) return "cell";
            if (t is Pawn p) return p.Faction == Faction.OfPlayer ? "colonist" : "pawn";
            if (t.def.mineable) return "rock";
            if (t is Plant) return "plant";
            if (t is Building b && b.Faction == Faction.OfPlayer) return "player:" + b.def.defName;
            return "other:" + t.def.defName;
        }

        private readonly List<Building> trackedWalls = new List<Building>();
        private int trackedWallsMaxHp;

        private void TrackWalls()
        {
            trackedWalls.Clear();
            trackedWallsMaxHp = 0;
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
            {
                if (b.def != ThingDefOf.Wall) continue;
                trackedWalls.Add(b);
                trackedWallsMaxHp += b.MaxHitPoints;
            }
        }

        /// <summary>Hit points knocked off the player's walls since the raid started (destroyed walls count fully).</summary>
        private int WallDamage()
        {
            int left = 0;
            foreach (Building b in trackedWalls) if (!b.Destroyed) left += b.HitPoints;
            return trackedWallsMaxHp - left;
        }

        /// <summary>Where, when and doing what a raider went down (diagnostics for the breach team and the funnel).</summary>
        private void LogCasualty(Pawn r, int now, ThreatMap tm)
        {
            if (withdrawStartTick >= 0) lostAfterWithdraw++;
            IntVec3 pos = r.Spawned ? r.Position : (lastPosOf.TryGetValue(r, out var lp) ? lp : IntVec3.Invalid);
            var plan = AssaultPlanner.LastPlan;
            casualties.Add(new Dictionary<string, object>
            {
                ["t"] = now - raidStartTick,
                ["state"] = r.Dead ? "dead" : "downed",
                ["pos"] = pos.ToString(),
                ["fire"] = pos.IsValid && tm != null ? Math.Round(tm.FireAt(pos), 2) : -1,
                ["distToBase"] = pos.IsValid ? Math.Round(pos.DistanceTo(center), 1) : -1,
                ["inKillZone"] = pos.IsValid && killZone.Contains(pos),
                ["jobBefore"] = lastJobOf.TryGetValue(r, out var lj) ? lj : "none",
                ["breachTeam"] = plan != null && plan.breachTeam.Contains(r),
                ["afterWithdraw"] = withdrawStartTick >= 0,
                ["afterHHour"] = plan != null && plan.hHourTick >= 0
            });
        }

        private List<Dictionary<string, object>> RaiderStates()
        {
            var list = new List<Dictionary<string, object>>();
            foreach (Pawn r in raiders)
            {
                list.Add(new Dictionary<string, object>
                {
                    ["kind"] = r.kindDef?.defName,
                    ["weapon"] = r.equipment?.Primary?.def.defName ?? "none",
                    ["state"] = r.Dead ? "dead" : r.Downed ? "downed" : r.Spawned ? "active" : "left:" + (r.ParentHolder?.GetType().Name ?? "none"),
                    ["lastJob"] = r.CurJobDef?.defName ?? r.jobs?.curDriver?.job?.def?.defName ?? "none",
                    ["lord"] = r.GetLord()?.LordJob?.GetType().Name ?? "none",
                    ["mentalState"] = r.MentalStateDef?.defName ?? ""
                });
            }
            return list;
        }

        private void WriteResults()
        {
            var cfg = AILab.Config;
            var tm = map != null ? MapComponent_TacticalAI.For(map)?.Threat : null;
            int Count(List<Pawn> l, Func<Pawn, bool> f) => l.Count(f);
            var r = new Dictionary<string, object>
            {
                ["runId"] = cfg.runId,
                ["version"] = TacticalAIMod.Version,
                ["scenario"] = cfg.scenario,
                ["seed"] = cfg.seed,
                ["tickSeed"] = cfg.tickSeed,
                ["wave"] = Temperament.IsWave(raidFaction),
                ["memoryPreset"] = cfg.memoryPreset,
                ["siegesInstead"] = AssaultPlanner.SiegesInstead,
                ["waveCharges"] = AssaultPlanner.WaveCharges,
                ["reinforceWaves"] = Reinforcements.Waves,
                ["mortarAmmoPicks"] = MortarAmmo.Picks,
                ["siegeHarmRollsHeld"] = SiegeDigIn.HarmRollsHeld,
                ["killzoneHolds"] = BreachWaves.KillzoneHolds,
                ["scoutCalls"] = ScoutCall.Calls,
                ["casualtySummary"] = LabCasualties.Summary(),
                ["pushedOn"] = AssaultPlanner.PushedOn,
                ["holdBackWaits"] = JobGiver_HSKTAI_HoldBack.Waits,
                ["breachTeamsReplaced"] = AssaultPlanner.TeamsReplaced,
                ["bleedingGos"] = AssaultPlanner.BleedingGos,
                ["holdBackMoves"] = JobGiver_HSKTAI_HoldBack.Moves,
                ["siegeAssaults"] = Momentum.SiegeAssaults,
                ["scoutCalledArrived"] = ScoutCall.Arrived,
                ["scoutCallWhy"] = ScoutCall.LastWhy,
                ["killzoneVolleys"] = BreachWaves.KillzoneVolleys,
                ["killzoneGoneIn"] = BreachWaves.KillzoneGoneIn,
                ["siegeCampMovedBack"] = SiegeCampDepth.MovedBack,
                ["siegeGunsRolled"] = SiegeCampDepth.GunsRolled,
                ["siegeCampWhy"] = SiegeCampDepth.LastWhy,
                ["siegeClockHeld"] = SiegeDigIn.ClockHeld,
                ["siegeLossesHeld"] = SiegeDigIn.LossesHeld,
                ["siegeArtilleryWrecked"] = SiegeDigIn.ArtilleryWrecked,
                ["siegeArtilleryLeft"] = SiegeDigIn.ArtilleryLeft,
                ["mortarAmmoKept"] = MortarAmmo.Kept,
                ["mortarLastPick"] = MortarAmmo.LastPick,
                ["siegeMixedDrops"] = MortarAmmo.MixedDrops, ["gasSieges"] = SiegeGas.GasSieges, ["gasShellsSent"] = SiegeGas.ShellsSent, ["gasSiegeWhy"] = SiegeGas.LastWhy, ["mortarLastPick"] = MortarAmmo.LastPick,
                ["reinforcePawns"] = Reinforcements.Pawns,
                ["reinforceLastWhy"] = Reinforcements.LastWhy,
                ["heCrewGuns"] = CrewWeapons.HeGunsPicked,
                ["tickReseeds"] = Patch_LabTickSeed.Reseeds,
                ["points"] = cfg.points,
                ["aiEnabled"] = cfg.aiEnabled,
                ["outcome"] = outcome,
                ["ticks"] = ticksRun,
                ["realSeconds"] = Math.Round(realTime.Elapsed.TotalSeconds, 1),
                ["ticksPerRealSecond"] = realTime.Elapsed.TotalSeconds > 0 ? Math.Round(ticksRun / realTime.Elapsed.TotalSeconds, 1) : 0,
                ["raiders"] = raiders.Count,
                ["raidersKilled"] = Count(raiders, p => p.Dead),
                ["raidersDowned"] = Count(raiders, p => !p.Dead && p.Downed),
                ["raidersFled"] = Count(raiders, p => !p.Dead && !p.Spawned),
                ["defenders"] = defenders.Count,
                ["defendersKilled"] = Count(defenders, p => p.Dead),
                ["defendersDowned"] = Count(defenders, p => !p.Dead && p.Downed),
                ["ticksToFirstDefenderDown"] = firstDefenderDownTick,
                ["ticksToFirstRaiderDown"] = firstRaiderDownTick,
                ["raiderTicksAlive"] = raiderTicksAlive,
                ["raiderTicksInFire"] = raiderTicksInFire,
                ["raiderTicksInKillZone"] = raiderTicksInKillZone,
                ["meanExposurePerRaiderTick"] = raiderTicksAlive > 0 ? Math.Round(exposureSum / raiderTicksAlive, 3) : 0,
                ["aiMsPerTick"] = ticksRun > 0 ? Math.Round(Perf.TotalMs / ticksRun, 4) : 0,
                ["perfBreakdown"] = Perf.Report(ticksRun),
                ["gameMsPerTick"] = Perf.PerCall(Perf.GameTick), ["gameMaxTickMs"] = Perf.Max(Perf.GameTick), ["slowTicks"] = Perf.Slow, ["shotChecks"] = Targeting.ShotChecks, ["shotChecksSkipped"] = Targeting.ShotSkips, ["quickSuppression"] = Patch_RealSuppression.QuickAdds, ["routesReused"] = ThreatPathing.OnceHits, ["groupsTrickled"] = GroupTrickle.Groups, ["groupsDropped"] = GroupTrickle.Dropped, ["drawBench"] = PerfHooks.DrawBench(map), ["pawnsOnMap"] = map?.mapPawns.AllPawnsSpawnedCount ?? 0,
                ["threatMsPerTickMean"] = ticksRun > 0 ? Math.Round(threatMsSum / ticksRun, 4) : 0,
                ["threatMsPerTickMax"] = Math.Round(threatMsMax, 3),
                ["threatCycles"] = tm?.CompletedCycles ?? 0,
                ["threatLastCycleMs"] = Math.Round(tm?.LastCycleMs ?? 0, 3),
                ["threatSources"] = tm?.LastSourceCount ?? 0,
                ["smartBreaching"] = TacticalAIMod.Settings.smartBreaching,
                ["wallsAtStart"] = wallsAtStart,
                ["wallsDestroyed"] = map != null ? wallsAtStart - CountPlayerWalls() : 0,
                ["wallDamage"] = map != null ? WallDamage() : 0,
                ["wallMaxHp"] = trackedWallsMaxHp,
                ["assaultPlanner"] = TacticalAIMod.Settings.assaultPlanner,
                ["plan"] = AssaultPlanner.LastPlan?.Describe() ?? "",
                ["competence"] = AssaultPlanner.LastPlan != null ? Math.Round(Competence.Of(AssaultPlanner.LastPlan), 3) : -1,
                ["competenceBase"] = AssaultPlanner.LastPlan != null ? Math.Round(AssaultPlanner.LastPlan.competenceBase, 3) : -1,
                ["competenceRoll"] = AssaultPlanner.LastPlan != null ? Math.Round(AssaultPlanner.LastPlan.competenceRoll, 3) : -1,
                ["techCeiling"] = AssaultPlanner.LastPlan?.techCeiling ?? -1,
                ["leaderIntel"] = AssaultPlanner.LastPlan != null ? Math.Round(AssaultPlanner.LastPlan.leaderIntel, 3) : -1,
                ["competenceWhy"] = AssaultPlanner.LastPlan?.competenceWhy ?? "",
                ["commandLost"] = AssaultPlanner.LastPlan?.commandLost ?? false,
                ["doctrines"] = AssaultPlanner.LastPlan != null ? string.Join(" ", Enum.GetValues(typeof(Doctrine)).Cast<Doctrine>().Where(d => Competence.Knows(AssaultPlanner.LastPlan, d))) : "",
                ["trapRatio"] = AssaultPlanner.LastPlan != null ? Math.Round(Competence.TrapRatio(AssaultPlanner.LastPlan), 3) : -1,
                ["trapsAtStart"] = trapsAtStart,
                ["trapsLeft"] = TrapsLeft(),
                ["trapSprings"] = Competence.TrapSprings,
                ["leaderSet"] = leaderNote,
                ["gasHeld"] = Launchers.GasHeld,
                ["funnelDoorShots"] = Launchers.FunnelDoorShots,
                ["ammoSwitches"] = Launchers.AmmoSwitches,
                ["gasRoundsSwapped"] = Launchers.GasRoundsSwapped,
                ["shieldSidearmSwaps"] = LoadoutFix.SidearmSwaps,
                ["shieldsStowed"] = LoadoutFix.ShieldsStowed,
                ["gasCastsBlocked"] = Patch_NoGasCast.Blocked,
                ["toxPacksHeld"] = Patch_ToxPackIndoorsOnly.Held,
                ["siegeGuards"] = SiegeGuards.Guards,
                ["siegeGuardMoves"] = SiegeGuards.PlacementJobs,
                ["siegeGuardRotations"] = SiegeGuards.Rotations,
                ["siegeGuardShots"] = SiegeGuards.Shots,
                ["siegeDirectFirePlaced"] = Patch_DirectFireArtySpot.Placed,
                ["siegeDirectFireNoSpot"] = Patch_DirectFireArtySpot.NoSpot,
                ["siegeCampWithSight"] = SiegeGuards.SpotsWithSight,
                ["siegeCampBlind"] = SiegeGuards.SpotsBlind,
                ["siegeReach"] = SiegeGuards.LastReach,
                ["siegeCampDist"] = SiegeGuards.LastCampDist,
                ["siegeMarks"] = SiegeGuards.Marks,
                ["cornerPosts"] = CornerFire.Posts,
                ["siegeGunStructurePicks"] = Patch_SiegeGunStructureTarget.Picks,
                ["siegeGunAnimalPicks"] = Patch_SiegeGunStructureTarget.AnimalPicks,
                ["siegeShotChecksFailed"] = Patch_SiegeGunStructureTarget.ShotChecksFailed,
                ["siegeGunTargetSearches"] = Patch_SiegeGunStructureTarget.Asked,
                ["siegeGunsBuilt"] = map != null && raidFaction != null ? map.listerBuildings.allBuildingsNonColonist.Count(b => b.Faction == raidFaction && b is Building_Turret) : 0,
                ["siegeGunsList"] = map != null && raidFaction != null ? string.Join(",", map.listerBuildings.allBuildingsNonColonist.Where(b => b.Faction == raidFaction && b is Building_Turret).Select(b => b.def.defName)) : "",
                ["cornerShots"] = CornerFire.Shots,
                ["breachWaveHolds"] = BreachWaves.Holds,
                ["breachGapHolds"] = CornerFire.GapHolds,
                ["siegeSpotterMoves"] = SiegeGuards.SpotterMoves,
                ["contactSectors"] = firstContactBySector.Count,
                ["contactSpreadTicks"] = firstContactBySector.Count > 1 ? firstContactBySector.Values.Max() - firstContactBySector.Values.Min() : 0,
                ["firstContactBySector"] = firstContactBySector.ToDictionary(kv => (kv.Key * 60) + "deg", kv => kv.Value),
                ["wallAttackTicks"] = wallAttackTicks,
                ["raidersLostBeforeHHour"] = raidersLostBeforeHHour,
                ["breachKit"] = TacticalAIMod.Settings.breachKit,
                ["ticksToFirstBreach"] = firstBreachTick,
                ["chargesGiven"] = BreachKit.ChargesGiven,
                ["chargesPlanted"] = BreachKit.ChargesPlanted,
                ["thrownGiven"] = BreachKit.ThrownGiven,
                ["miningToolsGiven"] = BreachKit.MiningToolsGiven,
                ["miningChargesGiven"] = BreachKit.MiningChargesGiven,
                ["fragsGiven"] = Grenades.FragsGiven,
                ["smokesGiven"] = Grenades.SmokesGiven,
                ["fragOrders"] = Grenades.FragOrders,
                ["opportunisticFrags"] = Grenades.OpportunisticFrags,
                ["doorThrows"] = Grenades.DoorThrows,
                ["doorBreaches"] = AssaultPlanner.LastPlan?.breaches.Count(b => b.door) ?? 0,
                ["smokeOrders"] = Grenades.SmokeOrders,
                ["throwsTotal"] = throwsSeen.Count,
                ["toolsGiven"] = BreachKit.ToolsGiven,
                ["smokeDeployed"] = BreachKit.SmokeDeployed,
                ["defenderGearMode"] = cfg.defenderGear,
                ["defenderSizing"] = cfg.defenderSizing,
                ["defenderTier"] = cfg.defenderTier,
                ["turretsPlaced"] = turretsPlaced,
                ["defenderStart"] = cfg.defenderStart,
                ["alertTick"] = alertTick,
                ["raidEdge"] = entryEdge,
                ["outworks"] = outworks,
                ["batteryTopUps"] = batteryTopUps,
                ["generators"] = labGenerators.Count,
                ["generatorOutputW"] = Math.Round(GeneratorOutput()),
                ["power"] = RoomPower(cfg) ? "room" : "local",
                ["conduits"] = conduitsPlaced,
                ["powerCutJobs"] = AntiTurret.CutJobs,
                ["powerCuts"] = AntiTurret.Cuts,
                ["turretsDepowered"] = AntiTurret.Depowered,
                ["explosiveTurretJobs"] = AntiTurret.ExplosiveJobs,
                ["antiTurretHolds"] = AntiTurret.Holds,
                ["turretGrenadeOrders"] = AntiTurret.GrenadeOrders,
                ["turretSmokeOrders"] = AntiTurret.SmokeOrders,
                ["turretBurnOrders"] = AntiTurret.BurnOrders,
                ["breacherSmokesGiven"] = Grenades.BreacherSmokesGiven,
                ["empGiven"] = AntiTurret.EmpGiven,
                ["turretEmpOrders"] = AntiTurret.EmpOrders,
                ["turretEmpCloseIns"] = AntiTurret.EmpCloseIns,
                ["turretRushJobs"] = AntiTurret.RushJobs,
                ["turretShootLineJobs"] = AntiTurret.ShootLineJobs,
                ["turretStunsSeen"] = AntiTurret.StunsSeen,
                ["turretSmokeCloseIns"] = AntiTurret.SmokeCloseIns,
                ["launcherMen"] = AntiTurret.LauncherMen,
                ["launcherRoundsGiven"] = AntiTurret.LauncherRoundsGiven,
                ["launcherSwitches"] = AntiTurret.LauncherSwitches,
                ["launcherShots"] = AntiTurret.LauncherShots,
                ["turretBlindSeconds"] = AntiTurret.BlindSeconds,
                ["turretStunSeconds"] = AntiTurret.StunSeconds,
                ["smokeCellsMax"] = AntiTurret.MaxSmokeCells,
                ["smokeNearestTurret"] = AntiTurret.MinSmokeTurretDist,
                ["carriedAtEnd"] = CarriedAtEnd(),
                ["empThrowJobs"] = AntiTurret.EmpThrowJobs,
                ["empOrdersDropped"] = AntiTurret.EmpOrdersDropped,
                ["lineDamage"] = AntiTurret.LineDamage(),
                ["turretSmokeScreens"] = AntiTurret.SmokeScreens,
                ["turretSmokeMiss"] = "noTarget " + AntiTurret.SmokeNoTarget + ", noPos " + AntiTurret.SmokeNoPos + "; burn noTarget " + AntiTurret.BurnNoTarget + ", noPos " + AntiTurret.BurnNoPos,
                ["peripheryJobs"] = JobGiver_HSKTAI_Periphery.Jobs,
                ["peripheryMembers"] = JobGiver_HSKTAI_Periphery.Members,
                ["hopeless"] = AssaultPlanner.LastPlan?.hopeless ?? false,
                ["turretCrewOrders"] = AntiTurret.CrewOrders,
                ["turretBreacherShots"] = AntiTurret.BreacherShots,
                ["outworksSeen"] = Outworks.Seen,
                ["outworkJobs"] = Outworks.Jobs,
                ["outworkHolds"] = Outworks.Holds,
                ["outworksSilenced"] = Outworks.Silenced,
                ["turretsReady"] = TurretsReady(),
                ["turretStates"] = TurretStates(),
                ["empProbe"] = EmpProbe(),
                ["turretDef"] = turretDefUsed,
                ["standoffCommits"] = AssaultPlanner.StandoffCommits,
                ["standoffReassessed"] = AssaultPlanner.StandoffReassessed,
                ["momentumGained"] = Momentum.Gained,
                ["momentumLost"] = Momentum.Lost,
                ["pressOnTicks"] = Momentum.PressOnTicks,
                ["escalations"] = Momentum.Escalations,
                ["siegeAssaults"] = Momentum.SiegeAssaults,
                ["pressOnWhy"] = Momentum.LastWhy,
                ["pressOnLostWhy"] = Momentum.LastLost,
                ["pressOnHeldExits"] = Momentum.HeldExits,
                ["opportunityJobs"] = Momentum.OpportunityJobs,
                ["captureJobs"] = Momentum.CaptureJobs,
                ["doorJobs"] = Momentum.DoorJobs,
                ["pressOnChases"] = Momentum.Chases,
                ["pressOnHotWays"] = Momentum.HotWays,
                ["defendersCollapsed"] = labCollapsed,
                ["defenderMode"] = cfg.defenderMode,
                ["fieldFightStarts"] = FieldFight.Starts,
                ["adaptations"] = AssaultPlanner.Adaptations,
                ["planReentryBlocked"] = AssaultPlanner.ReentryBlocked,
                ["defenceBroken"] = AssaultPlanner.DefenceBroken,
                ["fieldFightJobs"] = FieldFight.Jobs,
                ["fieldFlanks"] = FieldFight.Flanks,
                ["fieldCharges"] = FieldFight.Charges,
                ["lobs"] = IndirectFire.Lobs,
                ["launchersHeldOut"] = AssaultPlanner.LaunchersHeldOut,
                ["breachShotsFromCover"] = AssaultPlanner.BreachShotsFromCover,
                ["coverSpots"] = AssaultPlanner.CoverSpots,
                ["coveredSpots"] = AssaultPlanner.CoveredSpots,
                ["fieldToCover"] = FieldFight.ToCover,
                ["cswTeams"] = CrewWeapons.Teams,
                ["cswFaced"] = CrewWeapons.Faced,
                ["cswCrewBehind"] = CrewWeapons.CrewBehind,
                ["cswCoverPosts"] = JobGiver_HSKTAI_CSW.CoverPosts,
                ["cswDeployed"] = CrewWeapons.Deployed,
                ["cswAbandoned"] = CrewWeapons.Abandoned,
                ["cswPackedUp"] = CrewWeapons.PackedUp,
                ["cswWrecked"] = CrewWeapons.Wrecked,
                ["coverCarryCovers"] = CoverCarry.Covers,
                ["coverCarryShots"] = CoverCarry.Shots,
                ["coverCarryMoves"] = CoverCarry.Moves,
                ["siegeCaravans"] = SiegeCaravan.Deliveries,
                ["siegeCaravanAnimals"] = SiegeCaravan.Animals,
                ["siegeCaravanUnloads"] = SiegeCaravan.Unloaded,
                ["cswWaits"] = CrewWeapons.Waits,
                ["cswGuns"] = CrewWeapons.Seen,
                ["cswPlan"] = AssaultPlanner.LastPlan != null ? string.Join("; ", AssaultPlanner.LastPlan.csw.Select(t => t.Describe())) : "",
                ["lobReloads"] = IndirectFire.Reloads,
                ["lobNoTarget"] = IndirectFire.NoTarget,
                ["defenderMoves"] = LabDefenders.Moves + LabDefenders.SallyMoves + LabDefenders.DoorMoves + LabDefenders.LoneMoves,
                ["sallyMoves"] = LabDefenders.SallyMoves,
                ["doorMoves"] = LabDefenders.DoorMoves,
                ["loneMoves"] = LabDefenders.LoneMoves,
                ["gapsManned"] = LabDefenders.GapsManned,
                ["breachMeansStripped"] = LabDefenders.Stripped,
                ["defenderSuppressedTicks"] = defenderSuppressedTicks,
                ["defenderHunkerTicks"] = defenderHunkerTicks,
                ["supportBursts"] = HSKTAI_Stats.SupportBursts,
                ["withdrawStartTick"] = withdrawStartTick,
                ["arsonSites"] = Arson.SitesPlanned,
                ["igniteJobs"] = Arson.IgniteJobs,
                ["flammablesAtStart"] = flammablesAtStart,
                ["flammablesLost"] = map != null ? flammablesAtStart - CountFlammables() : 0,
                ["lostAfterWithdraw"] = lostAfterWithdraw,
                ["withdrawalsPlanned"] = Withdrawal.Started,
                ["lordTransitions"] = string.Join(" ; ", Patch_LabTransitions.Log),
                ["downedCarryJobs"] = Withdrawal.DownedCarried,
                ["pinnedAtHHour"] = AssaultPlanner.LastPlan != null ? Math.Round(AssaultPlanner.LastPlan.pinnedAtHHour, 2) : -1,
                ["overwatchers"] = AssaultPlanner.LastPlan?.overwatchOf.Count ?? 0,
                ["raiderCasts"] = FireDoctrine.RaiderCasts,
                ["defenderCasts"] = FireDoctrine.DefenderCasts,
                ["raiderHits"] = Patch_LabHitCounter.RaiderHits,
                ["defenderHits"] = Patch_LabHitCounter.DefenderHits,
                ["raiderHitsPerCast"] = FireDoctrine.RaiderCasts > 0 ? Math.Round((double)Patch_LabHitCounter.RaiderHits / FireDoctrine.RaiderCasts, 3) : 0,
                ["defenderHitsPerCast"] = FireDoctrine.DefenderCasts > 0 ? Math.Round((double)Patch_LabHitCounter.DefenderHits / FireDoctrine.DefenderCasts, 3) : 0,
                ["fireAimed"] = FireDoctrine.Count(k => k.Contains(":aimed")),
                ["fireSnap"] = FireDoctrine.Count(k => k.Contains(":snap")),
                ["fireSuppress"] = FireDoctrine.Count(k => k.Contains(":suppress")),
                ["fireSingle"] = FireDoctrine.Count(k => k.EndsWith("/single")),
                ["fireBurst"] = FireDoctrine.Count(k => k.EndsWith("/burst")),
                ["fireAuto"] = FireDoctrine.Count(k => k.EndsWith("/auto")),
                ["fireDecisions"] = string.Join(" ", FireDoctrine.Decisions.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + "=" + kv.Value)),
                ["fireSkipped"] = string.Join(" ", FireDoctrine.Skipped.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + "=" + kv.Value)),
                ["funnelsSeen"] = Funnels.Seen,
                ["plunderLootJobs"] = Plunder.LootJobs,
                ["plunderLootValue"] = Math.Round(Plunder.LootValue),
                ["plunderKillJobs"] = Plunder.KillJobs,
                ["plunderBurnJobs"] = Plunder.BurnJobs,
                ["plunderWreckJobs"] = Plunder.WreckJobs,
                ["plunderWithdrawals"] = Plunder.Withdrawals,
                ["plunderPrepJobs"] = Plunder.PrepJobs,
                ["livestockAtStart"] = livestock.Count,
                ["livestockLost"] = livestock.Count(a => a.Dead || a.Downed || !a.Spawned),
                ["colonyBuildingsLost"] = map != null ? colonyBuildingsAtStart - CountColonyBuildings() : 0,
                ["funnelHoldJobs"] = Funnels.HoldJobs,
                ["funnelSmokes"] = Funnels.Smokes,
                ["shieldBearers"] = ShieldWall.Bearers,
                ["shieldFollowers"] = ShieldWall.Followers,
                ["shieldLeadJobs"] = ShieldWall.LeadJobs,
                ["shieldFollowJobs"] = ShieldWall.FollowJobs,
                ["shieldFollowShots"] = ShieldWall.FollowShots,
                ["shieldFragsGiven"] = Grenades.ShieldFragsGiven,
                ["shieldThrows"] = Grenades.ShieldThrows,
                ["shieldRearguardJobs"] = JobGiver_HSKTAI_Withdraw.RearguardJobs,
                ["shieldEscortJobs"] = JobGiver_HSKTAI_Shield.EscortJobs,
                ["proneEvents"] = Posture.ProneEvents,
                ["crossingMode"] = AssaultPlanner.LastPlan?.crossing.ToString() ?? "",
                ["openCells"] = AssaultPlanner.LastPlan?.openCells ?? 0,
                ["crossMass"] = Crossing.Mass,
                ["fireAndMovementShots"] = JobGiver_HSKTAI_Approach.FireAndMovementShots,
                ["axisStaggerTicks"] = AssaultPlanner.LastPlan != null && AssaultPlanner.LastPlan.axisGoTick.Count > 0 ? AssaultPlanner.LastPlan.axisGoTick.Values.Max() - AssaultPlanner.LastPlan.axisGoTick.Values.Min() : 0,
                ["crossSmoke"] = Crossing.Smoke,
                ["crossAttrition"] = Crossing.Attrition,
                ["crossAttritionGo"] = Crossing.AttritionGo,
                ["crossBound"] = Crossing.Bounds,
                ["memoryAfter"] = raidFaction != null ? (FactionMemory.Read(raidFaction)?.Describe() ?? "") : "",
                ["memoryOutcome"] = AssaultPlanner.LastPlan?.memoryOutcome ?? "",
                ["memoryThreat"] = AssaultPlanner.LastPlan?.memoryThreat ?? "",
                ["memoryAdaptations"] = AssaultPlanner.LastPlan != null ? string.Join(", ", AssaultPlanner.LastPlan.memoryAdaptations) : "",
                ["memoryDownedBy"] = AssaultPlanner.LastPlan != null ? string.Join(",", AssaultPlanner.LastPlan.downedBy.Values.GroupBy(v => v).Select(g => g.Key + "=" + g.Count())) : "",
                ["memoryApproachChanges"] = FactionMemory.ApproachChanges,
                ["shieldBreachLeads"] = JobGiver_HSKTAI_Shield.BreachLeads,
                ["shieldBlastWaits"] = JobGiver_HSKTAI_Shield.BlastWaits,
                ["memoryWeaponSwaps"] = FactionMemory.WeaponSwaps,
                ["memoryAmmoSwaps"] = FactionMemory.AmmoSwaps,
                ["memoryGrenadeSwaps"] = FactionMemory.GrenadeSwaps,
                ["memorySwapDebug"] = FactionMemory.SwapDebug,
                ["unarmedRearmed"] = JobGiver_HSKTAI_Unarmed.Rearmed,
                ["unarmedKept"] = JobGiver_HSKTAI_Unarmed.Kept,
                ["unarmedReserveMoves"] = JobGiver_HSKTAI_Unarmed.ReserveMoves,
                ["nolbRescuesBlocked"] = Patch_NOLBNoRescueIntoFire.Blocked,
                ["nolbRescuesCovered"] = Patch_NOLBNoRescueIntoFire.Covered,
                ["contacts"] = Contact.Contacts,
                ["contactReactions"] = Contact.Reactions,
                ["contactRescuesAborted"] = Contact.RescuesAborted,
                ["raidIntent"] = AssaultPlanner.LastPlan != null ? AssaultPlanner.LastPlan.intent.ToString() : "",
                ["intentCaptives"] = RaidIntel.Captives,
                ["intentKidnapJobs"] = RaidIntel.KidnapJobs,
                ["intentPunitiveExits"] = RaidIntel.PunitiveExits,
                ["intentPunitiveTransitionsRemoved"] = RaidIntel.PunitiveTransitionsRemoved,
                ["intentSlavingTransitionsRemoved"] = RaidIntel.SlavingTransitionsRemoved,
                ["kidnapNoExit"] = RaidIntel.KidnapNoExit,
                ["kidnapNoVictim"] = RaidIntel.KidnapNoVictim,
                ["kidnapInFire"] = RaidIntel.KidnapInFire,
                ["raidsEscalated"] = RaidIntel.Escalated,
                ["raidLetterLine"] = RaidIntel.LastLetterLine,
                ["informants"] = RaidIntel.Informants,
                ["arrivalQuietSides"] = RaidArrival.QuietSides,
                ["arrivalDropPods"] = RaidArrival.DropPods,
                ["arrivalWhy"] = RaidArrival.LastWhy,
                ["opHammers"] = Operations.Hammers,
                ["opHammerSplits"] = Operations.HammerSplits,
                ["opHammerHolds"] = Operations.HammerHolds,
                ["opVanguards"] = Operations.Vanguards,
                ["opVanguardReleases"] = Operations.VanguardReleases,
                ["opWhy"] = Operations.LastWhy,
                ["plannerPodWaits"] = AssaultPlanner.PodWaits,
                ["satisfiedHeldTicks"] = SatisfiedHold.HeldTicks,
                ["satisfiedReleases"] = SatisfiedHold.Releases,
                ["satisfiedRelease"] = SatisfiedHold.LastRelease,
                ["crossCovered"] = Crossing.Covered,
                ["crossChecks"] = Crossing.Checks,
                ["crossIdleAttrition"] = Crossing.IdleAttrition,
                ["crossNoApproach"] = Crossing.NoApproach,
                ["crossReangled"] = Crossing.Reangled,
                ["grenadeLobs"] = Grenades.Lobs,
                ["evades"] = Evasion.Evades,
                ["advances"] = JobGiver_HSKTAI_Advance.Advances,
                ["positionFloods"] = PositionFinder.Floods,
                ["retreats"] = Micro.Retreats,
                ["meleeIntercepts"] = Micro.Intercepts,
                ["meleeSideApproaches"] = Micro.SideApproaches,
                ["kites"] = Micro.Kites,
                ["rangeBackSteps"] = RangeBand.BackSteps,
                ["raidGoal"] = AssaultPlanner.LastPlan != null ? AssaultPlanner.LastPlan.goal.ToString() : "",
                ["raidGoalWhy"] = AssaultPlanner.LastPlan?.goalWhy ?? "",
                ["goalLeaveWhy"] = RaidGoals.LastLeaveWhy,
                ["goalJobs"] = RaidGoals.GoalJobs,
                ["ambushes"] = RaidGoals.Ambushes,
                ["scoutObserved"] = AssaultPlanner.LastPlan?.observedTicks ?? 0,
                ["scoutPostsWithSight"] = AssaultPlanner.LastPlan?.scoutPostsWithSight ?? 0,
                ["breachGearCarriers"] = BreachKit.GearCarriers,
                ["breachGear"] = AssaultPlanner.LastPlan?.breachGear ?? "",
                ["animalsKilledJobs"] = Plunder.KillJobs,
                ["burnJobs"] = Plunder.BurnJobs,
                ["rangeCloseIns"] = RangeBand.CloseIns,
                ["meleeCharges"] = RangeBand.MeleeCharges,
                ["rangeBands"] = string.Join(" ", RangeBand.Seen.Select(kv => kv.Key + "=" + kv.Value)),
                ["raidingPartyMembers"] = JobGiver_HSKTAI_RaidingParty.Members,
                ["raidingPartyJobs"] = JobGiver_HSKTAI_RaidingParty.Jobs,
                ["ducks"] = Evasion.Ducks,
                ["crossFlanks"] = Crossing.Flanks,
                ["medicCarries"] = JobGiver_HSKTAI_Medic.Carries,
                ["medicTends"] = JobGiver_HSKTAI_Medic.Tends,
                ["medicSmokes"] = JobGiver_HSKTAI_Medic.Smokes,
                ["assaultFireShots"] = JobGiver_HSKTAI_AssaultFire.Shots,
                ["assaultFireExposed"] = JobGiver_HSKTAI_AssaultFire.ExposedShots,
                ["crossFlankGo"] = Crossing.FlankGo,
                ["crossBreachFallback"] = Crossing.BreachFallback,
                ["ammoWithdrawals"] = Withdrawal.AmmoWithdrawals,
                ["cappedBursts"] = FireDoctrine.CappedBursts,
                ["screenSmokes"] = Grenades.ScreenSmokes,
                ["suppressionEvents"] = Patch_RealSuppression.Applied,
                ["suppByClass"] = string.Join(" ", Patch_RealSuppression.ByClass.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + "=" + Math.Round(kv.Value))),
                ["gasMasksGiven"] = GasRaid.MasksGiven,
                ["gasToxGiven"] = GasRaid.ToxGiven,
                ["gasFireGiven"] = GasRaid.FireGiven,
                ["gasThrows"] = GasRaid.GasThrows,
                ["gasKit"] = GasRaid.KitGiven,
                ["gasHeld"] = Launchers.GasHeld,
                ["gasFireThrows"] = GasRaid.FireThrows,
                ["raiderProneTicks"] = raiderProneTicks,
                ["raiderSuppressedTicks"] = raiderSuppressedTicks,
                ["raiderHunkerTicks"] = raiderHunkerTicks,
                ["raiderShots"] = LabShots.HostileShots,
                ["approachSnapShots"] = JobGiver_HSKTAI_Approach.ApproachSnapShots,
                ["colonyShots"] = LabShots.PlayerShots,
                ["shieldHpLost"] = raiders.Sum(r => r.apparel?.WornApparel.Where(a => ShieldWall.IsBodyShield(a.def)).Sum(a => a.MaxHitPoints - a.HitPoints) ?? 0),
                ["raidersWithShield"] = raiders.Count(ShieldWall.HasBodyShield),
                ["defendersWithShield"] = defenders.Count(d => d.apparel?.WornApparel.Any(a => a.GetType().Name == "Apparel_Shield") ?? false),
                ["attackerScore"] = Math.Round(attackerScore, 1),
                ["defenderScore"] = Math.Round(defenderScore, 1),
                ["attackerGearValue"] = Math.Round(attackerGear),
                ["defenderGearValue"] = Math.Round(defenderGear),
                ["firesStarted"] = BreachKit.FiresStarted,
                ["forceRatioCheck"] = cfg.forceRatioCheck,
                ["breachToolsGiven"] = BreachKit.ToolsGiven,
                ["breachImpassableLines"] = AssaultPlanner.ImpassableLines,
                ["uiPhases"] = UiPhaseNote,
                ["timeSlowerOff"] = slowerField != null && !cfg.showcase,
                ["patchesApplied"] = TacticalAIMod.AppliedPatches,
                ["patched"] = TacticalAIMod.Patched,
                ["competenceSystem"] = Competence.Enabled,
                ["patchesSkipped"] = string.Join(" ", TacticalAIMod.SkippedPatches),
                ["patchesFailed"] = string.Join(" ", TacticalAIMod.FailedPatches),
                ["breachPlansWalk"] = BreachPlanner.DecisionsWalk,
                ["breachPlansBreach"] = BreachPlanner.DecisionsBreach,
                ["lastBreachPlan"] = BreachPlanner.DecisionsWalk + BreachPlanner.DecisionsBreach > 0 ? BreachPlanner.LastDecision.ToString() : "",
                ["notes"] = notes.Trim(),
                ["casualties"] = casualties,
                ["raiderStates"] = RaiderStates(),
                ["timeline"] = timeline
            };
            foreach (var kv in LabMortarAim.Result()) r[kv.Key] = kv.Value;   // enemy mortar scatter, broken down
            try
            {
                Directory.CreateDirectory(cfg.outDir);
                string path = Path.Combine(cfg.outDir, cfg.runId + ".json");
#if RW16
                File.WriteAllText(path, LabJson.Write(r));
#else
                File.WriteAllText(path, JsonSerializer.Serialize(r, new JsonSerializerOptions { WriteIndented = true }));
#endif
                TaiLog.Lab("AI Lab result written: " + path + " outcome=" + outcome);
            }
            catch (Exception e)
            {
                TaiLog.Error("AI Lab could not write results: " + e.Message);
            }
        }
    }
}

namespace HSKTacticalAI
{
    /// <summary>Lab only: every toil change of a hostile lord (from, to, the transition's triggers) - why a raid left.</summary>
    /// <summary>
    /// Lab determinism (config tickSeed): reseed the game's random generator at the start of every tick from the run's seed
    /// and the tick. Draw and UI code also draw from Rand between ticks, so without this the dice of the simulation
    /// depend on the frame rate; with it, a tick rolls the same dice whenever its inputs are the same.
    /// </summary>
    /// <summary>A Lab batch: on the main menu with a run pending, start its quicktest game (as the dev "Quick test" button).</summary>
    [HarmonyPatch(typeof(Root_Entry), nameof(Root_Entry.Start))]
    public static class Patch_LabBatchNext
    {
        public static void Postfix()
        {
            if (!AILab.Active || !AILab.PendingNewGame) return;
            AILab.PendingNewGame = false;
            LongEventHandler.QueueLongEvent(delegate
            {
                Root_Play.SetupForQuickTestPlay();
                PageUtility.InitGameStart();
            }, "GeneratingMap", true, GameAndMapInitExceptionHandlers.ErrorWhileGeneratingMap);
        }
    }

    [HarmonyPatch(typeof(TickManager), nameof(TickManager.DoSingleTick))]
    public static class Patch_LabTickSeed
    {
        public static int Reseeds;
        public static void Prefix()
        {
            var cfg = AILab.Config;
            if (cfg == null || !cfg.tickSeed || Find.TickManager == null) return;
            Rand.Seed = Gen.HashCombineInt(cfg.seed * 92821 + 11, Find.TickManager.TicksGame);
            Reseeds++;
        }
    }

    [HarmonyPatch(typeof(Transition), nameof(Transition.Execute))]
    public static class Patch_LabTransitions
    {
        public static readonly List<string> Log = new List<string>();
        public static string Last;

        public static void Prefix(Transition __instance, Lord lord)
        {
            if (!AILab.Active || lord?.faction == null || !lord.faction.HostileTo(Faction.OfPlayer) || __instance?.target == null) return;
            string from = lord.CurLordToil?.GetType().Name.Replace("LordToil_", "") ?? "none";
            string to = __instance.target.GetType().Name.Replace("LordToil_", "");
            if (from == to) return;
            string why = string.Join("|", __instance.triggers.Select(tr => tr.GetType().Name.Replace("Trigger_", "")));
            Last = to + " via " + why;
            if (Log.Count < 40) Log.Add(Find.TickManager.TicksGame + ": " + from + " -> " + Last);
        }
    }

    /// <summary>Lab only: effective ranged hits (damage dealt, so shield / armour stops don't count) by side.</summary>
    [HarmonyPatch(typeof(Pawn_HealthTracker), nameof(Pawn_HealthTracker.PostApplyDamage))]
    public static class Patch_LabHitCounter
    {
        public static int RaiderHits, DefenderHits;

        public static void Postfix(Pawn ___pawn, DamageInfo dinfo, float totalDamageDealt)
        {
            if (!AILab.Active || ___pawn == null || totalDamageDealt <= 0f) return;
            bool ranged = (dinfo.Weapon != null && dinfo.Weapon.IsRangedWeapon) || (dinfo.Def != null && dinfo.Def.isRanged);
            if (!ranged) return;
            Faction victim = ___pawn.Faction, by = dinfo.Instigator?.Faction;
            if (victim == null || by == null) return;
            if (victim == Faction.OfPlayer && by.HostileTo(Faction.OfPlayer)) RaiderHits++;
            else if (by == Faction.OfPlayer && victim.HostileTo(Faction.OfPlayer)) DefenderHits++;
        }
    }
}
