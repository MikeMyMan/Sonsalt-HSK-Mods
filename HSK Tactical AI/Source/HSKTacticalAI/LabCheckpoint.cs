using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// AI Lab scenario "checkpoint": a real caravan on a road tile of the world meets the toll checkpoint through vanilla's
    /// own ambush incident, once for every answer - silver, goods, an animal, a person, turning round, and refusing. Paid:
    /// the caravan must be on the world map again with everybody but what it gave, and on its way to where it was going.
    /// Refused: the checkpoint must stand across a road with its guns manned, and fire. One picture of it: runId.png.
    /// </summary>
    public class GameComponent_LabCheckpoint : GameComponent
    {
        public static bool Active => AILab.Active && AILab.Config.scenario == "checkpoint";
        private enum Step { Start, Send, Wait, Look, Fight, Done, Quitting }
        private Step step = Step.Start;
        private bool busy;
        private int stepTick, frames, shot = -1, caseIndex = -1, madeBefore, silverBefore, goodsBefore;
        private readonly string[] cases = { "pay", "goods", "animal", "person", "turn", "refuse" };
        private readonly List<string> checks = new List<string>();
        private readonly Dictionary<string, object> result = new Dictionary<string, object>();
        private List<Pawn> people = new List<Pawn>(), animals = new List<Pawn>();
        private List<PlanetTile> roads;
        private PlanetTile dest;
        private Faction enemy;
        private Map map;
        private Window window;

        public GameComponent_LabCheckpoint(Game game) { }

        private void Check(string what, bool ok, string detail) { checks.Add((ok ? "PASS " : "FAIL ") + what + ": " + detail); TaiLog.Lab("checkpoint " + checks[checks.Count - 1]); }
        private void Go(Step s) { step = s; stepTick = Find.TickManager.TicksGame; }

        public override void GameComponentUpdate()
        {
            if (!Active || Current.ProgramState != ProgramState.Playing) return;
            foreach (Window w in Find.WindowStack.Windows.ToList()) if (w != window && (w.forcePause || w.absorbInputAroundWindow)) Find.WindowStack.TryRemove(w, false);
            if (step == Step.Done) { if (++frames > 30) { step = Step.Quitting; Root.Shutdown(); } return; }
            if (step == Step.Quitting) return;
            if (shot >= 0 && map != null)
            {
                if (shot == 0)
                {
                    foreach (Window w in Find.WindowStack.Windows.ToList()) Find.WindowStack.TryRemove(w, false);
                    CameraJumper.TryHideWorld();
                    Current.Game.CurrentMap = map;
                    map.fogGrid.ClearAllFog();
                    var bags = map.listerThings.ThingsOfDef(ThingDefOf.Sandbags);
                    IntVec3 c = bags.Count > 0 ? new IntVec3((int)bags.Average(b => b.Position.x), 0, (int)bags.Average(b => b.Position.z)) : map.Center;
                    Find.CameraDriver.SetRootPosAndSize(c.ToVector3Shifted(), 34f);
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                }
                if (++shot == 25)
                {
                    try { Directory.CreateDirectory(AILab.Config.outDir); ScreenCapture.CaptureScreenshot(Path.Combine(AILab.Config.outDir, AILab.Config.runId + ".png")); }
                    catch (Exception e) { TaiLog.Error("AI Lab (checkpoint) screenshot: " + e.Message); }
                }
                if (shot == 45) { window = CheckpointToll.Window(map, enemy, true, dest); Find.WindowStack.Add(window); }   // what the player sees
                if (shot == 90) ScreenCapture.CaptureScreenshot(Path.Combine(AILab.Config.outDir, AILab.Config.runId + "_window.png"));
                if (shot >= 110) { Find.WindowStack.TryRemove(window, false); window = null; shot = -1; }
                return;
            }
            if (Find.TickManager.CurTimeSpeed != TimeSpeed.Superfast) Find.TickManager.CurTimeSpeed = TimeSpeed.Superfast;
        }

        public override void GameComponentTick()
        {
            if (!Active || busy || step == Step.Done || step == Step.Quitting) return;
            int now = Find.TickManager.TicksGame;
            if (now < 120 || now % 30 != 0) return;
            int inStep = now - stepTick;
            switch (step)
            {
                case Step.Start: Later(Begin); break;
                case Step.Send: Later(Send); break;
                case Step.Wait:
                    if (Checkpoint.Made > madeBefore) Go(Step.Look);
                    else if (inStep > 1500) { Check(cases[caseIndex], false, "no checkpoint came"); Next(); }
                    break;
                case Step.Look: if (inStep >= 60) Later(Look); break;
                case Step.Fight: if (inStep > 1500) Later(AfterFight); break;
            }
        }

        private void Later(Action a)
        {
            busy = true;
            LongEventHandler.QueueLongEvent(() =>
            {
                try { a(); }
                catch (Exception e) { TaiLog.Error("AI Lab (checkpoint) " + step + ": " + e); Check(step.ToString(), false, e.GetType().Name + " " + e.Message); Stop("labError"); }
                finally { busy = false; }
            }, "GeneratingMap", false, null);
        }

        private void Begin()
        {
            var cfg = AILab.Config;
            GameComponent_AILab.ApplyVariantStatic(cfg);
            enemy = Find.FactionManager.AllFactions.FirstOrDefault(x => x.def.defName == cfg.faction && !x.IsPlayer);
            if (enemy == null) { Stop("noFaction"); return; }
            if (!enemy.HostileTo(Faction.OfPlayer)) Faction.OfPlayer.TryAffectGoodwillWith(enemy, -200, false, false);
            TollChecks();
            PlanetTile home = Find.AnyPlayerHomeMap.Tile;
            roads = Enumerable.Range(0, Find.WorldGrid.TilesCount).Select(i => new PlanetTile(i))
                .Where(t => Checkpoint.OnRoad(t) && !Find.World.Impassable(t) && !Find.WorldObjects.AnyWorldObjectAt(t) && CaravanIncidentUtility.CanFireIncidentWhichWantsToGenerateMapAt(t))
                .OrderBy(t => Find.WorldGrid.ApproxDistanceInTiles(home, t)).Take(60).ToList();
            Check("road tiles near home", roads.Count >= cases.Length, roads.Count + " found");
            if (roads.Count < cases.Length) { Stop("noRoads"); return; }
            Next();
        }

        /// <summary>Each factor on its own moves the price the right way, and the colony's wealth is really read.</summary>
        private void TollChecks()
        {
            TollRule.Facts b = new TollRule.Facts { goods = 1500f, wealth = 200000f, strength = 1.5f, people = 4, animals = 2, theirs = 8, goodwill = -80, social = 4, tech = TechLevel.Industrial };
            int p = TollRule.Price(b);
            void Moves(string what, TollRule.Facts x, bool up) { int q = TollRule.Price(x); Check("toll: " + what, up ? q > p : q < p, p + " -> " + q); }
            var t = b; t.goods = 6000f; Moves("richer caravan", t, true);
            t = b; t.people = 10; Moves("bigger caravan", t, true);
            t = b; t.wealth = 1500000f; Moves("richer colony", t, true);
            t = b; t.wealth = 20000f; Moves("poor colony", t, false);
            t = b; t.goodwill = -10; Moves("less hostile", t, false);
            t = b; t.kills = 8; Moves("eight of theirs killed", t, true);
            t = b; t.theirs = 20; t.strength = 3.5f; Moves("many strong attackers", t, true);
            t = b; t.strength = 0.5f; Moves("weak attackers", t, false);
            t = b; t.outlaws = true; Moves("outlaws", t, true);
            t = b; t.tech = TechLevel.Neolithic; Moves("a tribe", t, false);
            t = b; t.social = 15; Moves("a good talker", t, false);
            Map home = Find.AnyPlayerHomeMap;
            home.wealthWatcher.ForceRecount();
            float before = TollRule.ColonyWealth();
            for (int i = 0; i < 40; i++) { Thing g = ThingMaker.MakeThing(ThingDefOf.Gold); g.stackCount = g.def.stackLimit; GenPlace.TryPlaceThing(g, home.Center, home, ThingPlaceMode.Near); g.SetForbidden(false, false); }
            home.wealthWatcher.ForceRecount();
            Check("toll: the colony's wealth is read", TollRule.ColonyWealth() > before + 1000f, before.ToString("0") + " -> " + TollRule.ColonyWealth().ToString("0"));
        }

        private void Next()
        {
            if (++caseIndex >= cases.Length) { Stop("finished"); return; }
            Go(Step.Send);
        }

        private static void Give(Pawn p, ThingDef def, int n)
        {
            while (n > 0) { Thing t = ThingMaker.MakeThing(def); t.stackCount = Mathf.Min(n, def.stackLimit); n -= t.stackCount; p.inventory.innerContainer.TryAdd(t); }
        }

        private static int Count(IEnumerable<Pawn> pawns, Func<Thing, bool> what) => pawns.Where(p => p.inventory != null).SelectMany(p => p.inventory.innerContainer).Where(what).Sum(t => t.stackCount);

        private void Send()
        {
            string c = cases[caseIndex];
            AILab.Config.ambushToll = c;
            people = new List<Pawn>(); animals = new List<Pawn>();
            for (int i = 0; i < 4; i++)
            {
                Pawn p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, mustBeCapableOfViolence: true));
                GameComponent_LabBaseAssault.ArmForLab(p, AILab.Config.defenderTier, i);
                people.Add(p);
            }
            PawnKindDef muffalo = DefDatabase<PawnKindDef>.GetNamedSilentFail("Muffalo");
            for (int i = 0; i < 2 && muffalo != null; i++) animals.Add(PawnGenerator.GeneratePawn(muffalo, Faction.OfPlayer));
            if (c == "pay") Give(people[0], ThingDefOf.Silver, 3000);
            if (c == "goods") { Give(people[0], ThingDefOf.Silver, 40); Give(animals.FirstOrDefault() ?? people[1], ThingDefOf.ComponentIndustrial, 60); }
            if (c == "refuse") { Give(people[0], ThingDefOf.Silver, 150); Give(people[1], ThingDefOf.ComponentIndustrial, 40); }   // all options in the picture
            PlanetTile tile = roads[caseIndex * roads.Count / cases.Length];
            dest = roads.Where(t => t != tile).OrderBy(t => Find.WorldGrid.ApproxDistanceInTiles(tile, t)).Skip(8).First();
            Caravan caravan = CaravanMaker.MakeCaravan(people.Concat(animals), Faction.OfPlayer, tile, true);
            caravan.pather.StartPath(dest, null, repathImmediately: true);
            silverBefore = Count(people.Concat(animals), t => t.def == ThingDefOf.Silver);
            goodsBefore = Count(people.Concat(animals), t => t.def == ThingDefOf.ComponentIndustrial);
            madeBefore = Checkpoint.Made;
            IncidentDef def = DefDatabase<IncidentDef>.AllDefsListForReading.First(d => d.workerClass == typeof(IncidentWorker_Ambush_EnemyFaction));
            IncidentParms parms = StorytellerUtility.DefaultParmsNow(IncidentCategoryDefOf.ThreatBig, caravan);
            parms.faction = enemy; parms.points = AILab.Config.points; parms.forced = true;
            Checkpoint.ForceNext = true;
            GameComponent_Revenge.ForcedFaction = enemy;
            try { if (!def.Worker.TryExecute(parms)) { Check(c, false, "the incident did not run"); Next(); return; } }
            finally { GameComponent_Revenge.ForcedFaction = null; }
            Go(Step.Wait);
        }

        private void Look()
        {
            string c = cases[caseIndex];
            var all = people.Concat(animals).ToList();
            map = Find.Maps.FirstOrDefault(m => m.mapPawns.AllPawnsSpawned.Any(p => people.Contains(p)));
            if (c == "refuse")
            {
                if (map == null) { Check("refuse", false, "the caravan is not on a map"); Next(); return; }
                var theirs = map.mapPawns.SpawnedPawnsInFaction(enemy);
                int guns = map.listerBuildings.allBuildingsNonColonist.Count(b => b.Faction == enemy && b is Building_Turret), manned = map.listerBuildings.allBuildingsNonColonist.Count(b => b.Faction == enemy && b.TryGetComp<CompMannable>()?.MannedNow == true);
                int onRoad = map.listerThings.ThingsOfDef(ThingDefOf.Sandbags).Count;
                Check("refuse: stands", theirs.Count > 0 && onRoad >= 6 && theirs.Any(p => p.GetLord()?.LordJob is LordJob_HSKTAI_Checkpoint), Checkpoint.LastWhy + " | guns " + guns + ", manned " + manned + ", sandbags " + onRoad + ", the game's road " + (GenStep_Roads.paths.Count > 0 ? GenStep_Roads.paths.Max(p => p.Count) + " cells" : "none"));
                shot = 0;
                Go(Step.Fight);
                return;
            }
            Caravan now = Find.WorldObjects.Caravans.FirstOrDefault(x => x.PawnsListForReading.Any(p => people.Contains(p)));
            if (now == null) { Check(c, false, "no caravan on the world map; on a map: " + (map != null) + "; " + Checkpoint.LastPaid); Next(); return; }
            var with = now.PawnsListForReading;
            int missPeople = people.Count(p => !with.Contains(p)), missAnimals = animals.Count(p => !with.Contains(p));
            int silver = Count(with, t => t.def == ThingDefOf.Silver), goods = Count(with, t => t.def == ThingDefOf.ComponentIndustrial);
            bool goes = now.pather.Moving && now.pather.Destination == dest;
            bool ok = c == "pay" ? missPeople == 0 && missAnimals == 0 && silver < silverBefore && silver > 0
                    : c == "goods" ? missPeople == 0 && missAnimals == 0 && goods < goodsBefore && goods > 0
                    : c == "animal" ? missPeople == 0 && missAnimals >= 1
                    : c == "person" ? missPeople == 1 && missAnimals == 0 && enemy.kidnapped.KidnappedPawnsListForReading.Any(p => people.Contains(p))
                    : missPeople == 0 && missAnimals == 0 && silver == silverBefore;
            Check(c, ok && (c == "turn" ? !now.pather.Moving : goes), "paid: " + Checkpoint.LastPaid + " | silver " + silverBefore + " -> " + silver + ", components " + goodsBefore + " -> " + goods + ", people missing " + missPeople + ", animals missing " + missAnimals + ", going on to where it was going " + goes + " | " + Checkpoint.LastWhy);
            now.pather.StopDead();
            Next();
        }

        private void AfterFight()
        {
            Check("refuse: fought", LabShots.HostileShots > 0, "shots theirs " + LabShots.HostileShots + " (without the crew guns), ours " + LabShots.PlayerShots + ", our people down " + people.Count(p => p.Downed || p.Dead) + " of " + people.Count);
            Next();
        }

        private void Stop(string why)
        {
            if (step == Step.Done || step == Step.Quitting) return;
            step = Step.Done;
            frames = 0;
            try
            {
                var cfg = AILab.Config;
                result["runId"] = cfg.runId; result["scenario"] = cfg.scenario; result["seed"] = cfg.seed; result["outcome"] = why;
                result["passed"] = checks.Count(c => c.StartsWith("PASS")); result["failed"] = checks.Count(c => c.StartsWith("FAIL"));
                result["checks"] = checks.ToList();
                Directory.CreateDirectory(cfg.outDir);
                string path = Path.Combine(cfg.outDir, cfg.runId + ".json");
#if RW16
                File.WriteAllText(path, LabJson.Write(result));
#else
                File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(result, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
#endif
                TaiLog.Lab("AI Lab result written: " + path + " outcome=" + why);
            }
            catch (Exception e) { TaiLog.Error("AI Lab (checkpoint) result not written: " + e); }
        }
    }
}
