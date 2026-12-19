using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// AI Lab scenario "caravanambush" (ailab/plan_ambush.md): a caravan (colonyDefenders colonists with defenderTier gear,
    /// two pack animals) stands on the Lab map, and an enemy combat group (the faction, points) is laid in ambush around it
    /// by the same code as a real caravan ambush (Ambush.Setup) - type and scout result forced by -Extra ambushType /
    /// ambushDetected, or rolled. The caravan fights from where it stands (drafted colonists fire on their own). The run
    /// ends when the caravan is broken (all colonists down), the ambush is beaten or gone, or at maxTicks.
    /// The Lab map is a home map; real ambushes only ever happen on caravan maps.
    /// </summary>
    public class GameComponent_LabAmbush : GameComponent
    {
        public static bool Active => AILab.Active && AILab.Config.scenario == "caravanambush";
        private enum State { Waiting, Running, Done, Quitting }
        private State state = State.Waiting;
        private Map map;
        private Faction enemy;
        private readonly List<Pawn> caravan = new List<Pawn>();
        private List<Pawn> ambushers = new List<Pawn>();
        private int startTick, firstCaravanDown = -1, doneFrames, shot;
        private string outcome = "", notes = "";

        public GameComponent_LabAmbush(Game game) { }

        public override void GameComponentUpdate()
        {
            if (!Active || Current.ProgramState != ProgramState.Playing) return;
            var ws = Find.WindowStack;
            if (ws != null) foreach (Window w in ws.Windows.ToList()) if (w.forcePause || w.absorbInputAroundWindow) ws.TryRemove(w, false);
            if (state == State.Running && shot >= 0 && Find.TickManager.TicksGame - startTick >= 30)
            {
                // one picture of the ambush as it is sprung: <runId>.png
                if (shot == 0)
                {
                    foreach (Window w in Find.WindowStack.Windows.ToList()) Find.WindowStack.TryRemove(w, false);
                    map.fogGrid.ClearAllFog();
                    IntVec3 c = caravan.FirstOrDefault()?.Position ?? map.Center;
                    Find.CameraDriver.SetRootPosAndSize(c.ToVector3Shifted(), 36f);
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                }
                if (++shot == 20)
                {
                    try { Directory.CreateDirectory(AILab.Config.outDir); ScreenCapture.CaptureScreenshot(Path.Combine(AILab.Config.outDir, AILab.Config.runId + ".png")); }
                    catch (Exception e) { TaiLog.Error("AI Lab (caravanambush) screenshot: " + e.Message); }
                }
                if (shot >= 40) { shot = -1; Find.TickManager.CurTimeSpeed = TimeSpeed.Ultrafast; }
                return;
            }
            if (state == State.Running && Find.TickManager.CurTimeSpeed != TimeSpeed.Ultrafast) Find.TickManager.CurTimeSpeed = TimeSpeed.Ultrafast;
            if (state == State.Waiting && Find.TickManager.Paused) Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;
            if (state == State.Done && AILab.Config.quitWhenDone && ++doneFrames > 30)
            {
                state = State.Quitting;
                if (AILab.AdvanceBatch()) { GenScene.GoToMainMenu(); return; }
                Root.Shutdown();
            }
        }

        public override void GameComponentTick()
        {
            if (!Active) return;
            try
            {
                int now = Find.TickManager.TicksGame;
                if (state == State.Waiting)
                {
                    map = Find.CurrentMap;
                    if (map == null || now < 120) return;
                    if (string.Equals(AILab.Config.ambushType, "Night", StringComparison.OrdinalIgnoreCase))
                        Find.TickManager.DebugSetTicksGame(now + ((23 - GenLocalDate.HourOfDay(map) + 24) % 24) * GenDate.TicksPerHour);   // 23:00, so it is a night ambush
                    Build();
                    startTick = now = Find.TickManager.TicksGame;
                    if (state == State.Waiting) state = State.Running;
                    return;
                }
                if (state != State.Running || now % 60 != 0) return;
                // what each ambusher is doing in the first 20 seconds and then every 1000 ticks: a silent ambush must be traceable
                if (now - startTick <= 1200 ? (now - startTick) % 180 < 60 : (now - startTick) % 1020 < 60) TaiLog.Lab("ambush t=" + (now - startTick) + " shots theirs " + LabShots.HostileShots + " ours " + LabShots.PlayerShots + " | " + string.Join(" | ", ambushers.Where(p => p.Spawned && !p.Dead).Select(State1)));
                if (firstCaravanDown < 0 && caravan.Any(p => p.Dead || p.Downed)) firstCaravanDown = now - startTick;
                bool caravanOut = caravan.All(p => p.Dead || p.Downed);
                bool ambushOut = ambushers.All(p => p.Dead || p.Downed || !p.Spawned);
                if (caravanOut) Finish("caravanBroken");
                else if (ambushOut) Finish("ambushBeaten");
                else if (now - startTick > AILab.Config.maxTicks) Finish("timeout");
            }
            catch (Exception e) { TaiLog.Error("AI Lab (caravanambush) error: " + e); Finish("labError"); }
        }

        private void Build()
        {
            var cfg = AILab.Config;
            GameComponent_AILab.ApplyVariantStatic(cfg);
            enemy = Find.FactionManager.AllFactions.FirstOrDefault(x => x.def.defName == cfg.faction && !x.IsPlayer)
                    ?? Find.FactionManager.AllFactions.Where(x => !x.IsPlayer && !x.Hidden && x.HostileTo(Faction.OfPlayer) && x.def.humanlikeFaction).OrderBy(x => x.loadID).FirstOrDefault();
            if (enemy == null) { Finish("noFaction"); return; }
            // the caravan at the map centre: fighters only, extra colonists and animals off the map, two pack animals
            IntVec3 at = map.Center;
            int n = Math.Max(1, cfg.colonyDefenders);
            var existing = map.mapPawns.FreeColonistsSpawned.Where(c => !c.WorkTagIsDisabled(WorkTags.Violent)).ToList();
            foreach (Pawn x in map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).ToList()) if (!existing.Take(n).Contains(x)) x.DeSpawn();
            for (int i = 0; i < n; i++)
            {
                Pawn p = i < existing.Count ? existing[i] : PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, mustBeCapableOfViolence: true));
                if (p.Spawned) { p.jobs?.StopAll(); p.DeSpawn(); }
                GenSpawn.Spawn(p, CellFinder.RandomClosewalkCellNear(at, map, 4), map);
                GameComponent_LabBaseAssault.ArmForLab(p, cfg.defenderTier, i);
                if (p.drafter != null) p.drafter.Drafted = true;
                if (i == 0) { Thing silver = ThingMaker.MakeThing(ThingDefOf.Silver); silver.stackCount = 600; p.inventory?.innerContainer.TryAdd(silver); }   // for a toll
                caravan.Add(p);
            }
            PawnKindDef muffalo = DefDatabase<PawnKindDef>.GetNamedSilentFail("Muffalo");
            if (muffalo != null) for (int i = 0; i < 2; i++) GenSpawn.Spawn(PawnGenerator.GeneratePawn(muffalo, Faction.OfPlayer), CellFinder.RandomClosewalkCellNear(at, map, 4), map);
            // the ambush group as vanilla's ambush makes it
            var parms = new PawnGroupMakerParms { groupKind = PawnGroupKindDefOf.Combat, faction = enemy, points = cfg.points, tile = map.Tile, generateFightersOnly = true, dontUseSingleUseRocketLaunchers = true };
            ambushers = PawnGroupMakerUtility.GeneratePawns(parms).ToList();
            // a group maker sometimes yields almost nobody for these points (Lab: 0 and 1 ambusher): roll again, up to 5 times
            for (int tries = 0; tries < 5 && ambushers.Count(p => p.RaceProps.Humanlike) < 4; tries++)
            {
                foreach (Pawn x in ambushers) Find.WorldPawns.PassToWorld(x, RimWorld.Planet.PawnDiscardDecideMode.Discard);
                ambushers = PawnGroupMakerUtility.GeneratePawns(parms).ToList();
            }
            notes += "ambushersGenerated=" + ambushers.Count + " ";
            Ambush.Type? type = null;
            if (!string.IsNullOrEmpty(cfg.ambushType) && Enum.TryParse(cfg.ambushType, true, out Ambush.Type t)) type = t;
            bool? det = cfg.ambushDetected == "yes" ? true : cfg.ambushDetected == "no" ? (bool?)false : null;
            Ambush.Setup(map, ambushers, enemy, at, type, det);
            notes += Ambush.LastWhy + " ";
        }

        private string State1(Pawn p)
        {
            Pawn foe = caravan.Where(c => c.Spawned && !c.Downed && !c.Dead).OrderBy(c => c.Position.DistanceToSquared(p.Position)).FirstOrDefault();
            Verb v = p.equipment?.PrimaryEq?.PrimaryVerb;
            float d = foe == null ? -1f : foe.Position.DistanceTo(p.Position);
            bool los = foe != null && GenSight.LineOfSight(p.Position, foe.Position, map, true);
            bool hit = foe != null && v != null && v.CanHitTarget(foe);
            return p.LabelShort + (p.Downed ? " DOWN" : "") + " duty " + (p.mindState?.duty?.def.defName ?? "-") + " target " + (p.mindState?.enemyTarget?.LabelShort ?? "none") + " foe " + d.ToString("0") + " range " + (v?.EffectiveRange ?? 0f).ToString("0")
                   + " los " + los + " canHit " + hit + " avail " + (v?.Available() ?? false) + " stance " + (p.stances?.curStance?.GetType().Name ?? "-") + " [" + LabShots.Readout(new[] { p }) + "]";
        }

        private void Finish(string why)
        {
            if (state == State.Done || state == State.Quitting) return;
            outcome = why;
            state = State.Done;
            try
            {
                var cfg = AILab.Config;
                var r = new Dictionary<string, object>
                {
                    ["runId"] = cfg.runId, ["scenario"] = cfg.scenario, ["seed"] = cfg.seed, ["outcome"] = outcome,
                    ["ticks"] = Find.TickManager.TicksGame - startTick,
                    ["faction"] = enemy?.def.defName ?? "", ["techLevel"] = enemy?.def.techLevel.ToString() ?? "",
                    ["ambushType"] = Ambush.LastType.ToString(), ["ambushDetected"] = Ambush.Detected > 0, ["iedsFired"] = Ambush.IedsFired, ["tollsPaid"] = Ambush.TollsPaid, ["decoysSprung"] = Ambush.DecoysSprung, ["glow"] = Math.Round(map.skyManager.CurSkyGlow, 2), ["lordHidden"] = ambushers.Count(p => !p.Spawned && !p.Dead),
                    ["caravan"] = caravan.Count, ["caravanDown"] = caravan.Count(p => p.Dead || p.Downed), ["caravanDead"] = caravan.Count(p => p.Dead),
                    ["ticksToFirstCaravanDown"] = firstCaravanDown,
                    ["ambushers"] = ambushers.Count, ["ambushersDown"] = ambushers.Count(p => p.Dead || p.Downed), ["ambushersLeft"] = ambushers.Count(p => !p.Dead && !p.Spawned),
                    ["caravanShots"] = LabShots.PlayerShots, ["ambushShots"] = LabShots.HostileShots,
                    ["lordToil"] = ambushers.Select(p => p.GetLord()?.CurLordToil?.GetType().Name).FirstOrDefault(x => x != null) ?? "",
                    ["notes"] = notes,
                };
                r["groupsFilled"] = Patch_GroupFill.Refilled; r["groupFillWhy"] = Patch_GroupFill.LastWhy;
                Perf.AddTo(r, Find.TickManager.TicksGame - startTick);
                Directory.CreateDirectory(cfg.outDir);
                string path = Path.Combine(cfg.outDir, cfg.runId + ".json");
#if RW16
                File.WriteAllText(path, LabJson.Write(r));
#else
                File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(r, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
#endif
                TaiLog.Lab("AI Lab result written: " + path + " outcome=" + outcome);
            }
            catch (Exception e) { TaiLog.Error("AI Lab (caravanambush) result not written: " + e); }
        }
    }
}
