using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;

namespace HSKTacticalAI
{
    /// <summary>
    /// The mod settings window (0.4.0, after HSK dev feedback): sections with headers and dividing lines; one fixed-height row
    /// per setting, label on the left and control on the right; options that depend on another stay in place, greyed out,
    /// with the reason on hover; numbers as an input field next to a slider; a marker on values changed from the default and a
    /// reset per section (with confirmation); a search box. Labels and tooltips are Keyed (Languages/*/Keyed): label key
    /// HSKTAI_S_&lt;field&gt;, tooltip HSKTAI_S_&lt;field&gt;_Tip.
    /// </summary>
    public static class SettingsWindow
    {
        private enum Kind { Check, Slider }

        private class Row
        {
            public string field;
            public Kind kind;
            public float min, max;
            public float scale = 1f;          // shown value = stored value / scale (ticks shown as seconds: 60)
            public string unit = "";          // "%", " s", "Â°", " ms"
            public int decimals;
            public string[] needs = new string[0];   // bool settings that must be on
            public FieldInfo fi;
        }

        private class Section
        {
            public string key;
            public readonly List<Row> rows = new List<Row>();
        }

        private const float RowH = 30f, HeaderH = 36f, ControlW = 300f, FieldW = 72f;
        private static readonly List<Section> sections = Build();
        private static readonly TacticalAISettings defaults = new TacticalAISettings();
        private static readonly Dictionary<string, string> buffers = new Dictionary<string, string>();
        private static Vector2 scroll;
        private static string search = "";
        private static float lastHeight = 2000f;

        // ---------------- the table ----------------

        private static List<Section> Build()
        {
            var list = new List<Section>();
            Section cur = null;
            void Sec(string key) { cur = new Section { key = key }; list.Add(cur); }
            void Check(string f, params string[] needs) => cur.rows.Add(new Row { field = f, kind = Kind.Check, needs = needs });
            void Num(string f, float min, float max, int dec, string unit, float scale, params string[] needs) =>
                cur.rows.Add(new Row { field = f, kind = Kind.Slider, min = min, max = max, decimals = dec, unit = unit, scale = scale, needs = needs });

            Sec("General");
            Check("enabled");
            Check("tacticalCompetence");
            Num("competenceIntelWeight", 0f, 100f, 0, "%", 0.01f, "tacticalCompetence");
            Check("competenceTechFloor", "tacticalCompetence");
            Check("competenceLossOfCommand", "tacticalCompetence");
            Check("competenceReadout", "tacticalCompetence");
            Check("hskItemsOnly");
            Check("equipRaiders");
            Check("breachGear", "assaultPlanner");

            Sec("ThreatMap");
            Check("enableThreatMap");
            Check("showThreatOverlay", "enableThreatMap");
            Num("budgetMsPerTick", 0.2f, 4f, 1, " ms", 1f, "enableThreatMap");
            Num("cycleTicksCombat", 30f, 600f, 0, "", 1f, "enableThreatMap");
            Num("cycleTicksPeace", 120f, 5000f, 0, "", 1f, "enableThreatMap");
            Num("weightDrafted", 0f, 3f, 2, "", 1f, "enableThreatMap");
            Num("weightUndrafted", 0f, 3f, 2, "", 1f, "enableThreatMap");
            Num("weightTurret", 0f, 3f, 2, "", 1f, "enableThreatMap");

            Sec("Planning");
            Check("assaultPlanner");
            Num("maxAxes", 1f, 4f, 0, "", 1f, "assaultPlanner");
            Num("minAxisSeparation", 30f, 150f, 0, "Â°", 1f, "assaultPlanner");
            Num("syncTimeoutTicks", 10f, 200f, 0, " s", 60f, "assaultPlanner");
            Num("routeCostPerFire", 0f, 2000f, 0, "", 1f, "assaultPlanner");
            Check("syncedAssault", "assaultPlanner");
            Check("forceRatioCheck", "assaultPlanner");
            Check("avoidFunnels", "assaultPlanner");
            Check("openCrossing", "assaultPlanner");
            Check("flanking", "assaultPlanner");
            Check("focusFire", "assaultPlanner");
            Check("raidingParty", "assaultPlanner");
            Check("plunder", "assaultPlanner");
            Check("satisfiedHold", "assaultPlanner");
            Check("funnelCaution", "assaultPlanner");
            Check("plannedWithdrawal", "assaultPlanner");

            Sec("Breaching");
            Check("smartBreaching");
            Num("exposureCost", 0f, 300f, 0, "", 1f, "smartBreaching");
            Num("wallPenalty", 0f, 2000f, 0, "", 1f, "smartBreaching");
            Num("wallHpPenalty", 0f, 2f, 2, "", 1f, "smartBreaching");
            Num("naturalWallExtraCost", 20f, 5000f, 0, "", 1f, "smartBreaching");
            Num("stagingDistance", 6f, 25f, 0, "", 1f, "assaultPlanner");
            Num("breachConeDegrees", 20f, 85f, 0, "Â°", 1f, "assaultPlanner");
            Num("maxBreaches", 1f, 4f, 0, "", 1f, "assaultPlanner");
            Check("smokeOnBreach", "assaultPlanner");
            Check("cornerFire", "assaultPlanner");
            Check("fireBreaching", "assaultPlanner");
            Check("tunnelling", "assaultPlanner");
            Check("doorBreach", "assaultPlanner");
            Check("breachKit", "assaultPlanner", "equipRaiders");
            Num("chargesPerSpecialist", 1f, 5f, 0, "", 1f, "assaultPlanner", "equipRaiders", "breachKit");
            Check("grenadeKit", "assaultPlanner", "equipRaiders");
            Check("gasRaids", "assaultPlanner");
            Check("gasAmmoSwap", "assaultPlanner");
            Check("indirectFire", "assaultPlanner");
            Check("lobOverWalls", "assaultPlanner");
            Check("launchersStayOut", "assaultPlanner");
            Check("arson", "assaultPlanner");

            Sec("Combat");
            Check("keepRange", "assaultPlanner");
            Check("fieldFight", "assaultPlanner");
            Check("combatMicro", "assaultPlanner");
            Check("evasion", "assaultPlanner");
            Check("medics", "assaultPlanner");
            Check("coverCarry", "assaultPlanner");
            Check("contactReaction", "assaultPlanner");
            Check("crewWeapons", "assaultPlanner");
            Check("shieldTactics", "assaultPlanner");
            Check("fireDoctrine", "assaultPlanner");
            Check("realSuppression");
            Check("posture");
            Check("proneVisual", "posture");
            Check("proneLabel", "posture");
            Num("proneSuppressionLevel", 1f, 10f, 1, "x", 1f, "posture");
            Check("artillerySpotting");
            Check("ambushes");
            Num("ambushScoutBase", 0f, 0.5f, 0, "%", 100f, "ambushes");
            Num("ambushPressTicks", 600f, 10000f, 0, " ticks", 1f, "ambushes");
            Check("checkpoints", "ambushes");
            Num("checkpointChance", 0f, 1f, 0, "%", 100f, "ambushes", "checkpoints");
            Num("checkpointToll", 0.2f, 3f, 1, "x", 1f, "ambushes", "checkpoints");
            Check("siteAmbushes", "ambushes");
            Check("revengeAmbushes", "ambushes");
            Num("revengeChanceScale", 0f, 2f, 1, "x", 1f, "ambushes", "revengeAmbushes");
            Check("approachSnapShots");
            Num("approachSnapTicks", 60f, 600f, 0, " ticks", 1f, "approachSnapShots");
            Check("runAndGunByRole");
            Check("nolbRescueFilter");

            Sec("Sieges");
            Check("siegeGuards");
            Check("siegePackAnimals");

            Sec("Memory");
            Check("raidMemory");
            Check("adaptiveLoadouts", "raidMemory");
            Check("prisonersReport", "raidMemory");
            Check("escalation", "raidMemory");
            Num("escalationSize", 0f, 100f, 0, "%", 0.01f, "raidMemory", "escalation");
            Check("arrivalChoice", "raidMemory");
            Check("raidLetters");
            Check("raidGoals", "assaultPlanner");
            Check("raidIntents", "assaultPlanner");
            Num("slavingShare", 0f, 1f, 2, "", 1f, "assaultPlanner", "raidIntents");
            Num("punitiveShare", 0f, 2f, 2, "", 1f, "assaultPlanner", "raidIntents");
            Check("operations", "assaultPlanner");
            Num("operationChance", 0f, 100f, 0, "%", 0.01f, "assaultPlanner", "operations");

            // 0.5.0: when a raid commits, and when it gives up. assaultOdds, standoffTicks and the scout / sabotage weights
            // moved here from "Raid planning" and "Memory".
            Sec("Commitment");
            Num("assaultOdds", 0.5f, 5f, 1, " : 1", 1f, "assaultPlanner", "forceRatioCheck");
            Num("commitRatioTolerance", 50f, 100f, 0, "%", 0.01f, "assaultPlanner", "forceRatioCheck");
            Num("hHourHysteresis", 30f, 100f, 0, "%", 0.01f, "assaultPlanner", "forceRatioCheck");
            Num("forceUndraftedWeight", 0f, 100f, 0, "%", 0.01f, "assaultPlanner", "forceRatioCheck");
            Num("forceUnarmedWeight", 0f, 100f, 0, "%", 0.01f, "assaultPlanner", "forceRatioCheck");
            Num("forceTurretFarWeight", 0f, 100f, 0, "%", 0.01f, "assaultPlanner", "forceRatioCheck");
            Num("forceTurretNearCells", 10f, 120f, 0, "", 1f, "assaultPlanner", "forceRatioCheck");
            Num("forceArmourK", 1f, 20f, 1, "", 1f, "assaultPlanner", "forceRatioCheck");
            Num("boundOdds", 0.5f, 3f, 1, " : 1", 1f, "assaultPlanner", "openCrossing");
            Num("standoffTicks", 20f, 1000f, 0, " s", 60f, "assaultPlanner");
            Num("standoffReassessTicks", 0f, 300f, 0, " s", 60f, "assaultPlanner");
            Num("standoffCommitRatio", 50f, 200f, 0, "%", 0.01f, "assaultPlanner");
            Num("funnelHoldTicks", 0f, 120f, 0, " s", 60f, "assaultPlanner", "funnelCaution");
            Check("latentFire", "enableThreatMap");
            Num("suppressionScale", 0.5f, 4f, 1, " x", 1f, "realSuppression");
            Num("raiderSuppressionScale", 0.5f, 4f, 1, " x", 1f, "realSuppression");
            Num("withdrawLossFraction", 20f, 100f, 0, "%", 0.01f, "assaultPlanner", "plannedWithdrawal");
            Num("withdrawLossFractionLeaderDown", 20f, 100f, 0, "%", 0.01f, "assaultPlanner", "plannedWithdrawal");
            Num("withdrawExchangeRatio", 0f, 2f, 2, "", 1f, "assaultPlanner", "plannedWithdrawal");
            Num("withdrawHardLoss", 30f, 100f, 0, "%", 0.01f, "assaultPlanner", "plannedWithdrawal");
            Check("ammoWithdraw", "assaultPlanner", "plannedWithdrawal");
            Num("ammoWithdrawShare", 10f, 100f, 0, "%", 0.01f, "assaultPlanner", "plannedWithdrawal", "ammoWithdraw");
            Num("ammoWithdrawMagFraction", 0.1f, 2f, 2, "", 1f, "assaultPlanner", "plannedWithdrawal", "ammoWithdraw");
            Num("ammoWithdrawNearObjective", 0f, 40f, 0, "", 1f, "assaultPlanner", "plannedWithdrawal", "ammoWithdraw");
            Num("plunderIdleWithdrawTicks", 10f, 600f, 0, " s", 60f, "assaultPlanner", "plunder");
            Check("lootOnlyWhenWinning", "assaultPlanner", "plunder");
            Num("plunderLooterLifetimeShare", 0f, 100f, 0, "%", 0.01f, "assaultPlanner", "plunder");
            Num("slavingCaptiveDivisor", 1f, 20f, 0, "", 1f, "assaultPlanner", "raidIntents");
            Num("slavingCaptiveWaitTicks", 10f, 300f, 0, " s", 60f, "assaultPlanner", "raidIntents");
            Num("scoutShare", 0f, 1f, 2, "", 1f, "assaultPlanner", "raidGoals");
            Num("sabotageShare", 0f, 1f, 2, "", 1f, "assaultPlanner", "raidGoals");
            Num("scoutMaxRaid", 0f, 30f, 0, "", 1f, "assaultPlanner", "raidGoals");
            Num("sabotageMaxRaid", 0f, 40f, 0, "", 1f, "assaultPlanner", "raidGoals");
            Num("goalWeakFactor", 1f, 3f, 1, " x", 1f, "assaultPlanner", "raidGoals");
            Num("goalUnknownFactor", 1f, 3f, 1, " x", 1f, "assaultPlanner", "raidGoals");
            Check("holdVanillaExits", "assaultPlanner");
            Check("satisfiedCreditAll", "assaultPlanner", "satisfiedHold");
            Num("memoryFailWeight", 0f, 1f, 2, "", 1f, "raidMemory");
            // targets of opportunity (Momentum): a raid that meets little or no resistance presses on
            Check("pressOn", "assaultPlanner");
            Num("pressOnDefendersDown", 10f, 100f, 0, "%", 0.01f, "assaultPlanner", "pressOn");
            Num("pressOnQuietTicks", 5f, 120f, 0, " s", 60f, "assaultPlanner", "pressOn");
            Num("pressOnBaseCells", 5f, 60f, 0, "", 1f, "assaultPlanner", "pressOn");
            Num("pressOnForceFactor", 0f, 5f, 1, " x", 1f, "assaultPlanner", "pressOn", "forceRatioCheck");
            Num("pressOnEscalateRatio", 50f, 200f, 0, "%", 0.01f, "assaultPlanner", "pressOn");
            Num("pressOnCheckTicks", 1f, 20f, 0, " s", 60f, "assaultPlanner", "pressOn");
            Num("pressOnLoseTicks", 0f, 60f, 0, " s", 60f, "assaultPlanner", "pressOn");
            Num("pressOnMaxTicks", 30f, 1000f, 0, " s", 60f, "assaultPlanner", "pressOn");
            Num("pressOnCaptiveFactor", 1f, 5f, 1, " x", 1f, "assaultPlanner", "pressOn", "raidIntents");
            Num("pressOnReach", 10f, 120f, 0, "", 1f, "assaultPlanner", "pressOn", "plunder");
            // 0.5.0, second half: turrets, power, roles (2026-12-17)
            Sec("Turrets");
            Check("antiTurret", "assaultPlanner");
            Num("antiTurretCutters", 0f, 6f, 0, "", 1f, "assaultPlanner", "antiTurret");
            Num("antiTurretHoldTicks", 0f, 120f, 0, " s", 60f, "assaultPlanner", "antiTurret");
            Num("antiTurretBreacherShots", 0f, 6f, 0, "", 1f, "assaultPlanner", "antiTurret");
            Num("antiTurretSmokeTicks", 0f, 120f, 0, " s", 60f, "assaultPlanner", "antiTurret");
            Check("antiTurretEmp", "assaultPlanner", "antiTurret");
            Check("antiTurretLauncherRounds", "assaultPlanner", "antiTurret");
            Check("antiTurretKitNeedsMemory", "assaultPlanner", "antiTurret");
            Check("siegeOnNoWayIn", "assaultPlanner");
            Check("waveTemperament", "assaultPlanner");
            Check("waveNeolithic", "assaultPlanner", "waveTemperament");
            Check("mortarAmmoChoice", "siegeGuards");
            Check("siegeCampDepth", "siegeGuards");
            Num("siegePawnsPerGun", 2f, 20f, 0, "", 1f, "siegeGuards");
            Num("siegeMaxGuns", 1f, 8f, 0, "", 1f, "siegeGuards");
            Check("siegeDigIn", "siegeGuards");
            Check("siegeGasShells", "mortarAmmoChoice");
            Num("siegeGasChanceTox", 0f, 1f, 0, "%", 100f, "mortarAmmoChoice", "siegeGasShells");
            Num("siegeGasChance", 0f, 1f, 0, "%", 100f, "mortarAmmoChoice", "siegeGasShells");
            Check("siteDefence", "baseFortify");
            Check("fillGroups");
            Check("hiddenTraps");
            Num("trapSpotChance", 0.01f, 1f, 0, "%", 100f, "hiddenTraps");
            Check("baseFortify");
            Num("fortifyScale", 0.5f, 3f, 1, "x", 1f, "baseFortify");
            Num("fortifyMinDefendersForGuns", 0f, 30f, 0, "", 1f, "baseFortify");
            Check("standAtPosts", "defencePosts");
            Check("medievalWalls", "baseFortify");
            Num("fortifyCityDefenders", 5f, 40f, 0, "", 1f, "baseFortify");
            Num("fortifyPawnsPerGun", 2f, 15f, 0, "", 1f, "baseFortify");
            Num("fortifyPawnsPerMortar", 3f, 20f, 0, "", 1f, "baseFortify");
            Num("fortifyTrapsPerPawn", 0f, 3f, 1, "", 0.1f, "baseFortify");
            Check("defenceHold");
            Check("defencePosts");
            Num("defenceLeash", 15f, 120f, 0, "", 5f, "defencePosts");
            Check("defenceLayers");
            Num("defenceKeepLoss", 0.1f, 0.9f, 0, "%", 100f, "defenceLayers");
            Num("defenceReinforceWaves", 0f, 4f, 0, "", 1f, "defenceLayers");
            Num("defenceReinforceShare", 0.1f, 1f, 0, "%", 100f, "defenceLayers");
            Num("defenceEvacuateLoss", 0.4f, 1f, 0, "%", 100f, "defenceLayers");
            Num("defenceKeepAttackers", 1f, 10f, 0, "", 1f, "defenceLayers");
            Check("defenceScorch", "defenceLayers");
            Num("defenceScorchChance", 0f, 1f, 0, "%", 100f, "defenceLayers", "defenceScorch");
            Num("defenceCounterRatio", 0.5f, 4f, 2, "x", 1f, "defenceHold");
            Num("siegeMaxDays", 0f, 15f, 1, " d", 1f, "siegeGuards", "siegeDigIn");
            Num("breachHoldTicks", 0f, 60f, 0, " s", 60f, "assaultPlanner");
            Check("holdBackOutOfFire", "assaultPlanner");
            Num("breachLauncherTeam", 1f, 5f, 0, "", 1f, "assaultPlanner");
            Num("goWhenBleeding", 0f, 50f, 0, "%", 0.01f, "assaultPlanner");
            Num("breachTeamReplacements", 0f, 5f, 0, "", 1f, "assaultPlanner");
            Check("pushOnProgress", "assaultPlanner");
            Num("siegeAssaultRatio", 0.5f, 2f, 2, "x", 1f, "siegeGuards");
            Check("scoutCallIn", "raidGoals");
            Num("scoutCallRatio", 1f, 8f, 1, ":1", 1f, "raidGoals", "scoutCallIn");
            Num("scoutCallPointsFactor", 1f, 5f, 1, "x", 1f, "raidGoals", "scoutCallIn");
            Num("scoutCallFortifiedRatio", 1f, 10f, 1, ":1", 1f, "raidGoals", "scoutCallIn");
            Check("reinforcements", "assaultPlanner");
            Num("reinforceMaxWaves", 0f, 6f, 0, "", 1f, "assaultPlanner", "reinforcements");
            Num("reinforceBudget", 0f, 3f, 2, "", 1f, "assaultPlanner", "reinforcements");
            Num("antiTurretRushers", 0f, 6f, 0, "", 1f, "assaultPlanner", "antiTurret");
            Check("antiTurretShootLine", "assaultPlanner", "antiTurret");
            Check("outworksFirst", "assaultPlanner");
            Num("outworksHoldTicks", 0f, 120f, 0, " s", 60f, "assaultPlanner", "outworksFirst");
            Num("forceTurretWeight", 50f, 300f, 0, "%", 0.01f, "assaultPlanner", "forceRatioCheck");
            Num("forceTurretCoverBonus", 0f, 200f, 0, "%", 0.01f, "assaultPlanner", "forceRatioCheck");
            Num("forceUndraftedGraceTicks", 0f, 120f, 0, " s", 60f, "assaultPlanner", "forceRatioCheck");
            Check("handBackGuard", "assaultPlanner");
            Num("hopelessRatio", 0f, 100f, 0, "%", 0.01f, "assaultPlanner", "forceRatioCheck");
            Num("hopelessStandoffTicks", 20f, 1000f, 0, " s", 60f, "assaultPlanner");
            Check("deathMemory", "assaultPlanner");
            Num("deathMemoryTicks", 5f, 120f, 0, " s", 60f, "assaultPlanner", "deathMemory");
            Num("deathRouteCost", 0f, 3000f, 0, "", 1f, "assaultPlanner", "deathMemory");
            Check("assaultRoleCloseGuns", "assaultPlanner");
            Check("leaderStaysBack", "assaultPlanner");
            Num("medicsPer", 3f, 20f, 0, "", 1f, "assaultPlanner", "medics");
            Check("medicsInWithdrawal", "assaultPlanner", "medics");

            foreach (var s in list)
                foreach (var r in s.rows)
                {
                    r.fi = typeof(TacticalAISettings).GetField(r.field, BindingFlags.Public | BindingFlags.Instance);
                    if (r.fi == null) TaiLog.Error("settings window: no setting named " + r.field);
                }
            foreach (var s in list) s.rows.RemoveAll(r => r.fi == null);
            return list;
        }

        // ---------------- values ----------------

        private static float Get(TacticalAISettings s, Row r)
        {
            object v = r.fi.GetValue(s);
            return v is int i ? i : v is float f ? f : v is bool b ? (b ? 1f : 0f) : 0f;
        }

        private static void Set(TacticalAISettings s, Row r, float stored)
        {
            if (r.fi.FieldType == typeof(int)) r.fi.SetValue(s, Mathf.RoundToInt(stored));
            else if (r.fi.FieldType == typeof(float)) r.fi.SetValue(s, stored);
            else if (r.fi.FieldType == typeof(bool)) r.fi.SetValue(s, stored > 0.5f);
        }

        private static bool IsDefault(TacticalAISettings s, Row r) => Mathf.Abs(Get(s, r) - Get(defaults, r)) < 0.0001f;

        private static string Shown(Row r, float stored)
        {
            float v = stored / r.scale;
            return v.ToString("F" + r.decimals) + r.unit;
        }

        private static string Label(Row r) => ("HSKTAI_S_" + r.field).Translate();

        private static string Tip(Row r)
        {
            string k = "HSKTAI_S_" + r.field + "_Tip";
            return k.CanTranslate() ? k.Translate().ToString() : "";
        }

        /// <summary>Why the row is greyed out, or null.</summary>
        private static string Blocked(TacticalAISettings s, Row r)
        {
            if (r.field != "enabled" && !s.enabled) return "HSKTAI_UI_ModOff".Translate();
            foreach (string n in r.needs)
            {
                var fi = typeof(TacticalAISettings).GetField(n);
                if (fi != null && !(bool)fi.GetValue(s)) return "HSKTAI_UI_Needs".Translate(("HSKTAI_S_" + n).Translate().ToString());
            }
            return null;
        }

        private static bool Visible(Section sec, Row r)
        {
            if (search.NullOrEmpty()) return true;
            string q = search.ToLowerInvariant();
            return Label(r).ToLowerInvariant().Contains(q) || Tip(r).ToLowerInvariant().Contains(q)
                   || ("HSKTAI_Sec_" + sec.key).Translate().ToString().ToLowerInvariant().Contains(q);
        }

        /// <summary>AI Lab settings-window test: scroll position and search text.</summary>
        public static void LabView(float scrollY, string searchText)
        {
            scroll = new Vector2(0f, Mathf.Min(scrollY, Mathf.Max(0f, lastHeight - 400f)));
            search = searchText ?? "";
        }

        // ---------------- drawing ----------------

        public static void Draw(TacticalAISettings s, Rect inRect)
        {
            // header: version, search
            Text.Font = GameFont.Small;
            var top = new Rect(inRect.x, inRect.y, inRect.width, 30f);
            Widgets.Label(new Rect(top.x, top.y + 4f, top.width - 260f, 26f), "HSK Tactical AI " + TacticalAIMod.Version);
            var searchRect = new Rect(top.xMax - 250f, top.y, 250f, 28f);
            search = Widgets.TextField(searchRect, search ?? "");
            if (search.NullOrEmpty())
            {
                GUI.color = Color.gray;
                Widgets.Label(new Rect(searchRect.x + 6f, searchRect.y + 4f, searchRect.width, 24f), "HSKTAI_UI_Search".Translate());
                GUI.color = Color.white;
            }
            float y0 = top.yMax + 6f;
            y0 = DrawSupportRow(s, inRect, y0);

            // patches that could not be applied at load (renamed after an update)
            if (TacticalAIMod.FailedPatches.Count > 0)
            {
                string msg = "HSKTAI_UI_FailedPatches".Translate(string.Join(", ", TacticalAIMod.FailedPatches));
                float h = Text.CalcHeight(msg, inRect.width);
                GUI.color = new Color(1f, 0.45f, 0.4f);
                Widgets.Label(new Rect(inRect.x, y0, inRect.width, h), msg);
                GUI.color = Color.white;
                y0 += h + 4f;
            }

            var outer = new Rect(inRect.x, y0, inRect.width, inRect.yMax - y0);
            var view = new Rect(0f, 0f, outer.width - 16f, lastHeight);
            Widgets.BeginScrollView(outer, ref scroll, view);
            float y = 0f;
            foreach (var sec in sections)
            {
                var rows = sec.rows.Where(r => Visible(sec, r)).ToList();
                if (rows.Count == 0) continue;
                y = DrawHeader(s, sec, view.width, y);
                foreach (var r in rows) { DrawRow(s, r, new Rect(0f, y, view.width, RowH)); y += RowH; }
                y += 8f;
            }
            lastHeight = Mathf.Max(y, 10f);
            Widgets.EndScrollView();
            s.threatAdvance = s.focusFire;   // no checkbox of its own: the covered advance belongs to focus fire
        }

        /// <summary>
        /// Support (0.5.0, TaiLog): how much the mod writes to Player.log, and the button a player is asked to press before
        /// he sends his log - it writes the start-up block and the last raids between two markers.
        /// </summary>
        private static float DrawSupportRow(TacticalAISettings s, Rect inRect, float y)
        {
            var row = new Rect(inRect.x, y, inRect.width, 28f);
            string label = "HSKTAI_UI_LogLevel".Translate();
            float labelW = Mathf.Min(Text.CalcSize(label).x + 10f, row.width - 520f);
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(row.x, row.y, labelW, row.height), label);
            Text.Anchor = TextAnchor.UpperLeft;
            var pick = new Rect(row.x + labelW, row.y, 150f, row.height);
            int cur = Mathf.Clamp(s.logLevel, 0, 3);
            if (Widgets.ButtonText(pick, LevelLabel(cur)))
            {
                var options = new List<FloatMenuOption>();
                for (int i = 0; i <= 3; i++)
                {
                    int l = i;
                    options.Add(new FloatMenuOption(LevelLabel(l) + " - " + ("HSKTAI_UI_LogLevel" + l + "_Tip").Translate(), () => { s.logLevel = l; TaiLog.ApplyLevel(); }));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }
            TooltipHandler.TipRegion(new Rect(row.x, row.y, labelW + 150f, row.height),
                "HSKTAI_UI_LogLevel_Tip".Translate() + "\n\n" + LevelLabel(cur) + ": " + ("HSKTAI_UI_LogLevel" + cur + "_Tip").Translate());
            var report = new Rect(row.xMax - 250f, row.y, 250f, row.height);
            if (Widgets.ButtonText(report, "HSKTAI_UI_SupportReport".Translate()))
            {
                int raids = TaiLog.SupportReport();
                Messages.Message("HSKTAI_UI_SupportReportDone".Translate(raids.ToString()), MessageTypeDefOf.TaskCompletion, false);
            }
            TooltipHandler.TipRegion(report, "HSKTAI_UI_SupportReport_Tip".Translate());
            return row.yMax + 6f;
        }

        private static string LevelLabel(int l) => ("HSKTAI_UI_LogLevel" + l).Translate();

        private static float DrawHeader(TacticalAISettings s, Section sec, float width, float y)
        {
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, y + 2f, width - 120f, HeaderH), ("HSKTAI_Sec_" + sec.key).Translate());
            Text.Font = GameFont.Small;
            int changed = sec.rows.Count(r => !IsDefault(s, r));
            var reset = new Rect(width - 110f, y + 6f, 110f, 24f);
            if (changed > 0 && Widgets.ButtonText(reset, "HSKTAI_UI_Reset".Translate()))
            {
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    "HSKTAI_UI_ResetConfirm".Translate(("HSKTAI_Sec_" + sec.key).Translate().ToString(), changed.ToString()),
                    () =>
                    {
                        foreach (var r in sec.rows)
                        {
                            if (r.field == "enabled") { if (!s.enabled) TacticalAIMod.SetEnabled(true); continue; }
                            Set(s, r, Get(defaults, r));
                            buffers.Remove(r.field);
                        }
                    }, destructive: true));
            }
            y += HeaderH;
            GUI.color = new Color(1f, 1f, 1f, 0.35f);
            Widgets.DrawLineHorizontal(0f, y - 2f, width);
            GUI.color = Color.white;
            return y + 2f;
        }

        private static void DrawRow(TacticalAISettings s, Row r, Rect rect)
        {
            string blocked = Blocked(s, r);
            bool changed = !IsDefault(s, r);
            if (Mouse.IsOver(rect)) Widgets.DrawHighlight(rect);
            string tip = Tip(r);
            if (changed) tip += (tip.Length > 0 ? "\n\n" : "") + "HSKTAI_UI_Default".Translate(r.kind == Kind.Check ? (Get(defaults, r) > 0.5f ? "HSKTAI_UI_On".Translate() : "HSKTAI_UI_Off".Translate()).ToString() : Shown(r, Get(defaults, r)));
            if (blocked != null) tip = blocked + (tip.Length > 0 ? "\n\n" + tip : "");
            if (tip.Length > 0) TooltipHandler.TipRegion(rect, tip);

            // changed-from-default marker
            if (changed)
            {
                GUI.color = new Color(1f, 0.85f, 0.3f);
                Widgets.DrawBoxSolid(new Rect(rect.x, rect.y + 8f, 3f, RowH - 16f), GUI.color);
            }
            GUI.color = blocked != null ? new Color(1f, 1f, 1f, 0.4f) : Color.white;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(rect.x + 10f, rect.y, rect.width - ControlW - 20f, rect.height), Label(r));
            Text.Anchor = TextAnchor.UpperLeft;

            var ctrl = new Rect(rect.xMax - ControlW, rect.y, ControlW, rect.height);
            if (r.kind == Kind.Check)
            {
                bool v = Get(s, r) > 0.5f, was = v;
                Widgets.Checkbox(new Vector2(ctrl.xMax - 24f, ctrl.y + (RowH - 24f) / 2f), ref v, 24f, blocked != null);
                if (v != was && blocked == null)
                {
                    if (r.field == "enabled") TacticalAIMod.SetEnabled(v);
                    else Set(s, r, v ? 1f : 0f);
                }
            }
            else DrawNumber(s, r, ctrl, blocked != null);
            GUI.color = Color.white;
        }

        private static void DrawNumber(TacticalAISettings s, Row r, Rect ctrl, bool disabled)
        {
            float stored = Get(s, r);
            float shown = stored / r.scale;
            var field = new Rect(ctrl.x, ctrl.y + 3f, FieldW, RowH - 6f);
            var unit = new Rect(field.xMax + 3f, ctrl.y, 36f, RowH);
            var slider = new Rect(unit.xMax + 4f, ctrl.y + 4f, ctrl.xMax - unit.xMax - 8f, RowH - 8f);
            if (disabled)
            {
                Widgets.Label(field, Shown(r, stored));
                return;
            }
            buffers.TryGetValue(r.field, out string buf);
            float edited = shown;
            Widgets.TextFieldNumeric(field, ref edited, ref buf, r.min, r.max);
            buffers[r.field] = buf;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(unit, r.unit.Trim());
            Text.Anchor = TextAnchor.UpperLeft;
            float slid = edited;
            Widgets.HorizontalSlider(slider, ref slid, new FloatRange(r.min, r.max), null, r.decimals == 0 ? 1f : Mathf.Pow(10f, -r.decimals));
            if (Mathf.Abs(slid - edited) > 0.00001f) { edited = slid; buffers.Remove(r.field); }
            if (Mathf.Abs(edited - shown) > 0.00001f) Set(s, r, edited * r.scale);
        }
    }
}
