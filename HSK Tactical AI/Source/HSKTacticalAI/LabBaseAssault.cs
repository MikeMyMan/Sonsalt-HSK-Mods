using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimWorld;
using RimWorld.BaseGen;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// AI Lab scenario "assaultbase" (NPC base defence, playtest 2026-12-18: "the AI defenses when the player attacks their
    /// bases and other outposts ... the way they react, their defense weapons and everything else"). The other way round
    /// from every other Lab scenario: a faction settlement is generated in the middle of the test map by vanilla's own base
    /// generator ("settlement" symbol - walls, rooms, edge defences with turrets and manned mortars, its defenders under
    /// LordJob_DefendBase), and a player squad (colonyDefenders colonists, defenderTier gear) attacks it from the edge.
    ///
    /// The squad is driven by a simple script, the same every run: drafted, it advances on the base centre in bounds of
    /// 8 cells; a pawn with an enemy in range and in sight shoots it (the nearest). The run ends when every defender is
    /// down or gone ("baseTaken"), every squad member is down ("squadLost"), or at maxTicks.
    ///
    /// Results (runId.json): faction, defenders, squad size, turrets / mortars in the base, defenders and squad lost,
    /// the tick of the defenders' charge (vanilla: LordToil_DefendBase -> AssaultColony), ticks to the first loss on each
    /// side, and the defence-side counters of the mod.
    /// </summary>
    public class GameComponent_LabBaseAssault : GameComponent
    {
        public static bool Active => AILab.Active && AILab.Config.scenario == "assaultbase";

        private enum State { Waiting, Running, Done, Quitting }
        private State state = State.Waiting;
        private Map map;
        private Faction enemy;
        private IntVec3 baseCenter;
        private readonly List<Pawn> squad = new List<Pawn>();
        private readonly List<Pawn> defenders = new List<Pawn>();
        private readonly List<string> falls = new List<string>(), archerLog = new List<string>();
        private void Fell(string s) { falls.Add(s); TaiLog.Lab("assaultbase defender " + s); }
        private readonly HashSet<Pawn> fell = new HashSet<Pawn>();
        private readonly Dictionary<Pawn, string> fellWith = new Dictionary<Pawn, string>();
        private int startTick, chargeTick = -1, firstDefenderDown = -1, firstSquadDown = -1, doneFrames;
        private string outcome = "", notes = "";
        private int turrets, mortars, stalled, powered, unpowered, shot, shotAt = 120, gunsHugging;
        private readonly HashSet<Pawn> fired = new HashSet<Pawn>();

        public GameComponent_LabBaseAssault(Game game) { }

        public override void GameComponentUpdate()
        {
            if (!Active || Current.ProgramState != ProgramState.Playing) return;
            var ws = Find.WindowStack;
            if (ws != null) foreach (Window w in ws.Windows.ToList()) if (w.forcePause || w.absorbInputAroundWindow) ws.TryRemove(w, false);
            // one picture of the base (the game window only) once it stands: <runId>.png beside the result
            if (state == State.Running && shot >= 0 && Find.TickManager.TicksGame - startTick >= shotAt)
            {
                if (shot == 0)
                {
                    foreach (Window w in Find.WindowStack.Windows.ToList()) Find.WindowStack.TryRemove(w, false);   // the debug log and the like
                    map.fogGrid.ClearAllFog();
                    Find.CameraDriver.SetRootPosAndSize(baseCenter.ToVector3Shifted(), 30f);
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                }
                if (++shot == 20)
                {
                    try { Directory.CreateDirectory(AILab.Config.outDir); ScreenCapture.CaptureScreenshot(Path.Combine(AILab.Config.outDir, AILab.Config.runId + (shotAt > 120 ? "_fight" : "") + ".png")); }
                    catch (Exception e) { TaiLog.Error("AI Lab (assaultbase) screenshot: " + e.Message); }
                }
                if (shot >= 40) { if (shotAt == 120) { shotAt = 2400; shot = 0; Find.TickManager.CurTimeSpeed = TimeSpeed.Ultrafast; } else shot = -1; }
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
                switch (state)
                {
                    case State.Waiting:
                        map = Find.CurrentMap;
                        if (map == null || now < 120) return;
                        Build();
                        startTick = now;
                        state = State.Running;
                        return;
                    case State.Running:
                        if (now % 60 != 0) return;
                        Observe(now);
                        if (now % 120 == 0) DriveSquad();
                if ((now - startTick) % 2000 == 0 && squad.Count > 0)
                {
                    var up = squad.Where(p => p.Spawned && !p.Downed && !p.Dead).ToList();
                    TaiLog.Lab("assaultbase shots t=" + (now - startTick) + ": squad " + LabShots.PlayerShots + ", defenders " + LabShots.HostileShots + " | squad: " + LabShots.Readout(squad));
                    if (enemy != null) TaiLog.Lab("assaultbase guns t=" + (now - startTick) + ": " + CrewKeeper.Readout(map, enemy));
                    TaiLog.Lab("assaultbase t=" + (now - startTick) + ": squad " + up.Count + " up, mean dist to base " + (up.Count > 0 ? up.Average(p => p.Position.DistanceTo(baseCenter)).ToString("0") : "-")
                               + ", jobs " + string.Join(",", up.Select(p => p.CurJobDef?.defName ?? "none").GroupBy(x => x).Select(g => g.Key + "x" + g.Count()))
                               + "; defenders up " + defenders.Count(d => !Out(d)) + ", posts " + DefencePosts.Assigned + ", recalled " + DefencePosts.Recalled);
                }
                        if (defenders.Count > 0 && defenders.All(Out)) Finish("baseTaken");
                        else if (squad.Count > 0 && squad.All(p => p.Dead || p.Downed)) Finish("squadLost");
                        else if (now - startTick > AILab.Config.maxTicks) Finish("timeout");
                        return;
                }
            }
            catch (Exception e) { TaiLog.Error("AI Lab (assaultbase) error: " + e); Finish("labError"); }
        }

        private static bool Out(Pawn p) => p.Dead || p.Downed || !p.Spawned || p.MapHeld == null;

        // ---------------- setup ----------------

        private void Build()
        {
            var cfg = AILab.Config;
            GameComponent_AILab.ApplyVariantStatic(cfg);   // -Settings: this run's setting overrides
            enemy = PickFaction(cfg.faction);
            if (enemy == null) { Finish("noFaction"); return; }
            notes += "faction=" + enemy.def.defName + " (" + enemy.def.techLevel + ") ";
            // clear the middle, then the settlement as GenStep_Settlement makes it
            baseCenter = map.Center;
            int size = Mathf.Clamp(cfg.baseSize, 24, 60);
            var rect = CellRect.CenteredOn(baseCenter, size / 2).ClipInsideMap(map);
            // the squad first, out at the edge, before the base is built: the quicktest colonists start near the centre, and
            // one left there ended up inside the enemy camp (playtest 2026-12-18)
            // same seed, same side of the base and same squad: runs with and without a setting can be compared fight by fight
            Rand.PushState(cfg.seed * 6151 + 7);
            try { BuildSquad(cfg); } finally { Rand.PopState(); }
            foreach (IntVec3 c in rect.ExpandedBy(4).ClipInsideMap(map))
                foreach (Thing t in c.GetThingList(map).ToList())
                    if (!(t is Pawn) && t.def.destroyable && !t.Destroyed) t.Destroy(DestroyMode.Vanish);
            Rand.PushState(cfg.seed * 7741 + 3);
            try
            {
                BaseGen.globalSettings.map = map;
                BaseGen.globalSettings.minBuildings = 1;
                BaseGen.globalSettings.minBarracks = 1;
                var rp = new ResolveParams { rect = rect, faction = enemy, settlementPawnGroupPoints = cfg.points };
                BaseGen.symbolStack.Push("settlement", rp);
                BaseGen.Generate();
                // a real base map runs GenStep_Power (SettlementPower) after the settlement: generators, batteries and
                // conduits to every power user. The Lab builds the base itself, so it runs it too (playtest: "the base
                // has batteries but many items no electricity").
                new GenStep_Power().Generate(map, default(GenStepParams));
            }
            finally { Rand.PopState(); }
            foreach (Pawn p in map.mapPawns.SpawnedPawnsInFaction(enemy)) if (p.RaceProps.Humanlike || p.RaceProps.IsMechanoid) defenders.Add(p);
            foreach (Building b in map.listerBuildings.allBuildingsNonColonist.Where(b => b.Faction == enemy))
            {
                if (!(b is Building_Turret t)) continue;
                if (t.def.building?.IsMortar == true) mortars++; else turrets++;
            }
            var users = map.listerBuildings.allBuildingsNonColonist.Where(b => b.Faction == enemy).Select(b => b.TryGetComp<CompPowerTrader>()).Where(c => c != null).ToList();
            powered = users.Count(c => c.PowerOn); unpowered = users.Count - powered;
            notes += "powered=" + powered + "/" + users.Count + " ";
            int hugging = 0;
            foreach (Building b in map.listerBuildings.allBuildingsNonColonist.Where(x => x.Faction == enemy && x is Building_Turret))
                foreach (IntVec3 x in b.OccupiedRect().ExpandedBy(1).EdgeCells)
                    if (x.InBounds(map) && x.GetEdifice(map) is Building e && e != b && e.def != ThingDefOf.Sandbags && e.def.passability == Traversability.Impassable) { hugging++; notes += "hug:" + b.def.defName + "@" + b.Position + " "; break; }
            gunsHugging = hugging;
            notes += "defenders=" + defenders.Count + " turrets=" + turrets + " mortars=" + mortars + " rect=" + rect + " ";
            int inside = squad.Count(p => p.Spawned && rect.ExpandedBy(10).Contains(p.Position));
            if (inside > 0) notes += "SQUAD-IN-BASE=" + inside + " ";
        }

        private Faction PickFaction(string name)
        {
            if (!string.IsNullOrEmpty(name))
            {
                var f = Find.FactionManager.AllFactions.FirstOrDefault(x => x.def.defName == name && !x.IsPlayer);
                if (f != null) return f;
            }
            return Find.FactionManager.AllFactions.Where(f => !f.IsPlayer && !f.Hidden && f.HostileTo(Faction.OfPlayer) && f.def.humanlikeFaction)
                       .OrderBy(f => f.loadID).FirstOrDefault();
        }

        private void BuildSquad(LabConfig cfg)
        {
            int n = Math.Max(1, cfg.colonyDefenders);
            IntVec3 ground = CellFinder.StandableCellNear(baseCenter, map, 25f);
            if (!ground.IsValid) ground = baseCenter;
            IntVec3 edge = CellFinder.TryFindRandomEdgeCellWith(c => c.Standable(map) && !c.Fogged(map) && map.reachability.CanReach(c, ground, PathEndMode.OnCell, TraverseMode.PassDoors, Danger.Deadly), map, 0f, out IntVec3 e) ? e
                         // the middle has no way to the edge (river, mountain): as far out as it goes, never in the middle of the base
                         : map.AllCells.Where(c => c.DistanceTo(baseCenter) >= 60f && c.DistanceTo(baseCenter) <= 110f && c.Standable(map)).InRandomOrder().Take(400).FirstOrDefault(c => map.reachability.CanReach(c, ground, PathEndMode.OnCell, TraverseMode.PassDoors, Danger.Deadly));
            if (edge == default) { notes += "NO-WAY-IN "; edge = CellFinder.RandomEdgeCell(map); }
            // only colonists who can fight: one who cannot do violence drops his gun (readout: 3 of 12 with "no gun")
            var existing = map.mapPawns.FreeColonistsSpawned.Where(c => !c.WorkTagIsDisabled(WorkTags.Violent)).ToList();
            foreach (Pawn idle in map.mapPawns.FreeColonistsSpawned.Where(c => c.WorkTagIsDisabled(WorkTags.Violent)).ToList()) idle.DeSpawn();
            // colonists beyond the squad size and the colony's animals leave the map: nobody of ours stays near the centre
            foreach (Pawn extra in existing.Skip(n).ToList()) extra.DeSpawn();
            foreach (Pawn pet in map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Where(x => !x.RaceProps.Humanlike).ToList()) pet.DeSpawn();
            for (int i = 0; i < n; i++)
            {
                Pawn p = i < existing.Count ? existing[i] : PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, mustBeCapableOfViolence: true));
                if (p.Spawned) { p.jobs?.StopAll(); p.DeSpawn(); }   // moved, not teleported mid-path
                GenSpawn.Spawn(p, CellFinder.RandomClosewalkCellNear(edge, map, 6), map);
                Arm(p, cfg.defenderTier, i);
                squad.Add(p);
            }
            notes += "squad=" + squad.Count + " at " + edge + " tier=" + (cfg.defenderTier ?? "") + " ";
        }

        private static readonly Dictionary<string, (string[] guns, string[] apparel)> Kit = new Dictionary<string, (string[], string[])>(StringComparer.OrdinalIgnoreCase)
        {
            ["medieval"] = (new[] { "Bow_Great", "Bow_Recurve" }, new string[0]),
            ["industrial"] = (new[] { "Gun_AssaultRifle", "Gun_BoltActionRifle" }, new[] { "Apparel_FlakVest", "Apparel_FlakPants", "Apparel_AdvancedHelmet" }),
            ["spacer"] = (new[] { "Gun_ChargeRifle", "Gun_AssaultRifle" }, new[] { "Apparel_PowerArmor", "Apparel_PowerArmorHelmet" }),
        };

        internal static void ArmForLab(Pawn p, string tier, int index) => Arm(p, tier, index);
        private static void Arm(Pawn p, string tier, int index)
        {
            if (!Kit.TryGetValue(string.IsNullOrEmpty(tier) ? "industrial" : tier, out var kit)) kit = Kit["industrial"];
            // a mixed squad of the tier's own guns (playtest: "they all have the exact same weapon ... different units should have
            // different weapons"): riflemen, a machine gunner, a marksman, a close-quarters man, in turn; the kit list is the fallback
            ThingDef gun = PickGun(tier, index) ?? kit.guns.Select(n => DefDatabase<ThingDef>.GetNamedSilentFail(n)).FirstOrDefault(d => d != null);
            if (gun != null)
            {
                p.equipment?.DestroyAllEquipment();
                var g = (ThingWithComps)ThingMaker.MakeThing(gun, gun.MadeFromStuff ? GenStuff.DefaultStuffFor(gun) : null);
                p.equipment?.AddEquipment(g);
                GameComponent_AILab.GiveCEAmmo(p, g, Math.Max(120, MagSize(gun) * 6));   // six magazines
            }
            foreach (string a in kit.apparel)
            {
                ThingDef ad = DefDatabase<ThingDef>.GetNamedSilentFail(a);
                if (ad == null || p.apparel == null) continue;
                var ap = (Apparel)ThingMaker.MakeThing(ad, ad.MadeFromStuff ? GenStuff.DefaultStuffFor(ad) : null);
                if (ApparelUtility.HasPartsToWear(p, ad)) p.apparel.Wear(ap, false);
            }
            var shoot = p.skills?.GetSkill(SkillDefOf.Shooting);
            if (shoot != null && !shoot.TotallyDisabled) shoot.Level = Math.Max(shoot.Level, 10);
        }

        private static readonly Dictionary<TechLevel, Dictionary<string, List<ThingDef>>> pools = new Dictionary<TechLevel, Dictionary<string, List<ThingDef>>>();
        private static readonly string[] roleOrder = { "rifle", "rifle", "mg", "marksman", "cqb", "rifle" };

        private static int MagSize(ThingDef gun)
        {
            var props = gun.comps?.FirstOrDefault(c => c.GetType().Name == "CompProperties_AmmoUser");
            object m = props?.GetType().GetField("magazineSize")?.GetValue(props);
            return m == null ? 0 : Convert.ToInt32(m);
        }

        /// <summary>The tier's ordinary guns by role (no launchers, grenades, flamers, unique or relic weapons), one per pawn in turn.</summary>
        private static ThingDef PickGun(string tier, int index)
        {
            TechLevel tl = string.Equals(tier, "spacer", StringComparison.OrdinalIgnoreCase) ? TechLevel.Spacer
                         : string.Equals(tier, "medieval", StringComparison.OrdinalIgnoreCase) ? TechLevel.Medieval : TechLevel.Industrial;
            if (!pools.TryGetValue(tl, out var pool))
            {
                pool = new Dictionary<string, List<ThingDef>> { ["rifle"] = new List<ThingDef>(), ["mg"] = new List<ThingDef>(), ["marksman"] = new List<ThingDef>(), ["cqb"] = new List<ThingDef>() };
                string[] bad = { "Grenade", "Launcher", "Rocket", "RPG", "Mortar", "Flame", "Incendiary", "Unique", "Relic", "Turret", "Inferno", "Doomsday", "Triple" };
                foreach (ThingDef d in DefDatabase<ThingDef>.AllDefs)
                {
                    if (!d.IsRangedWeapon || d.techLevel != tl || d.destroyOnDrop || d.Verbs.NullOrEmpty() || d.weaponTags.NullOrEmpty()) continue;
                    if (bad.Any(b => d.defName.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                    if (tl >= TechLevel.Industrial && MagSize(d) <= 0) continue;   // CE guns with a magazine only
                    VerbProperties v = d.Verbs[0];
                    if (v.defaultProjectile?.projectile?.explosionRadius > 0f) continue;
                    float mass = d.GetStatValueAbstract(StatDefOf.Mass);
                    string role = v.burstShotCount >= 6 && mass >= 6f ? "mg" : v.range >= 50f && v.burstShotCount <= 1 ? "marksman" : v.range <= 22f ? "cqb" : "rifle";
                    pool[role].Add(d);
                }
                pools[tl] = pool;
            }
            string want = roleOrder[index % roleOrder.Length];
            var list = pool[want].Count > 0 ? pool[want] : pool["rifle"].Count > 0 ? pool["rifle"] : pool.Values.SelectMany(x => x).ToList();
            if (list.Count == 0) return null;
            return list[Rand.RangeSeeded(0, list.Count, AILab.Config.seed * 977 + index * 31)];
        }
        /// <summary>CE: a magazine's worth of the gun's first ammo, several times over, in the pack.</summary>
        private static void LabAmmo(Pawn p, ThingWithComps gun)
        {
            ThingDef ammo = Launchers.TurretAmmo(gun.def, out int mag);
            if (ammo == null || p.inventory?.innerContainer == null) return;
            Thing t = ThingMaker.MakeThing(ammo);
            t.stackCount = Mathf.Min(ammo.stackLimit, Math.Max(30, mag * 6));
            p.inventory.innerContainer.TryAdd(t);
        }

        // ---------------- the squad's script ----------------

        private void DriveSquad()
        {
            foreach (Pawn p in squad)
            {
                if (p.Dead || p.Downed || !p.Spawned || p.drafter == null) continue;
                if (!p.Drafted) p.drafter.Drafted = true;
                if (p.CurJobDef == JobDefOf.AttackStatic || p.stances?.curStance is Stance_Busy) continue;
                if (p.CurJobDef?.defName.IndexOf("Reload", StringComparison.OrdinalIgnoreCase) >= 0) continue;   // never cut a reload short
                if (TryReload(p)) continue;
                Verb v = p.equipment?.PrimaryEq?.PrimaryVerb;
                Pawn target = null;
                if (v != null && !v.IsMeleeAttack)
                {
                    // fire and move: shoot at anything in 85% of the gun's range, but every other turn move on instead - a squad
                    // that only fired inside 28 cells was shot down on the way in (industrial squad: 4 shots), one that fired
                    // at full range sniped forever and never closed
                    float range = v.verbProps.range * 0.85f;
                    bool moveTurn = fired.Contains(p);
                    if (moveTurn) { fired.Remove(p); range = 0f; } else fired.Add(p);
                    target = defenders.Where(d => !Out(d) && d.Position.DistanceTo(p.Position) <= range && GenSight.LineOfSight(p.Position, d.Position, map, true))
                                      .OrderBy(d => d.Position.DistanceToSquared(p.Position)).FirstOrDefault();
                }
                if (target != null)
                {
                    Job shoot = JobMaker.MakeJob(JobDefOf.AttackStatic, target);
                    shoot.maxNumStaticAttacks = 3;
                    shoot.endIfCantShootTargetFromCurPos = true;
                    p.jobs.TryTakeOrderedJob(shoot);
                    continue;
                }
                if (p.CurJobDef == JobDefOf.Goto && p.pather.Moving) continue;
                IntVec3 goal = defenders.Where(d => !Out(d)).OrderBy(d => d.Position.DistanceToSquared(p.Position)).Select(d => d.Position).DefaultIfEmpty(baseCenter).First();
                Vector3 dir = (goal - p.Position).ToVector3();
                IntVec3 step = dir.magnitude <= 8f ? goal : (p.Position.ToVector3Shifted() + dir.normalized * 8f).ToIntVec3();
                // bound from cover to cover, like a player: of the cells within 3 of the next bound, one with cover towards the
                // nearest defender, not taken by a squad mate
                IntVec3 coverFrom = goal;
                IntVec3 covered = GenRadial.RadialCellsAround(step, 3f, true)
                    .Where(c => c.InBounds(map) && c.Standable(map) && c.GetFirstPawn(map) == null && JobGiver_HSKTAI_Support.HasCover(c, coverFrom, map))
                    .OrderBy(c => c.DistanceToSquared(step)).FirstOrDefault();
                step = covered.IsValid && covered != default ? covered : CellFinder.StandableCellNear(step, map, 3f);
                if (step.IsValid && p.CanReach(step, PathEndMode.OnCell, Danger.Deadly)) { p.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.Goto, step)); continue; }
                // walled off (their doors are shut to us): shoot the nearest door, else the nearest wall, of theirs we can see
                Building way = map.listerBuildings.allBuildingsNonColonist
                    .Where(b => b.Faction == enemy && !b.Destroyed && (b.def.IsDoor || b.def == ThingDefOf.Wall) && b.Position.DistanceTo(p.Position) <= (v?.verbProps.range ?? 20f)
                                && GenSight.LineOfSight(p.Position, b.Position, map, true))
                    .OrderBy(b => b.def.IsDoor ? 0 : 1).ThenBy(b => b.Position.DistanceToSquared(p.Position)).FirstOrDefault();
                if (way != null) { Job hit = JobMaker.MakeJob(v != null && !v.IsMeleeAttack ? JobDefOf.AttackStatic : JobDefOf.AttackMelee, way); hit.maxNumStaticAttacks = 5; p.jobs.TryTakeOrderedJob(hit); stalled++; continue; }
                // nothing in sight: walk to the nearest reachable cell toward the goal
                IntVec3 near = CellFinder.StandableCellNear(goal, map, 12f, c => p.CanReach(c, PathEndMode.OnCell, Danger.Deadly));
                if (near.IsValid) p.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.Goto, near));
            }
        }

        /// <summary>An empty CE magazine with ammo in the pack: start CE's own reload (the script's orders kept cutting it off).</summary>
        private static bool TryReload(Pawn p)
        {
            ThingWithComps gun = p.equipment?.Primary;
            if (gun == null) return false;
            foreach (var comp in gun.AllComps)
            {
                if (comp.GetType().Name != "CompAmmoUser") continue;
                object cur = comp.GetType().GetProperty("CurMagCount")?.GetValue(comp);
                if (cur == null || Convert.ToInt32(cur) > 0) return false;
                comp.GetType().GetMethod("TryStartReload")?.Invoke(comp, null);
                return p.CurJobDef?.defName.IndexOf("Reload", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            return false;
        }

        // ---------------- measuring ----------------

        private void Observe(int now)
        {
            foreach (Pawn d in defenders)
                if (Out(d) && fell.Add(d))
                    Fell("t=" + (now - startTick) + ": " + d.LabelShort + " (" + d.kindDef.defName + ", " + (fellWith.TryGetValue(d, out string w) ? w : "?") + ") " + (d.Dead ? "dead" : d.Downed ? "down" : "gone") + ", nearest attacker " + squad.Where(p => p.Spawned && !p.Downed && !p.Dead).Select(p => p.Position.DistanceTo(d.PositionHeld)).DefaultIfEmpty(-1f).Min().ToString("0"));
                else if (!Out(d)) fellWith[d] = (d.equipment?.Primary?.def.defName ?? "no weapon") + ", at " + d.Position + ", " + (d.GetLord()?.LordJob is LordJob_ManTurrets ? "gunner" : d.mindState.duty == null ? "no duty" : d.mindState.duty.def.defName + " " + d.mindState.duty.focus.Cell + " r" + d.mindState.duty.radius.ToString("0.0")) + ", " + (d.CurJobDef?.defName ?? "idle");
            // what the archers do while attackers are near (runId.json: archers)
            if ((now - startTick) % 600 == 0)
            {
                var near = squad.Where(p => p.Spawned && !p.Downed && !p.Dead).ToList();
                foreach (Pawn d in defenders.Where(x => !Out(x) && !TownWall.Melee(x)))
                {
                    float r = d.equipment.PrimaryEq.PrimaryVerb.verbProps.range;
                    Pawn a = near.OrderBy(x => x.Position.DistanceToSquared(d.Position)).FirstOrDefault();
                    if (a == null || a.Position.DistanceTo(d.Position) > 60f) continue;
                    archerLog.Add("t" + (now - startTick) + " " + d.LabelShort + " " + d.equipment.Primary.def.defName + " r" + r.ToString("0") + " at " + d.Position + " duty " + (d.mindState.duty == null ? "none" : d.mindState.duty.focus.Cell + "/" + d.mindState.duty.radius.ToString("0.0")) + " " + (d.CurJobDef?.defName ?? "idle")
                                  + (d.InMentalState ? " " + d.MentalStateDef.defName : "") + (d.GetLord() == null ? " no lord" : "") + " near " + a.Position.DistanceTo(d.Position).ToString("0") + (GenSight.LineOfSight(d.Position, a.Position, map, true) ? " sees" : " blind") + " inReach " + near.Count(x => x.Position.DistanceTo(d.Position) <= r) + " seen " + near.Count(x => x.Position.DistanceTo(d.Position) <= r && GenSight.LineOfSight(d.Position, x.Position, map, true))
                                  + " supp " + Suppression.Level(d).ToString("0.0"));
                }
            }
            if (firstDefenderDown < 0 && defenders.Any(Out)) firstDefenderDown = now - startTick;
            if (firstSquadDown < 0 && squad.Any(p => p.Dead || p.Downed)) firstSquadDown = now - startTick;
            if (chargeTick < 0)
            {
                Lord l = defenders.Select(d => d.GetLord()).FirstOrDefault(x => x != null);
                if (l != null && l.CurLordToil is LordToil_AssaultColony) chargeTick = now - startTick;
            }
        }

        private void Finish(string why)
        {
            if (state == State.Done || state == State.Quitting) return;
            outcome = why;
            state = State.Done;
            try { Write(); } catch (Exception e) { TaiLog.Error("AI Lab (assaultbase) result not written: " + e); }
        }

        private void Write()
        {
            var cfg = AILab.Config;
            var r = new Dictionary<string, object>
            {
                ["runId"] = cfg.runId,
                ["scenario"] = cfg.scenario,
                ["seed"] = cfg.seed,
                ["outcome"] = outcome,
                ["ticks"] = Find.TickManager.TicksGame - startTick,
                ["faction"] = enemy?.def.defName ?? "",
                ["techLevel"] = enemy?.def.techLevel.ToString() ?? "",
                ["defenders"] = defenders.Count,
                ["defendersDown"] = defenders.Count(Out),
                ["defendersDead"] = defenders.Count(p => p.Dead),
                ["squad"] = squad.Count,
                ["squadDown"] = squad.Count(p => p.Dead || p.Downed),
                ["squadDead"] = squad.Count(p => p.Dead),
                ["turrets"] = turrets,
                ["mortars"] = mortars,
                ["defendersChargeTick"] = chargeTick,
                ["ticksToFirstDefenderDown"] = firstDefenderDown,
                ["ticksToFirstSquadDown"] = firstSquadDown,
                ["fortify"] = BaseFortify.LastWhy,
                ["bareOutposts"] = BaseFortify.Bare,
                ["trapsSpotted"] = TrapConcealment.Spotted,
                ["trapDrawsSkipped"] = TrapConcealment.DrawSkips,
                ["trapsStillHidden"] = map.listerBuildings.allBuildingsNonColonist.Count(b => TrapConcealment.Hidden(b)),
                ["baseKind"] = BaseFortify.LastKind,
                ["edgeTurretsMoved"] = BaseFortify.EdgeTurretsMoved,
                ["fortifyCrews"] = BaseFortify.Crews,
                ["crewsReplaced"] = CrewKeeper.Replaced,
                ["gunsLoadedAtStart"] = CrewKeeper.Loaded,
                ["gunReloads"] = CrewKeeper.Reloads,
                ["squadShots"] = LabShots.PlayerShots,
                ["gunsAgainstWalls"] = gunsHugging,
                ["defenderShots"] = LabShots.HostileShots,
                ["defenderProneEvents"] = Posture.DefenderProneEvents,
                ["proneEventsAll"] = Posture.ProneEvents,
                ["ammoStacksPlaced"] = BaseFortify.AmmoStacks,
                ["crewNoneInReach"] = CrewKeeper.NoCrew,
                ["crewCapHit"] = CrewKeeper.CapHit,
                ["gunsAtEnd"] = enemy != null ? CrewKeeper.Readout(map, enemy) : "",
                ["postsAssigned"] = DefencePosts.Assigned,
                ["sortiesRecalled"] = DefencePosts.Recalled,
                ["keepFalls"] = DefenceLayers.KeepFalls,
                ["reinforceCalls"] = DefenceLayers.ReinforceCalls,
                ["reinforcePawns"] = DefenceLayers.ReinforcePawns,
                ["evacuations"] = DefenceLayers.Evacuations,
                ["scorched"] = DefenceLayers.Scorched,
                ["scorchFires"] = DefenceLayers.ScorchFires,
                ["scorchWrecked"] = DefenceLayers.ScorchWrecked,
                ["layersWhy"] = DefenceLayers.LastWhy,
                ["postsWhy"] = DefencePosts.LastWhy,
                ["falls"] = falls, ["archers"] = archerLog,
                ["townWall"] = TownWall.LastWhy, ["rearmed"] = TownWall.Rearmed,
                ["defenceHeld"] = DefenceHold.Held,
                ["defenceCounterattacks"] = DefenceHold.Counterattacks,
                ["defenceLastWhy"] = DefenceHold.LastWhy,
                ["squadBreachOrders"] = stalled,
                ["poweredAtStart"] = powered,
                ["unpoweredAtStart"] = unpowered,
                ["notes"] = notes,
            };
            foreach (var kv in LabMortarAim.Result()) r[kv.Key] = kv.Value;
            r["groupsFilled"] = Patch_GroupFill.Refilled; r["groupFillWhy"] = Patch_GroupFill.LastWhy;
            Perf.AddTo(r, Find.TickManager.TicksGame - startTick);
            r["drawBench"] = PerfHooks.DrawBench(map); r["quickSuppression"] = Patch_RealSuppression.QuickAdds; r["groupsTrickled"] = GroupTrickle.Groups; r["groupsDropped"] = GroupTrickle.Dropped; r["pawnsOnMap"] = map.mapPawns.AllPawnsSpawnedCount;
            Directory.CreateDirectory(cfg.outDir);
            string path = Path.Combine(cfg.outDir, cfg.runId + ".json");
#if RW16
            File.WriteAllText(path, LabJson.Write(r));
#else
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(r, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
#endif
            TaiLog.Lab("AI Lab result written: " + path + " outcome=" + outcome);
        }
    }
}
