using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// Anti-turret tactics (0.5.0; playtest 2026-12-17: "the AI needs tactics to beat auto turrets, such as grenades, long
    /// range or missiles, destroying the power cables"; AI Lab castle: four mini-turrets downed 16-20 raiders in every run
    /// while rifle fire silenced none - it hit their sandbags). During the approach, against every player turret that
    /// can fire and covers the plan (Outworks.PlanCells within its range + 4):
    /// 1. Explosives: a raider whose own weapon fires an explosive (launcher, grenade weapon, rocket; not mortars - those
    ///    are IndirectFire's) shoots the nearest such turret, from a cell out of fire or with cover where it can.
    /// 2. Power: up to antiTurretCutters raiders follow the turret's power line from the turret to the nearest battery or
    ///    generator on its net (breadth-first over the net's conduit cells) and break the piece of it they can walk up to
    ///    without breaching and without standing in the defenders' fire (PlanFireAt at the cell beside it). After a piece
    ///    goes, the line is traced again: a turret that reconnects to another conduit is cut again further along.
    /// The breach go signal and the walk H-hour wait while either is under way, at most antiTurretHoldTicks (Outworks.Holding).
    /// Settings: antiTurret, antiTurretCutters, antiTurretHoldTicks.
    /// </summary>
    public static class AntiTurret
    {
        public static int CutJobs, Cuts, ExplosiveJobs, Holds;
        private static readonly HashSet<Building_Turret> threatsSeen = new HashSet<Building_Turret>();

        /// <summary>Threat turrets seen this session that have no power now (AI Lab).</summary>
        public static int Depowered => threatsSeen.Count(t => t != null && !t.Destroyed && t.TryGetComp<CompPowerTrader>() is CompPowerTrader pt && !pt.PowerOn);

        /// <summary>Player turrets that can fire and cover the plan (cached per plan, 120 ticks).</summary>
        public static List<Building_Turret> Threats(Map map, AssaultPlan plan)
        {
            int now = Find.TickManager.TicksGame;
            if (plan.turretThreatsTick >= 0 && now - plan.turretThreatsTick < 120) return plan.turretThreats;
            plan.turretThreatsTick = now;
            plan.turretThreats.Clear();
            if (!TacticalAIMod.Settings.antiTurret || map == null) return plan.turretThreats;
            try
            {
                var pts = Outworks.PlanCells(plan);
                if (pts.Count == 0) return plan.turretThreats;
                foreach (Building b in map.listerBuildings.allBuildingsColonist)
                {
                    if (!(b is Building_Turret t) || !ForceEstimate.TurretReady(t)) continue;
                    float range = Outworks.Range(t);
                    if (range <= 0f) continue;
                    float r2 = (range + 4f) * (range + 4f);
                    if (!pts.Any(c => c.DistanceToSquared(t.Position) <= r2)) continue;
                    plan.turretThreats.Add(t);
                    threatsSeen.Add(t);
                }
            }
            catch (Exception e) { TaiLog.Caught("AntiTurret.Threats", e); }
            return plan.turretThreats;
        }

        public static bool Explosive(Verb verb) =>
            verb != null && !verb.IsMeleeAttack && !verb.ProjectileFliesOverhead()
            && Launchers.CurrentProjectile(verb) is ThingDef proj && (proj.projectile?.explosionRadius ?? 0f) > 0f
            && (proj.projectile.damageDef?.harmsHealth ?? false) && !Launchers.IsGasProjectile(proj);   // not gas, smoke, EMP or stun rounds

        public static int GrenadeOrders, CrewOrders, BreacherShots, SmokeOrders, BurnOrders;
        /// <summary>Lab diagnostics: why smoke / fire orders were not given (carrier busy, no target in reach, no throw position).</summary>
        public static int SmokeNoTarget, SmokeNoPos, BurnNoTarget, BurnNoPos, SmokeScreens;

        /// <summary>A covered throw position, else - when the thrower already stands within throw range - his own cell.</summary>
        private static bool OrderThrow(Pawn pawn, AssaultPlan plan, Thing item, IntVec3 aim, bool smoke)
        {
            if (Grenades.TryOrderCoveredThrow(pawn, plan, item, aim, aim, smoke)) return true;
            if (pawn.Position.DistanceTo(aim) > Grenades.Range(item)) return false;
            plan.throwOrders[pawn] = new ThrowOrder { item = item, cell = aim, from = pawn.Position, smoke = smoke, issuedTick = Find.TickManager.TicksGame };
            return true;
        }
        private static readonly Dictionary<Thing, int> smokedTick = new Dictionary<Thing, int>();

        /// <summary>An auto turret (no gunner needed): blind in blinding smoke - vanilla and CE scan with LOSBlockableByGas
        /// (CE only when the searcher is not a pawn, i.e. not a manned gun).</summary>
        private static bool AutoTurret(Building_Turret t) => t.TryGetComp<CompMannable>() == null;

        /// <summary>
        /// Smoke on the turret (playtest 2026-12-17/18: "smoke the turret, not yourself, so it is blind"; 1.7 and CE turrets
        /// scan with LOSBlockableByGas). A raider carrying a smoke grenade, inside a covering automatic turret's field (its
        /// range + 8), throws the smoke onto the turret itself - a cloud there blinds it in every direction. Out of throwing
        /// reach he first closes in to it (sprint). During the approach and the first antiTurretSmokeTicks after H-hour.
        /// Each turret again after 600 ticks; non-breachers one throw per 300 ticks per raid.
        /// </summary>
        public static Job SmokeOrder(Pawn pawn, AssaultPlan plan)
        {
            var s = TacticalAIMod.Settings;
            int now = Find.TickManager.TicksGame;
            bool window = plan.phase == PlanPhase.Approach || (plan.phase == PlanPhase.Assault && plan.hHourTick >= 0 && now - plan.hHourTick < s.antiTurretSmokeTicks);
            if (!s.antiTurret || !window || plan.throwOrders.ContainsKey(pawn)) return null;
            Thing smoke = Grenades.CarriedSmoke(pawn);
            if (smoke == null) return null;
            bool breacher = plan.breachTeam.Contains(pawn);
            float reach = Grenades.Range(smoke);
            Map map = pawn.Map;
            Building_Turret target = Threats(map, plan)
                .Where(t => AutoTurret(t) && (!smokedTick.TryGetValue(t, out int last) || now - last >= 600)
                            && t.Position.DistanceTo(pawn.Position) <= Outworks.Range(t) + 8f)
                .OrderBy(t => t.Position.DistanceToSquared(pawn.Position)).FirstOrDefault();
            if (target == null) { SmokeNoTarget++; return null; }
            if (target.Position.DistanceTo(pawn.Position) > reach)
            {
                Job go = CloseIn(pawn, target, reach);
                if (go == null) { SmokeNoPos++; return null; }
                SmokeCloseIns++;
                return go;
            }
            if (!breacher && plan.turretSmokeTick >= 0 && now - plan.turretSmokeTick < 300) return null;
            if (!OrderThrow(pawn, plan, smoke, target.Position, true)) { SmokeNoPos++; return null; }
            smokedTick[target] = now;
            plan.turretSmokeTick = now;
            SmokeOrders++;
            return null;   // thrown at once by the anti-turret node
        }

        /// <summary>A sprint to throwing distance of the turret (80 % of reach, on the line from it to the thrower).</summary>
        private static Job CloseIn(Pawn pawn, Building_Turret target, float reach)
        {
            Map map = pawn.Map;
            Vector3 dir = (pawn.Position - target.Position).ToVector3().normalized;
            IntVec3 cell = (target.Position.ToVector3Shifted() + dir * (reach * 0.8f)).ToIntVec3();
            cell = CellFinder.StandableCellNear(cell, map, 3f);
            if (!cell.IsValid || !pawn.CanReach(cell, PathEndMode.OnCell, Danger.Deadly)) return null;
            Job go = JobMaker.MakeJob(JobDefOf.Goto, cell);
            go.locomotionUrgency = LocomotionUrgency.Sprint;
            go.expiryInterval = 240;
            go.checkOverrideOnExpire = true;
            return go;
        }

        public static int SmokeCloseIns, BlindSeconds, StunSeconds, MaxSmokeCells, MinSmokeTurretDist = 999;
        private static int observedTick = -1;

        /// <summary>Lab: once a second, the covering auto turrets sitting in blinding smoke (own or adjacent cell) or stunned.</summary>
        public static void Observe(Map map, AssaultPlan plan)
        {
            int now = Find.TickManager.TicksGame;
            if (now - observedTick < 60) return;
            observedTick = now;
            foreach (var t in Threats(map, plan))
            {
                if (!AutoTurret(t)) continue;
                if (GenAdj.CellsOccupiedBy(t).Concat(GenAdj.CellsAdjacent8Way(t)).Any(c => c.InBounds(map) && c.AnyGas(map, GasType.BlindSmoke))) BlindSeconds++;
                if (Stunned(t)) StunSeconds++;
            }
            if (!AILab.Active) return;
            // Lab: is there blinding smoke anywhere, and how near the nearest turret does it get
            int n = 0;
            var turrets = Threats(map, plan).Where(AutoTurret).ToList();
            foreach (IntVec3 c in map.AllCells)
            {
                if (map.gasGrid.DensityAt(c, GasType.BlindSmoke) == 0) continue;
                n++;
                foreach (var t in turrets) { int d = (int)t.Position.DistanceTo(c); if (d < MinSmokeTurretDist) MinSmokeTurretDist = d; }
            }
            if (n > MaxSmokeCells) MaxSmokeCells = n;
        }
        /// <summary>
        /// Fire on the power line (playtest 2026-12-17): conduits burn (PowerConduit flammability 1, 80 HP; HSK's hidden and
        /// heavy conduits do not) and a burning charged battery can explode. A raider carrying a molotov or incendiary
        /// grenade throws it, from cover, at the nearest burnable piece of a covering turret's line - also a piece in the
        /// defenders' fire, which the cutters must leave alone. One order per 300 ticks per raid.
        /// </summary>
        public static void BurnOrder(Pawn pawn, AssaultPlan plan)
        {
            var s = TacticalAIMod.Settings;
            if (!s.antiTurret || plan.phase != PlanPhase.Approach || plan.throwOrders.ContainsKey(pawn) || plan.breachTeam.Contains(pawn)) return;
            int now = Find.TickManager.TicksGame;
            if (plan.turretBurnTick >= 0 && now - plan.turretBurnTick < 300) return;
            Thing fire = GasRaid.CarriedFire(pawn);
            if (fire == null) return;
            Map map = pawn.Map;
            Thing best = null;
            float bd = float.MaxValue;
            foreach (var t in Threats(map, plan))
            {
                var pt = t.TryGetComp<CompPowerTrader>();
                if (pt == null || !pt.PowerOn || pt.PowerNet == null) continue;
                foreach (Thing piece in LineToSource(map, pt))
                {
                    if (piece == t || piece.Destroyed || piece.GetStatValue(StatDefOf.Flammability) <= 0f) continue;
                    float d = piece.Position.DistanceToSquared(pawn.Position);
                    if (d < bd && d <= 35f * 35f) { bd = d; best = piece; }
                }
            }
            if (best == null) { BurnNoTarget++; return; }
            if (!OrderThrow(pawn, plan, fire, best.Position, false)) { BurnNoPos++; return; }
            plan.turretBurnTick = now;
            BurnOrders++;
        }
        private static readonly Dictionary<Thing, int> crewOrderTick = new Dictionary<Thing, int>();

        // ---------------- EMP, stun rush, shooting the line ----------------

        public static int EmpOrders, EmpCloseIns, RushJobs, ShootLineJobs, EmpGiven, StunsSeen, EmpThrowJobs, EmpOrdersDropped;
        private static readonly HashSet<Thing> stunnedNow = new HashSet<Thing>();
        /// <summary>Lab: the pieces of line shot at or rushed, to read the damage done at the end.</summary>
        public static readonly HashSet<Thing> LineTargets = new HashSet<Thing>();

        /// <summary>Lab: "targets n, destroyed d, damage x" over LineTargets.</summary>
        public static string LineDamage()
        {
            int destroyed = LineTargets.Count(t => t.Destroyed);
            int dmg = LineTargets.Where(t => !t.Destroyed).Sum(t => t.MaxHitPoints - t.HitPoints);
            return "targets " + LineTargets.Count + ", destroyed " + destroyed + ", damage on the rest " + dmg;
        }
        private static readonly Dictionary<Thing, int> empTick = new Dictionary<Thing, int>();
        private static readonly Dictionary<Thing, HashSet<Pawn>> rushers = new Dictionary<Thing, HashSet<Pawn>>();

        public static bool IsEmp(ThingDef d) => d?.Verbs != null && d.Verbs.Any(v => v.defaultProjectile?.projectile?.damageDef == DamageDefOf.EMP);
        public static Thing CarriedEmp(Pawn p) => p.inventory?.innerContainer?.FirstOrDefault(t => IsEmp(t.def));

        /// <summary>The turret's stun handler when EMP stuns it (CompStunnable with EMP; vanilla and CE turrets stop firing while stunned).</summary>
        private static StunHandler EmpStunner(Building_Turret t)
        {
            var c = t.TryGetComp<CompStunnable>();
            return c != null && c.CanBeStunnedByDamage(DamageDefOf.EMP) ? c.StunHandler : null;
        }

        public static bool Stunned(Building_Turret t) => EmpStunner(t)?.Stunned ?? false;

        /// <summary>The turret or a cell next to it in blinding smoke.</summary>
        public static bool Blind(Building_Turret t)
        {
            Map map = t.Map;
            return map != null && GenAdj.CellsOccupiedBy(t).Concat(GenAdj.CellsAdjacent8Way(t)).Any(c => c.InBounds(map) && c.AnyGas(map, GasType.BlindSmoke));
        }

        public static int LauncherShots, LauncherSwitches, LauncherRoundsGiven, LauncherMen;
        private static readonly HashSet<Pawn> launcherKitted = new HashSet<Pawn>();

        /// <summary>
        /// Launcher rounds against turrets (playtest 2026-12-18, after hand-thrown smoke blinded a turret ~7 s a raid): a raider
        /// with a reusable grenade launcher whose CE ammo set has smoke or EMP rounds (40x46 mm, 30x29 mm ...) fires them at
        /// the nearest covering automatic turret he can hit from where he stands - from 30+ cells, outside throwing range.
        /// EMP first (a stunnable turret not stunned, each turret once per 600 ticks), else smoke (a turret not already
        /// in smoke). Loaded with the wrong round, he switches (CE reload job). At the wall the breach code switches back.
        /// </summary>
        public static Job LauncherJob(Pawn pawn, AssaultPlan plan)
        {
            var s = TacticalAIMod.Settings;
            if (!s.antiTurret || !s.antiTurretLauncherRounds) return null;
            int now = Find.TickManager.TicksGame;
            bool window = plan.phase == PlanPhase.Approach || (plan.phase == PlanPhase.Assault && plan.hHourTick >= 0 && now - plan.hHourTick < s.antiTurretSmokeTicks);
            if (!window) return null;
            bool emp = Launchers.TakesRound(pawn, Launchers.IsEmpRound, out Verb v);
            bool smoke = Launchers.TakesRound(pawn, Launchers.IsSmokeRound, out _);
            if (!emp && !smoke) return null;
            Map map = pawn.Map;
            foreach (var t in Threats(map, plan).Where(AutoTurret).OrderBy(t => t.Position.DistanceToSquared(pawn.Position)))
            {
                if (t.Position.DistanceTo(pawn.Position) > v.verbProps.range || !v.CanHitTargetFrom(pawn.Position, t)) continue;
                System.Func<ThingDef, bool> kind = null;
                if (emp && EmpStunner(t) != null && !Stunned(t) && (!empTick.TryGetValue(t, out int le) || now - le >= 600)
                    && (Launchers.LoadedWith(v, Launchers.IsEmpRound) || Launchers.Carries(pawn, v, Launchers.IsEmpRound)))
                    kind = Launchers.IsEmpRound;
                else if (smoke && !Stunned(t) && !Blind(t) && (!smokedTick.TryGetValue(t, out int ls) || now - ls >= 300)
                         && (Launchers.LoadedWith(v, Launchers.IsSmokeRound) || Launchers.Carries(pawn, v, Launchers.IsSmokeRound)))
                    kind = Launchers.IsSmokeRound;
                if (kind == null) continue;
                if (!Launchers.LoadedWith(v, kind))
                {
                    Job sw = Launchers.SwitchTo(pawn, v, kind);
                    if (sw != null) LauncherSwitches++;
                    return sw;
                }
                if (kind == Launchers.IsEmpRound) empTick[t] = now; else smokedTick[t] = now;
                Job shoot = JobMaker.MakeJob(JobDefOf.AttackStatic, t);
                shoot.maxNumStaticAttacks = 1;
                shoot.endIfCantShootTargetFromCurPos = true;
                shoot.expiryInterval = 240;
                shoot.checkOverrideOnExpire = true;
                LauncherShots++;
                return shoot;
            }
            return null;
        }

        /// <summary>Kit: against automatic turrets every launcher man whose ammo set has them carries 3 smoke and 2 EMP rounds.</summary>
        public static void LauncherKit(Lord lord, AssaultPlan plan, List<Pawn> pawns)
        {
            var s = TacticalAIMod.Settings;
            if (s == null || !s.antiTurret || !s.antiTurretLauncherRounds || !s.equipRaiders || lord?.Map == null || !FactionMemory.LearnedTurrets(lord, plan)) return;
            if (!lord.Map.listerBuildings.allBuildingsColonist.Any(b => b is Building_Turret t && AutoTurret(t))) return;
            foreach (Pawn p in pawns)
            {
                if (!launcherKitted.Add(p)) continue;
                bool any = false;
                if (Launchers.TakesRound(p, Launchers.IsSmokeRound, out Verb v)) { LauncherRoundsGiven += Launchers.GiveRounds(p, v, Launchers.IsSmokeRound, 3); any = true; }
                if (Launchers.TakesRound(p, Launchers.IsEmpRound, out v)) { LauncherRoundsGiven += Launchers.GiveRounds(p, v, Launchers.IsEmpRound, 2); any = true; }
                if (any) LauncherMen++;
            }
        }

        private static readonly HashSet<int> empKitted = new HashSet<int>();

        /// <summary>Per-game state (FactionMemory.ResetStaticState): a new game or a load in the same session reuses lord ids
        /// ("already kitted") and would keep the old game's turrets and pawns alive. Lab counters are left alone.</summary>
        public static void ResetForGame()
        {
            threatsSeen.Clear(); smokedTick.Clear(); crewOrderTick.Clear(); stunnedNow.Clear(); LineTargets.Clear();
            empTick.Clear(); rushers.Clear(); launcherKitted.Clear(); empKitted.Clear();
            observedTick = -1;
        }

        /// <summary>
        /// EMP kit: against EMP-stunnable automatic turrets an Industrial-or-better raid carries one EMP grenade per 6 raiders
        /// - assault men first, then riflemen (never base of fire, medic, shield, crew or breach team). Raider kit setting.
        /// </summary>
        public static void EmpKit(Lord lord, AssaultPlan plan, List<Pawn> pawns)
        {
            var s = TacticalAIMod.Settings;
            if (s == null || !s.antiTurret || !s.antiTurretEmp || !s.grenadeKit || !s.equipRaiders || lord?.faction == null
                || lord.faction.def.techLevel < TechLevel.Industrial || !FactionMemory.LearnedTurrets(lord, plan) || !empKitted.Add(lord.loadID)) return;
            Map map = lord.Map;
            ThingDef emp = DefDatabase<ThingDef>.GetNamedSilentFail("Weapon_GrenadeEMP");
            if (emp == null || map == null || !map.listerBuildings.allBuildingsColonist.Any(b => b is Building_Turret t && AutoTurret(t) && EmpStunner(t) != null)) return;
            int n = Mathf.CeilToInt(pawns.Count / 6f);
            foreach (var p in pawns.Where(p => p.inventory != null && CutterOk(plan, p))
                                   .OrderBy(p => plan.roleOf.TryGetValue(p, out var r) && r == RaidRole.Assault ? 0 : 1).Take(n))
            {
                if (CarriedEmp(p) != null) continue;
                if (p.inventory.innerContainer.TryAdd(ThingMaker.MakeThing(emp))) EmpGiven++;
            }
        }

        /// <summary>
        /// EMP (playtest 2026-12-18; 1.7 code: EMP stuns a turret for 30 ticks per point of damage - an EMP grenade, 110 at the
        /// centre, for up to about 55 s; the turret adapts for 2200 ticks after). A raider carrying an EMP grenade throws it
        /// onto the nearest covering EMP-stunnable turret within reach; if it is further but he is inside its field anyway,
        /// he closes in to throwing distance (Goto, jogging) - smoke orders run first, so a screen usually covers him.
        /// Each turret once per 600 ticks, never while it is still stunned.
        /// </summary>
        public static Job EmpOrder(Pawn pawn, AssaultPlan plan)
        {
            var s = TacticalAIMod.Settings;
            if (!s.antiTurret || !s.antiTurretEmp || plan.throwOrders.ContainsKey(pawn)) return null;
            Thing emp = CarriedEmp(pawn);
            if (emp == null) return null;
            int now = Find.TickManager.TicksGame;
            Map map = pawn.Map;
            float reach = Grenades.Range(emp);
            Building_Turret target = Threats(map, plan)
                .Where(t => AutoTurret(t) && EmpStunner(t) != null && !Stunned(t) && (!empTick.TryGetValue(t, out int last) || now - last >= 600)
                            && t.Position.DistanceTo(pawn.Position) <= Outworks.Range(t) + 8f)
                .OrderBy(t => t.Position.DistanceToSquared(pawn.Position)).FirstOrDefault();
            if (target == null) return null;
            float dist = target.Position.DistanceTo(pawn.Position);
            if (dist <= reach)
            {
                if (!OrderThrow(pawn, plan, emp, target.Position, false)) return null;
                empTick[target] = now;
                EmpOrders++;
                return null;   // the throw job giver carries it out
            }
            // close in along the line to throwing distance
            Vector3 dir = (pawn.Position - target.Position).ToVector3().normalized;
            IntVec3 cell = (target.Position.ToVector3Shifted() + dir * (reach * 0.8f)).ToIntVec3();
            cell = CellFinder.StandableCellNear(cell, map, 3f);
            if (!cell.IsValid || !pawn.CanReach(cell, PathEndMode.OnCell, Danger.Deadly)) return null;
            Job go = JobMaker.MakeJob(JobDefOf.Goto, cell);
            go.locomotionUrgency = LocomotionUrgency.Sprint;
            go.expiryInterval = 240;
            go.checkOverrideOnExpire = true;
            EmpCloseIns++;
            return go;
        }

        /// <summary>
        /// Stun rush: while a covering turret is stunned (EMP), up to antiTurretRushers raiders near it run in and break it
        /// in melee - the nearest piece of its power line within 5 cells (a conduit has 80 HP), else the turret itself.
        /// Not the base of fire, medics, shields or crew; the breach team keeps to the wall.
        /// </summary>
        public static Job RushJob(Pawn pawn, AssaultPlan plan)
        {
            var s = TacticalAIMod.Settings;
            if (!s.antiTurret || s.antiTurretRushers <= 0 || pawn.Downed) return null;
            Map map = pawn.Map;
            foreach (var t in Threats(map, plan)) { if (Stunned(t)) { if (stunnedNow.Add(t)) StunsSeen++; } else stunnedNow.Remove(t); }
            foreach (var t in Threats(map, plan).Where(Stunned).OrderBy(t => t.Position.DistanceToSquared(pawn.Position)))
            {
                if (t.Position.DistanceTo(pawn.Position) > 30f) continue;
                if (!rushers.TryGetValue(t, out var set)) rushers[t] = set = new HashSet<Pawn>();
                set.RemoveWhere(p => p == null || p.Dead || p.Downed || !p.Spawned);
                if (!set.Contains(pawn))
                {
                    if (set.Count >= s.antiTurretRushers || !CutterOk(plan, pawn)) continue;
                    set.Add(pawn);
                }
                Thing target = t;
                var pt = t.TryGetComp<CompPowerTrader>();
                if (pt?.PowerNet != null)
                {
                    Thing piece = LineToSource(map, pt).Where(x => x != t && !x.Destroyed && x.Position.DistanceTo(t.Position) <= 5f)
                                                      .OrderBy(x => x.Position.DistanceToSquared(pawn.Position)).FirstOrDefault();
                    if (piece != null) target = piece;
                }
                if (!pawn.CanReach(target, PathEndMode.Touch, Danger.Deadly)) continue;
                LineTargets.Add(target);
                Job hit = JobMaker.MakeJob(JobDefOf.AttackMelee, target);
                hit.expiryInterval = 240;
                hit.checkOverrideOnExpire = true;
                hit.locomotionUrgency = LocomotionUrgency.Sprint;
                RushJobs++;
                return hit;
            }
            return null;
        }

        /// <summary>
        /// Shooting the line (from out of reach): a rifleman of the base of fire or a marksman who stands outside every
        /// covering turret's range shoots at a piece of a turret's power line he can hit from where he is. Conduits are
        /// weak (80 HP) and the turrets cannot answer.
        /// </summary>
        public static Job ShootLineJob(Pawn pawn, AssaultPlan plan)
        {
            var s = TacticalAIMod.Settings;
            if (!s.antiTurret || !s.antiTurretShootLine || plan.phase != PlanPhase.Approach) return null;
            if (!(RaidRoles.IsBaseOfFire(plan, pawn) || (plan.roleOf.TryGetValue(pawn, out var r) && r == RaidRole.Marksman))) return null;
            Verb verb = pawn.equipment?.PrimaryEq?.PrimaryVerb;
            if (verb == null || verb.verbProps.IsMeleeAttack || Explosive(verb)) return null;
            Map map = pawn.Map;
            var threats = Threats(map, plan);
            if (threats.Count == 0 || threats.Any(t => t.Position.DistanceTo(pawn.Position) <= Outworks.Range(t) + 1f)) return null;
            Thing best = null;
            float bd = float.MaxValue;
            foreach (var t in threats)
            {
                var pt = t.TryGetComp<CompPowerTrader>();
                if (pt == null || !pt.PowerOn || pt.PowerNet == null) continue;
                foreach (Thing piece in LineToSource(map, pt))
                {
                    if (piece == t || piece.Destroyed) continue;
                    float d = piece.Position.DistanceTo(pawn.Position);
                    if (d > verb.verbProps.range || d >= bd || !verb.CanHitTargetFrom(pawn.Position, piece)) continue;
                    bd = d; best = piece;
                }
            }
            if (best == null) return null;
            LineTargets.Add(best);
            Job shoot = JobMaker.MakeJob(JobDefOf.AttackStatic, best);
            shoot.maxNumStaticAttacks = 3;
            shoot.endIfCantShootTargetFromCurPos = true;
            shoot.expiryInterval = 300;
            shoot.checkOverrideOnExpire = true;
            ShootLineJobs++;
            return shoot;
        }

        /// <summary>
        /// Hand grenades (round 2, Lab castle: frags were carried but only ever thrown at people): a raider carrying a frag
        /// near a threat turret gets a covered throw at it (Grenades.TryOrderCoveredThrow, the throw job giver does it).
        /// At most one such order per 300 ticks per raid.
        /// </summary>
        public static void GrenadeOrder(Pawn pawn, AssaultPlan plan)
        {
            var s = TacticalAIMod.Settings;
            if (!s.antiTurret || plan.phase != PlanPhase.Approach || plan.throwOrders.ContainsKey(pawn) || plan.breachTeam.Contains(pawn)) return;   // breach-team frags are for the wall
            int now = Find.TickManager.TicksGame;
            if (plan.turretThrowTick >= 0 && now - plan.turretThrowTick < 300) return;
            Thing frag = Grenades.CarriedFrag(pawn);
            if (frag == null) return;
            float reach = Grenades.FragRange(pawn) + 20f;
            Building_Turret target = Threats(pawn.Map, plan).Where(t => t.Position.DistanceTo(pawn.Position) <= reach)
                                                         .OrderBy(t => t.Position.DistanceToSquared(pawn.Position)).FirstOrDefault();
            if (target == null) return;
            if (!Grenades.TryOrderCoveredThrow(pawn, plan, frag, target.Position, target.Position, false)) return;
            plan.turretThrowTick = now;
            GrenadeOrders++;
        }

        /// <summary>
        /// Crew-served guns (round 2): a deployed gun with a threat turret in range and in sight is ordered onto it during
        /// the approach (Building_Turret.OrderAttack; CE turrets override it). Re-checked every 300 ticks per gun.
        /// </summary>
        public static void CrewOrder(Map map, AssaultPlan plan, Building_Turret gun)
        {
            var s = TacticalAIMod.Settings;
            if (!s.antiTurret || plan.phase != PlanPhase.Approach || gun == null || !gun.Spawned) return;
            int now = Find.TickManager.TicksGame;
            if (crewOrderTick.TryGetValue(gun, out int last) && now - last < 300) return;
            crewOrderTick[gun] = now;
            try
            {
                float range = gun.AttackVerb?.verbProps.range ?? 0f;
                if (range <= 0f) return;
                Building_Turret target = Threats(map, plan).Where(t => t.Position.DistanceTo(gun.Position) <= range && GenSight.LineOfSight(gun.Position, t.Position, map, true))
                                                           .OrderBy(t => t.Position.DistanceToSquared(gun.Position)).FirstOrDefault();
                if (target == null) return;
                gun.OrderAttack(target);
                CrewOrders++;
            }
            catch (Exception e) { TaiLog.Caught("AntiTurret.CrewOrder", e); }
        }

        /// <summary>Explosive weapon against the nearest threat turret: shoot it from here, or go to a firing position.</summary>
        public static Job ExplosiveJob(Pawn pawn, AssaultPlan plan)
        {
            var s = TacticalAIMod.Settings;
            if (!s.antiTurret || plan.phase != PlanPhase.Approach) return null;
            Verb verb = pawn.equipment?.PrimaryEq?.PrimaryVerb;
            if (!Explosive(verb)) return null;
            Map map = pawn.Map;
            IEnumerable<Building_Turret> threats = Threats(map, plan);
            // breach team (round 2): only turrets covering its own stack point, and at most antiTurretBreacherShots jobs - the
            // rounds are for the wall
            if (plan.breachTeam.Contains(pawn))
            {
                var bp = plan.BreachFor(pawn);
                plan.antiTurretShotsBy.TryGetValue(pawn, out int shots);
                if (bp == null || !bp.staging.IsValid || bp.WallsGone || shots >= s.antiTurretBreacherShots) return null;
                threats = threats.Where(t => t.Position.DistanceTo(bp.staging) <= Outworks.Range(t) + 4f);
            }
            if (!threats.Any()) return null;
            float range = verb.verbProps.range;
            Building_Turret target = threats.OrderBy(t => t.Position.DistanceToSquared(pawn.Position)).First();
            if (target.Position.DistanceTo(pawn.Position) <= range && verb.CanHitTargetFrom(pawn.Position, target))
            {
                Job shoot = JobMaker.MakeJob(JobDefOf.AttackStatic, target);
                shoot.maxNumStaticAttacks = 2;
                shoot.preventFriendlyFire = true;
                shoot.endIfCantShootTargetFromCurPos = true;
                shoot.expiryInterval = 300;
                shoot.checkOverrideOnExpire = true;
                ExplosiveJobs++;
                if (plan.breachTeam.Contains(pawn))
                {
                    plan.antiTurretShotsBy.TryGetValue(pawn, out int n);
                    plan.antiTurretShotsBy[pawn] = n + 1;
                    BreacherShots++;
                }
                return shoot;
            }
            var tm = MapComponent_TacticalAI.For(map)?.Threat;
            bool haveThreat = tm != null && tm.CompletedCycles > 0;
            float want = range * 0.85f, max = range * 0.95f;
            IntVec3 tp = target.Position;
            IntVec3 cell = PositionFinder.Find(pawn, 35f,
                c =>
                {
                    float d = c.c.DistanceTo(tp);
                    if (d > max || d < 5f) return float.NaN;
                    bool cover = JobGiver_HSKTAI_Support.HasCover(c.c, tp, map);
                    float fire = haveThreat ? tm.FireAt(c.c) : 0f;
                    if (fire > s.safeFire && !cover) return float.NaN;
                    return c.path * 0.4f + Mathf.Abs(d - want) * 0.5f - (cover ? 6f : 0f) + fire * 10f + c.exposure * 3f;
                },
                c => GenSight.LineOfSight(c, tp, map, true) && verb.CanHitTargetFrom(c, target) ? 0f : float.NaN, 20);
            if (!cell.IsValid || cell == pawn.Position) return null;
            Job go = JobMaker.MakeJob(JobDefOf.Goto, cell);
            go.locomotionUrgency = LocomotionUrgency.Jog;
            go.expiryInterval = 300;
            go.checkOverrideOnExpire = true;
            return go;
        }

        // ---------------- power ----------------

        /// <summary>The piece of a threat turret's power line to break, and the cell to stand on (cached per plan, 120 ticks).</summary>
        public static Thing CutTarget(Map map, AssaultPlan plan, out IntVec3 stand)
        {
            stand = IntVec3.Invalid;
            var s = TacticalAIMod.Settings;
            int now = Find.TickManager.TicksGame;
            if (plan.cutTargetTick >= 0 && now - plan.cutTargetTick < 120)
            {
                if (plan.cutTarget != null && !plan.cutTarget.Destroyed) { stand = plan.cutStand; return plan.cutTarget; }
            }
            if (plan.cutTarget != null && plan.cutTarget.Destroyed) { Cuts++; plan.cutTarget = null; }
            plan.cutTargetTick = now;
            plan.cutTarget = null;
            if (!s.antiTurret || s.antiTurretCutters <= 0 || !plan.gather.IsValid) return null;
            try
            {
                var tm = MapComponent_TacticalAI.For(map)?.Threat;
                bool haveThreat = tm != null && tm.CompletedCycles > 0;
                var walk = TraverseParms.For(TraverseMode.NoPassClosedDoors, Danger.Deadly);
                float bestD = float.MaxValue;
                foreach (var t in Threats(map, plan))
                {
                    var pt = t.TryGetComp<CompPowerTrader>();
                    if (pt == null || !pt.PowerOn || pt.PowerNet == null) continue;
                    foreach (Thing piece in LineToSource(map, pt))
                    {
                        if (piece == t || piece.Destroyed) continue;
                        foreach (IntVec3 c in GenAdj.CellsAdjacent8Way(piece).Concat(piece.OccupiedRect().Cells))
                        {
                            if (!c.InBounds(map) || !c.Standable(map)) continue;
                            if (haveThreat && tm.PlanFireAt(c) > s.safeFire) continue;
                            float d = c.DistanceToSquared(plan.gather);
                            if (d >= bestD) continue;
                            if (!map.reachability.CanReach(plan.gather, c, PathEndMode.OnCell, walk)) continue;
                            bestD = d; plan.cutTarget = piece; plan.cutStand = c;
                        }
                    }
                }
            }
            catch (Exception e) { TaiLog.Caught("AntiTurret.CutTarget", e); }
            stand = plan.cutStand;
            return plan.cutTarget;
        }

        /// <summary>
        /// The things on the power line from the turret to the nearest source on its net (a battery holding energy, or a
        /// transmitter a generator hangs on): breadth-first over the cells of the net's transmitters.
        /// </summary>
        private static List<Thing> LineToSource(Map map, CompPowerTrader turret)
        {
            var net = turret.PowerNet;
            var result = new List<Thing>();
            var cellThing = new Dictionary<IntVec3, Thing>();
            foreach (var tr in net.transmitters)
                if (tr?.parent != null && tr.parent.Spawned)
                    foreach (IntVec3 c in tr.parent.OccupiedRect()) cellThing[c] = tr.parent;
            var sources = new HashSet<IntVec3>();
            foreach (var b in net.batteryComps)
                if (b?.parent != null && b.parent.Spawned && b.StoredEnergy > 1f)
                    foreach (IntVec3 c in b.parent.OccupiedRect()) sources.Add(c);
            foreach (var pc in net.powerComps)
                if (pc != null && pc.PowerOutput > 0f && pc.connectParent?.parent != null)
                    foreach (IntVec3 c in pc.connectParent.parent.OccupiedRect()) sources.Add(c);
            if (sources.Count == 0) return result;
            var start = new List<IntVec3>();
            Thing link = turret.connectParent?.parent ?? (cellThing.ContainsKey(turret.parent.Position) ? turret.parent : null);
            if (link == null) return result;
            start.AddRange(link.OccupiedRect().Cells);
            var prev = new Dictionary<IntVec3, IntVec3>();
            var queue = new Queue<IntVec3>();
            foreach (var c in start) { if (cellThing.ContainsKey(c) && !prev.ContainsKey(c)) { prev[c] = IntVec3.Invalid; queue.Enqueue(c); } }
            IntVec3 hit = IntVec3.Invalid;
            int guard = 0;
            while (queue.Count > 0 && guard++ < 6000)
            {
                IntVec3 c = queue.Dequeue();
                if (sources.Contains(c)) { hit = c; break; }
                foreach (IntVec3 d in GenAdj.CardinalDirections)
                {
                    IntVec3 n = c + d;
                    if (!cellThing.ContainsKey(n) || prev.ContainsKey(n)) continue;
                    prev[n] = c;
                    queue.Enqueue(n);
                }
            }
            if (!hit.IsValid) return result;
            var seen = new HashSet<Thing>();
            for (IntVec3 c = hit; c.IsValid; c = prev[c])
                if (cellThing.TryGetValue(c, out Thing th) && seen.Add(th)) result.Add(th);
            return result;
        }

        private static bool CutterOk(AssaultPlan plan, Pawn p) =>
            p.RaceProps.Humanlike && !p.Downed && p.Spawned && p != plan.leader && !plan.breachTeam.Contains(p)
            && !RaidRoles.IsBaseOfFire(plan, p) && CrewWeapons.TeamOf(plan, p) == null
            && !(plan.roleOf.TryGetValue(p, out var r) && (r == RaidRole.Medic || r == RaidRole.Shield));

        /// <summary>The cutter's job: go to the cell beside the piece and break it (melee).</summary>
        public static Job CutJob(Pawn pawn, AssaultPlan plan)
        {
            var s = TacticalAIMod.Settings;
            if (!s.antiTurret || plan.phase != PlanPhase.Approach) return null;
            plan.powerCutters.RemoveWhere(p => p == null || p.Dead || p.Downed || !p.Spawned);
            if (!plan.powerCutters.Contains(pawn))
            {
                if (plan.powerCutters.Count >= s.antiTurretCutters || !CutterOk(plan, pawn)) return null;
                if (CutTarget(pawn.Map, plan, out _) == null) return null;
                plan.powerCutters.Add(pawn);
            }
            Thing target = CutTarget(pawn.Map, plan, out IntVec3 stand);
            if (target == null) return null;
            if (!pawn.CanReach(target, PathEndMode.Touch, Danger.Deadly)) return null;
            Job hit = JobMaker.MakeJob(JobDefOf.AttackMelee, target);
            hit.expiryInterval = 600;
            hit.checkOverrideOnExpire = true;
            hit.locomotionUrgency = LocomotionUrgency.Jog;
            CutJobs++;
            return hit;
        }

        /// <summary>Is there anti-turret work under way that the assault should wait for?</summary>
        public static bool Pending(Pawn[] alive, AssaultPlan plan, Map map)
        {
            var s = TacticalAIMod.Settings;
            if (!s.antiTurret || Threats(map, plan).Count == 0) return false;
            if (alive.Any(p => Explosive(p.equipment?.PrimaryEq?.PrimaryVerb))) return true;
            return CutTarget(map, plan, out _) != null && alive.Any(p => plan.powerCutters.Contains(p) || CutterOk(plan, p));
        }
    }

    /// <summary>Approach / support duties: explosives against covering turrets, then cutting their power (AntiTurret).</summary>
    public class JobGiver_HSKTAI_AntiTurret : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            AssaultPlan plan = AssaultPlanner.PlanOf(pawn);
            if (plan == null || !TacticalAIMod.Settings.antiTurret) return null;
            try
            {
                AntiTurret.Observe(pawn.Map, plan);    // Lab: blind / stunned turret-seconds
                // stunned turret: run in; smoke onto the turret (closing in first); EMP carriers close in and EMP it
                Job j = AntiTurret.RushJob(pawn, plan) ?? AntiTurret.LauncherJob(pawn, plan) ?? AntiTurret.SmokeOrder(pawn, plan) ?? AntiTurret.EmpOrder(pawn, plan);
                // an order just given (smoke, EMP) is thrown now - this node comes before the throw node, and the cut or
                // shoot jobs below would otherwise take the thrower until the order expires (Lab emp051: 3 EMP orders, 0 stuns)
                if (j == null && plan.throwOrders.ContainsKey(pawn)) j = Grenades.TryThrowJob(pawn, plan);   // stunned turret: run in; EMP carriers close in
                if (j != null) return j;
                if (plan.phase != PlanPhase.Approach) return null;
                if ((j = AntiTurret.ShootLineJob(pawn, plan)) != null) return j;
                AntiTurret.BurnOrder(pawn, plan);
                AntiTurret.GrenadeOrder(pawn, plan);   // a covered throw order; the throw job giver carries it out
                return AntiTurret.ExplosiveJob(pawn, plan) ?? (plan.breachTeam.Contains(pawn) ? null : AntiTurret.CutJob(pawn, plan));
            }
            catch (Exception e) { TaiLog.Caught("JobGiver_HSKTAI_AntiTurret", e, pawn.GetLord()); return null; }
        }
    }
}
