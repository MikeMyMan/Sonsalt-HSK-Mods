using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// AI Lab scenario "worldchain": the parts that only exist on the world map, run for real instead of rebuilt on the Lab map.
    ///  1. sites: a logging camp, a bandit camp and an outpost of the faction are made and their maps generated (which kind
    ///     each is taken for, and what stands there);
    ///  2. a caravan attacks a settlement of the faction the way the player's does (SettlementUtility.Attack);
    ///  3. in the middle of that fight the game is saved and loaded; the base's defence state, the grudge and the spotted
    ///     traps are compared before and after (the save goes to the Lab's result folder, never to the player's saves);
    ///  4. the caravan leaves, the revenge is rolled, and the ambush comes through vanilla's own incident.
    /// The steps are in static fields: the load in step 3 replaces the Game and with it this component.
    /// </summary>
    public class GameComponent_LabWorld : GameComponent
    {
        public const string SaveName = "TAI_Lab_worldchain";
        public static bool Active => AILab.Active && AILab.Config.scenario == "worldchain";
        private enum Step { Start, Surprise, SurpriseWait, SiteAmbush, Sites, Attack, Fight, Saved, Loaded, Left, Pending, Ambushed, Done, Quitting }
        private static Step step = Step.Start;
        private static bool busy;
        private static int stepTick, frames, siteIndex, settlementTile = -1, factionId = -1;
        private static string before = "", outcome = "";
        private static readonly List<string> checks = new List<string>();
        private static readonly Dictionary<string, object> result = new Dictionary<string, object>();
        private static readonly string[] siteDefs = { "WorkSite_Logging", "BanditCamp", "Outpost", "Guards" };

        public GameComponent_LabWorld(Game game) { }

        private static Faction Enemy => Find.FactionManager.AllFactions.FirstOrDefault(f => f.loadID == factionId);
        private static Map BaseMap => Find.Maps.FirstOrDefault(m => m.Tile == settlementTile);   // a beaten settlement has another parent
        private static List<Pawn> Ours(Map m) => m.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Where(p => p.RaceProps.Humanlike).ToList();
        private static void Check(string what, bool ok, string detail) { checks.Add((ok ? "PASS " : "FAIL ") + what + ": " + detail); TaiLog.Lab("worldchain " + checks[checks.Count - 1]); }
        private static void Go(Step s) { step = s; stepTick = Find.TickManager.TicksGame; }

        public override void GameComponentUpdate()
        {
            if (!Active || Current.ProgramState != ProgramState.Playing) return;
            foreach (Window w in Find.WindowStack.Windows.ToList()) if (w.forcePause || w.absorbInputAroundWindow) Find.WindowStack.TryRemove(w, false);
            if (step == Step.Done)
            {
                if (++frames > 30) { step = Step.Quitting; Root.Shutdown(); }
                return;
            }
            if (step == Step.Quitting) return;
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
                case Step.Start: Later(Start); break;
                case Step.Surprise: Later(Surprise); break;
                case Step.SurpriseWait: SurpriseWait(inStep); break;
                case Step.SiteAmbush: Later(SiteAmbush); break;
                case Step.Sites: Later(NextSite); break;
                case Step.Attack: Later(Attack); break;
                case Step.Fight:
                    if (BaseMap == null || Ours(BaseMap).Count == 0) { if (inStep > 3000) Stop("attackNeverOpened"); }
                    else if (inStep > 900) Later(KillAndSave);
                    break;
                case Step.Saved: break;   // the load is on its way
                case Step.Loaded: if (inStep > 60) Later(CompareAndLeave); break;
                case Step.Left: WaitForRoll(inStep); break;
                case Step.Pending: if (inStep > 6000) Stop("ambushNeverCame"); else LookForAmbush(); break;
                case Step.Ambushed: if (inStep > 1200) Later(EndOfAmbush); break;
            }
        }

        /// <summary>Map generation and the like outside the tick, one step at a time; a step that throws ends the run.</summary>
        private static void Later(Action a)
        {
            busy = true;
            LongEventHandler.QueueLongEvent(() =>
            {
                try { a(); }
                catch (Exception e) { TaiLog.Error("AI Lab (worldchain) " + step + ": " + e); Check(step.ToString(), false, e.GetType().Name + " " + e.Message); Stop("labError"); }
                finally { busy = false; }
            }, "GeneratingMap", false, null);
        }

        private static PlanetTile NearTile()
        {
            TileFinder.TryFindPassableTileWithTraversalDistance(Find.AnyPlayerHomeMap.Tile, 2, 12, out PlanetTile t, x => !Find.WorldObjects.AnyWorldObjectAt(x));
            return t;
        }

        private static string Stands(Map m, Faction f)
        {
            var b = m.listerBuildings.allBuildingsNonColonist.Where(x => x.Faction == f).ToList();
            return "kind " + BaseFortify.KindOf(m, m.mapPawns.SpawnedPawnsInFaction(f).Count(p => p.RaceProps.Humanlike))
                   + ", people " + m.mapPawns.SpawnedPawnsInFaction(f).Count(p => p.RaceProps.Humanlike) + ", animals " + m.mapPawns.SpawnedPawnsInFaction(f).Count(p => p.RaceProps.Animal)
                   + ", turrets " + b.Count(x => x is Building_Turret && x.def.building?.IsMortar != true) + ", mortars " + b.Count(x => x.def.building?.IsMortar == true)
                   + ", traps " + b.Count(x => x is Building_Trap) + " (hidden " + b.Count(TrapConcealment.Hidden) + "), sandbags " + b.Count(x => x.def == ThingDefOf.Sandbags);
        }

        // ---------------- the steps ----------------

        private static void Start()
        {
            var cfg = AILab.Config;
            GameComponent_AILab.ApplyVariantStatic(cfg);
            Faction f = Find.FactionManager.AllFactions.FirstOrDefault(x => x.def.defName == cfg.faction && !x.IsPlayer);
            if (f == null) { Stop("noFaction"); return; }
            if (!f.HostileTo(Faction.OfPlayer)) Faction.OfPlayer.TryAffectGoodwillWith(f, -200, false, false);
            factionId = f.loadID;
            result["faction"] = f.def.defName;
            Go(Step.Surprise);
        }

        // ---------------- Raid Extension: do its surprise attacks end up planned by us? ----------------

        private static readonly string[] surprises = { "SrPoachingSurprise", "SrLoggingSurprise", "SrHositleTravelerSurprise", "SrHositleCaravanPassingSurprise" };
        private static int surpriseIndex;
        private static Lord surpriseLord;

        private static void Surprise()
        {
            if (surpriseIndex >= surprises.Length) { Go(Step.SiteAmbush); return; }
            string name = surprises[surpriseIndex++];
            IncidentDef def = DefDatabase<IncidentDef>.GetNamedSilentFail(name);
            if (def == null) { Check("surprise " + name, true, "Raid Extension not loaded, skipped"); return; }
            Map home = Find.AnyPlayerHomeMap;
            var had = home.lordManager.lords.ToList();
            var parms = StorytellerUtility.DefaultParmsNow(IncidentCategoryDefOf.ThreatBig, home);
            parms.faction = Enemy; parms.points = Math.Max(800f, AILab.Config.points); parms.forced = true;
            bool ran = def.Worker.TryExecute(parms);
            surpriseLord = home.lordManager.lords.FirstOrDefault(l => !had.Contains(l) && l.faction != null && l.faction.HostileTo(Faction.OfPlayer));
            if (!ran || surpriseLord == null) { Check("surprise " + name, true, "could not run on this map, skipped (ran " + ran + ")"); return; }
            result["surprise_" + name] = surpriseLord.LordJob.GetType().Name + ", " + surpriseLord.ownedPawns.Count + " pawns, planned at the start: " + AssaultPlanner.Plans.ContainsKey(surpriseLord.loadID);
            // their own debug switch: the attack starts 10 ticks from now instead of hours later
            Type timer = AccessTools.TypeByName("SR.ModRimWorld.RaidExtension.SurpriseTimer");
            if (timer != null) AccessTools.Field(timer, "debug")?.SetValue(null, true);
            Go(Step.SurpriseWait);
        }

        private static void SurpriseWait(int inStep)
        {
            string name = surprises[surpriseIndex - 1];
            Lord l = surpriseLord;
            bool attacking = l?.CurLordToil is LordToil_AssaultColony || l?.CurLordToil is LordToil_AssaultColonyBreaching;
            bool planned = l != null && AssaultPlanner.Plans.ContainsKey(l.loadID);
            if (!(attacking && planned) && inStep < 4000 && l != null && l.ownedPawns.Count > 0) return;
            string what = planned ? AssaultPlanner.Plans[l.loadID].mode + "/" + AssaultPlanner.Plans[l.loadID].phase : "no plan";
            Check("surprise " + name, planned, "after " + inStep + " ticks in " + (l?.CurLordToil?.GetType().Name ?? "no toil") + ": " + what);
            if (l != null) foreach (Pawn p in l.ownedPawns.ToList()) { l.RemovePawn(p); if (p.Spawned) p.DeSpawn(); }
            Go(Step.Surprise);
        }

        // ---------------- an ambush at a quest site ----------------

        private static void SiteAmbush()
        {
            Go(Step.Sites);
            SitePartDef stash = DefDatabase<SitePartDef>.GetNamedSilentFail("ItemStash"), amb = DefDatabase<SitePartDef>.GetNamedSilentFail("AmbushHidden");
            if (amb == null) { Check("site ambush", false, "no AmbushHidden site part"); return; }
            Site site = SiteMaker.MakeSite(new[] { amb }, NearTile(), Enemy, threatPoints: AILab.Config.points);
            Find.WorldObjects.Add(site);
            Map m = GetOrGenerateMapUtility.GetOrGenerateMap(site.Tile, null);
            var trap = m.listerThings.AllThings.OfType<SignalAction_Ambush>().FirstOrDefault();
            if (trap == null) { Check("site ambush", false, "no ambush trigger on the map"); return; }
            trap.ambushType = SignalActionAmbushType.Normal;   // vanilla rolls people, beasts or machines: this run wants people
            for (int i = 0; i < 4; i++)
            {
                Pawn p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, mustBeCapableOfViolence: true));
                GenSpawn.Spawn(p, CellFinder.RandomClosewalkCellNear(trap.Position, m, 5), m);
                GameComponent_LabBaseAssault.ArmForLab(p, AILab.Config.defenderTier, i);
            }
            Find.SignalManager.SendSignal(new Signal(trap.signalTag));
            var foes = m.mapPawns.SpawnedPawnsInFaction(Enemy);
            Check("site ambush", Patch_SiteAmbush.Laid > 0 && foes.Any(p => p.GetLord()?.LordJob is LordJob_HSKTAI_Ambush), foes.Count + " on the map | " + Ambush.LastWhy);
        }

        private static void NextSite()
        {
            if (siteIndex >= siteDefs.Length) { Go(Step.Attack); return; }
            string name = siteDefs[siteIndex++];
            if (name == "Guards") { Guards(); return; }
            SitePartDef def = DefDatabase<SitePartDef>.GetNamedSilentFail(name);
            if (def == null) { Check("site " + name, false, "no such site part"); return; }
            Site site = null;
            Map m = null;
            try
            {
                site = SiteMaker.MakeSite(def, NearTile(), Enemy, threatPoints: AILab.Config.points);
                Find.WorldObjects.Add(site);
                m = GetOrGenerateMapUtility.GetOrGenerateMap(site.Tile, null);
                string s = Stands(m, Enemy);
                string want = name == "Outpost" ? "kind Outpost" : "kind Camp";
                bool noGuns = name == "Outpost" || s.Contains("turrets 0, mortars 0");
                bool kit = name == "Outpost" || !s.Contains("traps 0 ");
                Check("site " + name, s.StartsWith(want) && noGuns && kit, s);
            }
            catch (Exception e) { TaiLog.Error("AI Lab (worldchain) site " + name + ": " + e); Check("site " + name, false, e.GetType().Name + " " + e.Message); }
            // the site stays: removing a map that was never drawn throws inside vanilla (MapDrawer.Dispose)
        }

        /// <summary>A quest's or another mod's guards (LordJob_DefendPoint, LordJob_SitePawns) on a site map: the kit, and posts once we come.</summary>
        private static void Guards()
        {
            foreach (bool point in new[] { true, false })
            {
                Site site = SiteMaker.MakeSite(new[] { DefDatabase<SitePartDef>.GetNamed("AmbushHidden") }, NearTile(), Enemy, threatPoints: AILab.Config.points);
                Find.WorldObjects.Add(site);
                Map m = GetOrGenerateMapUtility.GetOrGenerateMap(site.Tile, null);
                CellFinder.TryFindRandomCellNear(m.Center, m, 30, c => c.Standable(m) && !c.Roofed(m) && m.reachability.CanReachMapEdge(c, TraverseParms.For(TraverseMode.PassDoors)), out IntVec3 at);
                var pawns = PawnGroupMakerUtility.GeneratePawns(new PawnGroupMakerParms { groupKind = PawnGroupKindDefOf.Combat, faction = Enemy, points = AILab.Config.points, tile = m.Tile, generateFightersOnly = true }).ToList();
                foreach (Pawn p in pawns) GenSpawn.Spawn(p, CellFinder.RandomClosewalkCellNear(at, m, 5), m);
                LordMaker.MakeNewLord(Enemy, point ? (LordJob)new LordJob_DefendPoint(at) : new LordJob_SitePawns(Enemy, at, 25000), m, pawns);
                string what = point ? "quest guards (DefendPoint)" : "site pawns (SitePawns)";
                int sitesBefore = SiteDefence.Sites;
                SiteDefence.AfterMap(m);
                Check(what + ": kit", SiteDefence.Sites > sitesBefore, SiteDefence.LastWhy + " | " + Stands(m, Enemy));
                for (int i = 0; i < 3; i++)
                {
                    Pawn p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, mustBeCapableOfViolence: true));
                    GenSpawn.Spawn(p, CellFinder.RandomClosewalkCellNear((at.ToVector3() + Vector3.right * 45f).ToIntVec3().ClampInsideMap(m), m, 6), m);
                }
                if (decoyMap != null) checkpointMap = decoyMap;
                decoyMap = m;
                int posts = DefencePosts.Assigned;
                DefencePosts.Tick(m);
                Check(what + ": posts", DefencePosts.Assigned > posts, (DefencePosts.Assigned - posts) + " sent to posts | " + DefencePosts.LastWhy);
                Check(what + ": holds", DefenceLords.Holding(m.lordManager.lords.First(l => l.faction == Enemy)), m.lordManager.lords.First(l => l.faction == Enemy).CurLordToil.GetType().Name);
            }
        }

        private static Map decoyMap, checkpointMap;
        /// <summary>A checkpoint whose toll was refused, right before the save: its guards and their posts must come back.</summary>
        private static void RefusedCheckpoint()
        {
            var pawns = PawnGroupMakerUtility.GeneratePawns(new PawnGroupMakerParms { groupKind = PawnGroupKindDefOf.Combat, faction = Enemy, points = 2000f, tile = checkpointMap.Tile, generateFightersOnly = true }).ToList();
            AILab.Config.ambushToll = "refuse";
            Checkpoint.Setup(checkpointMap, pawns, Enemy, PlanetTile.Invalid);
            Check("checkpoint stands when saving", CheckpointState().Length > 0, Checkpoint.LastPaid + " | " + Checkpoint.LastWhy);
        }

        private static string CheckpointState() => string.Join("; ", Find.Maps.SelectMany(m => m.lordManager.lords).Where(l => l.LordJob is LordJob_HSKTAI_Checkpoint).Select(l => l.CurLordToil.GetType().Name + " " + l.ownedPawns.Count + " guards, posts " + ((LordJob_HSKTAI_Checkpoint)l.LordJob).PostState));

        /// <summary>A decoy still waiting when the game is saved: the men behind the bait are only in its lord then.</summary>
        private static void WaitingDecoy()
        {
            Map m = decoyMap;
            Pawn near = Ours(m).First();
            var pawns = PawnGroupMakerUtility.GeneratePawns(new PawnGroupMakerParms { groupKind = PawnGroupKindDefOf.Combat, faction = Enemy, points = 2000f, tile = m.Tile, generateFightersOnly = true }).ToList();
            Ambush.Setup(m, pawns, Enemy, near.Position, Ambush.Type.Decoy, false);
            int hidden = m.lordManager.lords.Select(l => l.LordJob).OfType<LordJob_HSKTAI_Ambush>().Sum(j => j.HiddenCount);
            Check("decoy waiting", hidden > 0, hidden + " of " + pawns.Count + " hidden | " + Ambush.LastWhy);
        }

        private static string Hidden() => string.Join("; ", Find.Maps.SelectMany(m => m.lordManager.lords).Select(l => l.LordJob).OfType<LordJob_HSKTAI_Ambush>().Where(j => j.HiddenCount > 0).Select(j => j.HiddenState));

        private static void Attack()
        {
            var settlement = (Settlement)WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.Settlement);
            settlement.SetFaction(Enemy);
            settlement.Tile = NearTile();
            settlement.Name = "Lab target";
            Find.WorldObjects.Add(settlement);
            settlementTile = settlement.Tile;
            var pawns = new List<Pawn>();
            for (int i = 0; i < Math.Max(2, AILab.Config.colonyDefenders); i++)
            {
                Pawn p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, mustBeCapableOfViolence: true));
                GameComponent_LabBaseAssault.ArmForLab(p, AILab.Config.defenderTier, i);
                pawns.Add(p);
            }
            Caravan c = CaravanMaker.MakeCaravan(pawns, Faction.OfPlayer, settlement.Tile, true);
            Go(Step.Fight);
            SettlementUtility.Attack(c, settlement);
        }

        private static string State()
        {
            var st = DefenceLayers.states.Values.OrderBy(s => s.lordId).Select(s => "lord " + s.lordId + " start " + s.startCount + "/" + s.startScore.ToString("0") + " leader " + (s.leader == null || s.leader.Dead ? "-" : s.leader.ThingID)   // a dead one is saved as none: both mean no more calls
               
                + " calls " + s.calls + " contact " + s.contactTick + " keep " + s.keep + " evac " + s.evacuated);
            var gr = GameComponent_Revenge.Instance.grudges.Select(g => g.faction?.loadID + " tile " + g.tile + " kills " + g.kills + " " + g.kind);
            return "defence [" + string.Join("; ", st) + "] grudges [" + string.Join("; ", gr) + "] traps found " + TrapConcealment.revealed.Count(t => t != null && !t.Destroyed) + " decoy [" + Hidden() + "] checkpoint [" + CheckpointState() + "]";
        }

        private static void KillAndSave()
        {
            Map m = BaseMap;
            Check("settlement attacked", true, Stands(m, Enemy) + " | " + BaseFortify.LastWhy);
            var users = m.listerBuildings.allBuildingsNonColonist.Where(b => b.Faction == Enemy).Select(b => b.TryGetComp<CompPowerTrader>()).Where(x => x != null).ToList();
            Check("settlement power", users.Count == 0 || users.Any(x => x.PowerOn), users.Count(x => x.PowerOn) + " of " + users.Count + " powered");
            // two kills by one of ours (a real death with its damage, as a shot would be), and a trap found
            Pawn shooter = Ours(m).First();
            foreach (Pawn v in m.mapPawns.SpawnedPawnsInFaction(Enemy).Where(p => p.RaceProps.Humanlike && !p.Dead).Take(2).ToList())
                v.Kill(new DamageInfo(DamageDefOf.Bullet, 100f, 1f, -1f, shooter));
            Building trap = m.listerBuildings.allBuildingsNonColonist.FirstOrDefault(TrapConcealment.Hidden);
            if (trap != null) TrapConcealment.Reveal(trap, shooter);
            var g = GameComponent_Revenge.Instance.grudges.FirstOrDefault(x => x.faction == Enemy && x.tile == settlementTile);
            Check("grudge noted", g != null && g.kills >= 2, g == null ? "none" : g.kills + " kills at a " + g.kind);
            if (checkpointMap != null) RefusedCheckpoint();
            if (decoyMap != null) WaitingDecoy();   // right before the save: earlier the bait was shot and the decoy sprung
            Check("decoy still hidden when saving", Hidden().Length > 0, Hidden().Length > 0 ? Hidden() : "sprung already, " + Ambush.DecoysSprung);
            Check("defence state kept for the base", DefenceLayers.states.Count > 0, DefenceLayers.states.Count + " bases");
            before = State();
            result["stateBefore"] = before;
            step = Step.Saved;
            Directory.CreateDirectory(AILab.Config.outDir);
            GameDataSaveLoader.SaveGame(SaveName);
            GameDataSaveLoader.LoadGame(SaveName);
        }

        /// <summary>After the load: a fresh component of this class; it finds the step in the static fields.</summary>
        public override void LoadedGame()
        {
            if (!Active || step != Step.Saved) return;
            string after = State();
            result["stateAfter"] = after;
            Check("save and load in the fight", after == before, after == before ? "identical" : "BEFORE " + before + " AFTER " + after);
            busy = false;
            Go(Step.Loaded);
        }

        private static void CompareAndLeave()
        {
            Map m = BaseMap;
            var lords = m.lordManager.lords.Where(l => l.faction == Enemy).ToList();
            Check("defenders after the load", lords.Any(l => l.LordJob is LordJob_DefendBase), lords.Count + " lords, " + lords.Sum(l => l.ownedPawns.Count) + " pawns in them");
            var leave = m.mapPawns.AllPawnsSpawned.Where(p => p.Faction == Faction.OfPlayer && !p.Dead).ToList();
            TacticalAIMod.Settings.revengeChanceScale = 2f;   // this run only: the Lab puts the settings back
            CaravanExitMapUtility.ExitMapAndCreateCaravan(leave, Faction.OfPlayer, m.Tile, m.Tile, PlanetTile.Invalid);
            Go(Step.Left);
        }

        private static void WaitForRoll(int inStep)
        {
            var r = GameComponent_Revenge.Instance;
            if (r.pending.Count > 0)
            {
                var p = r.pending[0];
                Check("revenge rolled on leaving", true, "due in " + ((p.dueTick - Find.TickManager.TicksGame) / 2500f).ToString("0.0") + " h");
                p.dueTick = Find.TickManager.TicksGame;                         // not 3-36 hours in the Lab
                p.caravan.pather.StopDead();
                p.caravan.Tile = NearTile();                                    // travelled on, away from the settlement
                Go(Step.Pending);
            }
            else if (inStep > 1500) { Check("revenge rolled on leaving", false, "rolled " + GameComponent_Revenge.Rolled + ", nothing scheduled"); Stop("noRevenge"); }
        }

        private static Map AmbushMap => Find.Maps.FirstOrDefault(m => m.Parent != null && m.Parent.def == WorldObjectDefOf.Ambush);

        private static void LookForAmbush()
        {
            Map m = AmbushMap;
            if (m == null) return;
            var foes = m.mapPawns.SpawnedPawnsInFaction(Enemy);
            Check("ambush by the wronged faction", foes.Count > 0, foes.Count + " of " + Enemy.def.defName + ", ours on the map " + Ours(m).Count + " | " + Ambush.LastWhy);
            Check("ambush lord", foes.Any(p => p.GetLord()?.LordJob is LordJob_HSKTAI_Ambush), foes.Select(p => p.GetLord()?.LordJob?.GetType().Name ?? "none").Distinct().ToCommaList());
            string line = "HSKTAI_RevengeLine".Translate("", "Lab target").Resolve().Trim();
            string tail = line.Substring(line.IndexOf("Lab target", StringComparison.Ordinal));
            bool told = Find.LetterStack.LettersListForReading.OfType<ChoiceLetter>().Any(l => l.Text.Resolve().Contains(tail));
            Check("letter says it is revenge", told, told ? "found" : "no letter with: " + tail);
            Go(Step.Ambushed);
        }

        private static void EndOfAmbush()
        {
            Map m = AmbushMap;
            result["shotsOurs"] = LabShots.PlayerShots;
            result["shotsTheirs"] = LabShots.HostileShots;
            Check("ambush fought", LabShots.HostileShots > 0, "their shots in the whole run " + LabShots.HostileShots + ", ours " + LabShots.PlayerShots + ", map still open " + (m != null));
            Stop("finished");
        }

        private static void Stop(string why)
        {
            if (step == Step.Done || step == Step.Quitting) return;
            outcome = why;
            step = Step.Done;
            frames = 0;
            try
            {
                var cfg = AILab.Config;
                result["runId"] = cfg.runId; result["scenario"] = cfg.scenario; result["seed"] = cfg.seed; result["outcome"] = outcome;
                result["passed"] = checks.Count(c => c.StartsWith("PASS")); result["failed"] = checks.Count(c => c.StartsWith("FAIL"));
                result["checks"] = checks.ToList();
                result["groupsFilled"] = Patch_GroupFill.Refilled; result["groupFillWhy"] = Patch_GroupFill.LastWhy;
                Perf.AddTo(result, Find.TickManager.TicksGame);
                Directory.CreateDirectory(cfg.outDir);
                string path = Path.Combine(cfg.outDir, cfg.runId + ".json");
#if RW16
                File.WriteAllText(path, LabJson.Write(result));
#else
                File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(result, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
#endif
                TaiLog.Lab("AI Lab result written: " + path + " outcome=" + outcome);
            }
            catch (Exception e) { TaiLog.Error("AI Lab (worldchain) result not written: " + e); }
        }
    }

    /// <summary>The Lab's own save goes to the Lab's result folder, not among the player's saves.</summary>
    [HarmonyPatch(typeof(GenFilePaths), nameof(GenFilePaths.FilePathForSavedGame))]
    public static class Patch_LabSavePath
    {
        public static void Postfix(string gameName, ref string __result)
        {
            if (gameName == GameComponent_LabWorld.SaveName && GameComponent_LabWorld.Active)
                __result = Path.Combine(AILab.Config.outDir, GameComponent_LabWorld.SaveName + ".rws");
        }
    }
}
