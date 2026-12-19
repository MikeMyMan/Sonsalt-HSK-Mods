using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.BaseGen;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// Fortified faction bases (playtest 2026-12-18: "use CSW weapons and keep them manned ... making the bases even more
    /// elaborate and the defensive structures better, including potential uses of mines and defensive mortars, etc.
    /// Depending on the amount of defenders").
    ///
    /// After vanilla's base generator has built a hostile settlement ("settlement" symbol), it is fortified by the number of
    /// its defenders (n) and its tech level:
    /// - crew-weapon posts (Medieval and up - ballistas, culverins; Industrial - MGs, AGS ...): ceil(n / fortifyPawnsPerGun) guns (at most 4) from the crew weapons the
    ///   faction can field (CrewWeapons candidates: MGs, AGS ...), at the middles of the base's sides facing out, each
    ///   behind a sandbag arc, with a stack of its ammo; the nearest defender becomes its gunner (his own ManTurrets lord,
    ///   as vanilla does for its manned mortars) and carries more ammo;
    /// - defensive mortars (Medieval catapults, Industrial mortars, Spacer howitzers - Patch_BaseMortarTech): one per fortifyPawnsPerMortar defenders (at most 3), vanilla's own
    ///   "mannedMortar" inside the base (a gunner and shells come with it);
    /// - traps on the approaches: fortifyTrapsPerPawn per defender (4-30), 4-14 cells outside the base on open ground -
    ///   spike traps below Industrial, IEDs from Industrial; theirs, so they hurt the attackers.
    /// Not on player-owned maps.
    /// </summary>
    public static class BaseFortify
    {
        public static int Fortified, Guns, Mortars, Traps, Crews, AmmoStacks;
        public static string LastWhy = "";
        private static readonly List<(Map map, CellRect rect, Faction faction)> pending = new List<(Map, CellRect, Faction)>();
        [ThreadStatic] private static bool inside;

        public static void Note(ResolveParams rp)
        {
            var s = TacticalAIMod.Settings;
            Map map = BaseGen.globalSettings.map;
            if (s == null || !s.baseFortify || inside || map == null || rp.faction == null || rp.faction.IsPlayer || !rp.faction.HostileTo(Faction.OfPlayer)) return;
            pending.Add((map, rp.rect, rp.faction));
        }

        public static void AfterGenerate()
        {
            if (inside || pending.Count == 0) return;
            var todo = pending.ToList();
            pending.Clear();
            inside = true;
            long t0 = Perf.Start();
            try { foreach (var p in todo) Fortify(p.map, p.rect, p.faction); }
            catch (Exception e) { TaiLog.Caught("BaseFortify", e); }
            finally { inside = false; Perf.Stop("gen.fortify", t0); }
        }

        /// <summary>A settlement built from another mod's layout: only additions, nothing of the layout is moved or removed.</summary>
        internal static void FortifyForeign(Map map, CellRect rect, Faction f)
        {
            if (inside) return;
            inside = true;
            try { Fortify(map, rect, f, foreign: true); }
            finally { inside = false; }
        }

        private static void Fortify(Map map, CellRect rect, Faction f, bool foreign = false)
        {
            SiteDefence.handled.Add(map.uniqueID);
            var s = TacticalAIMod.Settings;
            TechLevel tech = f.def.techLevel;
            var defenders = map.mapPawns.SpawnedPawnsInFaction(f).Where(p => p.RaceProps.Humanlike && rect.ExpandedBy(6).Contains(p.Position)).ToList();
            int n = defenders.Count;
            if (n == 0) return;
            int guns = 0, mortars = 0, traps = 0;
            // what kind of place it is decides its defences (playtest 2026-12-18: "camps shouldn't have any emplacements.
            // Outposts should have some emplacements, and only cities and large areas should have full type of defenses
            // and a lot of defenders"):
            // - camp (lumber, mining, farming, hunting work sites, bandit and other camps): none at all - vanilla's turrets go too;
            // - outpost (any other site): at most one crew gun with 4+ defenders, no extra mortars, a few traps; a small one is
            //   often bare (worth below);
            // - town (a settlement under fortifyCityDefenders, 15): at most 2 crew guns and 1 extra mortar, traps;
            // - city (a settlement with 15+ defenders): the full set, scaled by its defenders.
            Kind kind = KindOf(map, n);
            float wealth = 0f;
            foreach (IntVec3 c in rect.ExpandedBy(4).ClipInsideMap(map))
                foreach (Thing t in c.GetThingList(map))
                    if (t.def.category == ThingCategory.Item) wealth += t.MarketValue * t.stackCount;   // goods stored there, not the buildings
            float worth = n / 8f + wealth / 10000f + rect.Area / 3200f;
            bool bare = kind == Kind.Outpost && worth < 1f && Rand.Chance(1f - worth);
            int stripped = 0;
            bool walled = !foreign && TownWall.Wanted(f, kind);
            // (its own random numbers: the guns and traps after it stay what they would have been)
            if (walled) { Rand.PushState(Gen.HashCombineInt(map.Tile.GetHashCode(), n)); try { TownWall.Rearm(map, f, defenders); } finally { Rand.PopState(); } }   // before the guns take their crews
            // Lab, 2026-12-19: towns of 6-9 defenders beat ten well-armed colonists every time, nearly all of it by their turrets.
            // A second crew gun and more turrets only with the people to go with them; Spacer bases (Brotherhood), whose
            // people and guns are better one for one, get fewer guns
            // (a walled Medieval town gets one more: arrows do not go through a flak vest, its cannons do)
            bool spacer = tech >= TechLevel.Spacer;
            int turretCap = kind == Kind.City ? Mathf.Clamp(Mathf.RoundToInt(n / 3f * s.fortifyScale), 4, 8) : n >= 12 ? 3 : 2;
            if (spacer) turretCap = kind == Kind.City ? Math.Max(3, turretCap - 2) : Math.Max(1, turretCap - 1);
            int gunCap = kind == Kind.City ? Mathf.RoundToInt((spacer ? 2 : 3) * s.fortifyScale) : kind == Kind.Town ? (n >= 12 && !spacer ? (walled ? 3 : 2) : walled && n >= 8 ? 2 : 1) : (kind == Kind.Outpost && n >= 4 ? 1 : 0);
            int mortarCap = kind == Kind.City ? Mathf.FloorToInt((spacer ? 1 : 2) * s.fortifyScale) : kind == Kind.Town ? 1 : 0;
            int trapCap = kind == Kind.City ? Mathf.RoundToInt(30 * s.fortifyScale) : kind == Kind.Town ? 15 : 8;
            int campKit = 0;
            if (foreign)
            {
                // the layout's own emplacements count towards the kind's limits; none is taken away
                int haveGuns = map.listerBuildings.allBuildingsNonColonist.Count(b => b.Faction == f && b is Building_Turret && b.TryGetComp<CompMannable>() != null && b.def.building?.IsMortar != true && rect.ExpandedBy(10).Contains(b.Position));
                int haveM = map.listerBuildings.allBuildingsNonColonist.Count(b => b.Faction == f && b.def.building?.IsMortar == true && rect.ExpandedBy(10).Contains(b.Position));
                gunCap = Math.Max(0, gunCap - haveGuns); mortarCap = Math.Max(0, mortarCap - haveM);
                bare = false;
                if (gunCap > 0 && tech >= TechLevel.Medieval && n >= s.fortifyMinDefendersForGuns)
                    guns = PlaceGuns(map, rect, f, defenders, Mathf.Clamp(Mathf.CeilToInt(s.fortifyScale * n / Mathf.Max(1f, s.fortifyPawnsPerGun)), 1, gunCap));
                if (mortarCap > 0 && tech >= TechLevel.Medieval)
                    mortars = PlaceMortars(map, rect, f, Mathf.Clamp(Mathf.FloorToInt(s.fortifyScale * n / Mathf.Max(1f, s.fortifyPawnsPerMortar)), 0, mortarCap));
                traps = PlaceTraps(map, rect, f, Mathf.Clamp(Mathf.RoundToInt(s.fortifyScale * n * s.fortifyTrapsPerPawn * (kind == Kind.City ? 1f : 0.75f)), 0, trapCap));
            }
            else if (kind == Kind.Camp)
            {
                // a camp: no emplacements (turrets, mortars go), but what a mobile camp sets up quickly - mines around it,
                // a few sandbag arcs, guard animals - and its people (playtest 2026-12-18)
                stripped = Strip(map, rect, f);
                campKit = CampKit(map, rect.CenterCell, Mathf.Max(rect.Width, rect.Height) / 2, f, n);
            }
            else if (bare) stripped = Strip(map, rect, f);
            else
            {
                // vanilla's own edge defence (mini turrets, manned mortars) is cut down to the kind of place first: an
                // outpost keeps at most 2 turrets and no mortar, a town at most 4 turrets and 1 mortar; a city keeps all
                if (kind == Kind.Outpost) stripped = LimitVanilla(map, rect, f, 2, 0);
                else if (kind == Kind.Town) stripped = LimitVanilla(map, rect, f, turretCap, 1);
                else stripped = LimitVanilla(map, rect, f, turretCap, spacer ? 1 : 2);
                if (gunCap > 0 && tech >= TechLevel.Medieval && n >= Math.Min(s.fortifyMinDefendersForGuns, kind == Kind.Outpost ? 4 : s.fortifyMinDefendersForGuns))
                    guns = PlaceGuns(map, rect, f, defenders, Mathf.Clamp(Mathf.CeilToInt(s.fortifyScale * n / Mathf.Max(1f, s.fortifyPawnsPerGun)), 1, gunCap));
                // a town's mortar cap counts vanilla's mortar too
                int haveMortars = kind == Kind.Town ? map.listerBuildings.allBuildingsNonColonist.Count(b => b.Faction == f && b.def.building?.IsMortar == true && rect.ExpandedBy(10).Contains(b.Position)) : 0;
                if (mortarCap - haveMortars > 0 && tech >= TechLevel.Medieval)
                    mortars = PlaceMortars(map, rect, f, Mathf.Clamp(Mathf.FloorToInt(s.fortifyScale * n / Mathf.Max(1f, s.fortifyPawnsPerMortar)), 0, mortarCap - haveMortars));
                if (walled) TownWall.Build(map, rect, f, kind);   // after the guns (slits before them), before the traps (outside it)
                float trapShare = kind == Kind.City ? 1f : kind == Kind.Town ? 0.75f : 0.5f;
                traps = PlaceTraps(map, rect, f, Mathf.Clamp(Mathf.RoundToInt(s.fortifyScale * n * s.fortifyTrapsPerPawn * trapShare * Mathf.Min(1f, worth)), kind == Kind.City ? 4 : 0, trapCap), walled ? TownWall.Out + 1 : 3);
            }
            LastKind = kind.ToString();
            if (!bare && !foreign) EdgeTurretsInside(map, rect, f);
            // CE guns are generated empty: the base's guns start loaded, and every crew gun and mortar has a stack of its own
            // ammo beside it (vanilla's manned mortar shells are often missing under CE: the player's screenshot, mortars idle)
            foreach (Building b in map.listerBuildings.allBuildingsNonColonist.ToList())
            {
                if (b.Faction != f || !(b is Building_Turret tt) || !rect.ExpandedBy(10).Contains(b.Position)) continue;
                CrewKeeper.Fill(tt);
                if (tt.TryGetComp<CompMannable>() == null) continue;
                ThingDef ammo = Launchers.TurretAmmo(tt.def.building?.turretGunDef, out int mag);
                if (ammo == null) continue;
                // top the stack beside it up to a fight's worth: 20 shells for a mortar (vanilla leaves 5-8), 6 magazines or 50 rounds otherwise
                int want = tt.def.building.IsMortar ? 20 : Math.Max(mag * 6, 50);
                int have = GenRadial.RadialDistinctThingsAround(tt.Position, map, 8f, true).Where(x => x.def == ammo).Sum(x => x.stackCount);
                if (have >= want) continue;
                Thing a = ThingMaker.MakeThing(ammo);
                a.stackCount = Mathf.Clamp(want - have, 1, ammo.stackLimit);
                IntVec3 at = tt.def.hasInteractionCell ? tt.InteractionCell : tt.Position;
                GenPlace.TryPlaceThing(a, at, map, ThingPlaceMode.Near);
                AmmoStacks++;
            }
            Fortified++;
            LastWhy = f.def.defName + " " + kind + " (" + tech + ", " + n + " defenders, worth " + worth.ToString("0.00") + ", wealth " + wealth.ToString("0") + "): "
                      + (kind == Kind.Camp ? "camp kit: " + CampLast + " (" + stripped + " emplacements removed)" : bare ? "no static defences (" + stripped + " removed)" : guns + " crew guns, " + mortars + " mortars, " + traps + " traps" + (stripped > 0 ? ", " + stripped + " of vanilla's guns removed" : "") + (walled ? ", " + TownWall.LastWhy : ""));
            if (TaiLog.Summary) TaiLog.Msg("base fortified: " + LastWhy);
        }

        public static int Bare, EdgeTurretsMoved;
        public static string CampLast = "";
        public static int LastKitMap = -1;

        /// <summary>
        /// A mobile camp's quick defences: mines in a loose ring 4-12 cells out (IEDs from Industrial, spike traps below;
        /// about one per defender, at most 15), two or three short sandbag arcs on the sides, and guard animals by tech
        /// (dogs from Industrial, timber wolves for Medieval, wargs for tribes; one per three defenders, at most 4) that join
        /// the camp's defenders. Returns the number of things placed.
        /// </summary>
        public static int CampKit(Map map, IntVec3 center, int radius, Faction f, int n)
        {
            if (map == null || f == null || n <= 0) return 0;
            LastKitMap = map.uniqueID;
            TechLevel tech = f.def.techLevel;
            ThingDef mine = DefDatabase<ThingDef>.GetNamedSilentFail(tech >= TechLevel.Industrial ? "TrapIED_HighExplosive" : "TrapSpike");
            int mines = 0, bags = 0, dogs = 0;
            if (mine != null)
            {
                var ring = GenRadial.RadialCellsAround(center, radius + 12, true).Where(c => c.InBounds(map) && c.DistanceTo(center) >= radius + 4 && c.Standable(map)
                               && c.GetEdifice(map) == null && !c.Roofed(map) && c.GetFirstPawn(map) == null && c.GetFirstItem(map) == null).InRandomOrder().ToList();
                var used = new List<IntVec3>();
                foreach (IntVec3 c in ring)
                {
                    if (mines >= Mathf.Clamp(n, 4, 15)) break;
                    if (used.Any(x => x.DistanceToSquared(c) < 9)) continue;
                    Thing t = ThingMaker.MakeThing(mine, mine.MadeFromStuff ? (GenStuff.DefaultStuffFor(mine) ?? ThingDefOf.WoodLog) : null);
                    t.SetFaction(f);
                    GenSpawn.Spawn(t, c, map);
                    used.Add(c); mines++; Traps++;
                }
            }
            // short sandbag arcs on two or three sides, just outside the camp
            foreach (IntVec3 dir in new[] { IntVec3.North, IntVec3.South, IntVec3.East, IntVec3.West }.InRandomOrder().Take(Rand.RangeInclusive(2, 3)))
            {
                IntVec3 mid = center + dir * (radius + 2);
                IntVec3 across = new IntVec3(dir.z, 0, dir.x);
                for (int k = -2; k <= 2; k++)
                {
                    IntVec3 c = mid + across * k;
                    if (!c.InBounds(map) || !c.Standable(map) || c.GetEdifice(map) != null || c.GetFirstPawn(map) != null) continue;
                    Thing bag = ThingMaker.MakeThing(ThingDefOf.Sandbags, ThingDefOf.Cloth);
                    bag.SetFaction(f);
                    GenSpawn.Spawn(bag, c, map);
                    bags++;
                }
            }
            // guard animals
            PawnKindDef kindDef = DefDatabase<PawnKindDef>.GetNamedSilentFail(tech >= TechLevel.Industrial ? "Husky" : tech >= TechLevel.Medieval ? "Wolf_Timber" : "Warg");
            Lord defend = map.lordManager.lords.FirstOrDefault(l => l.faction == f && l.LordJob is LordJob_DefendBase);
            if (kindDef != null)
                for (int i = 0; i < Mathf.Clamp(n / 3, 1, 4); i++)
                {
                    Pawn a = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kindDef, f));
                    GenSpawn.Spawn(a, CellFinder.RandomClosewalkCellNear(center, map, Mathf.Max(3, radius / 2)), map);
                    defend?.AddPawn(a);
                    dogs++;
                }
            CampLast = mines + " " + (mine?.label ?? "mines") + ", " + bags + " sandbags, " + dogs + " " + (kindDef?.label ?? "animals");
            return mines + bags + dogs;
        }
        public enum Kind { Camp, Outpost, Town, City }
        public static string LastKind = "";

        /// <summary>Camp, outpost, town or city: a settlement by its defenders (fortifyCityDefenders), a site by its parts.</summary>
        public static Kind KindOf(Map map, int defenders)
        {
            var s = TacticalAIMod.Settings;
            if (AILab.Active && !string.IsNullOrEmpty(AILab.Config.baseKind) && Enum.TryParse(AILab.Config.baseKind, true, out Kind forced)) return forced;
            if (map.Parent is RimWorld.Planet.Settlement || (AILab.Active && !(map.Parent is RimWorld.Planet.Site))) return defenders >= s.fortifyCityDefenders ? Kind.City : Kind.Town;
            if (map.Parent is RimWorld.Planet.Site site)
                foreach (var part in site.parts)
                {
                    string n = part.def.defName;
                    if (n.IndexOf("Camp", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("WorkSite", StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("Logging", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Mining", StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("Hunting", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Farming", StringComparison.OrdinalIgnoreCase) >= 0) return Kind.Camp;
                }
            return Kind.Outpost;
        }

        /// <summary>
        /// Vanilla's edge defence sets its turrets out by the walls; some end up outside the base's sandbag ring, in the open
        /// (the player's screenshot: a row of turrets beyond the sandbags). An automatic turret with no sandbag of its own faction
        /// within 2 cells is moved to the nearest free spot just inside one of the sandbags on its side of the base.
        /// </summary>
        private static void EdgeTurretsInside(Map map, CellRect rect, Faction f)
        {
            var bags = map.listerThings.ThingsOfDef(ThingDefOf.Sandbags).Where(b => b.Faction == f && rect.ExpandedBy(10).Contains(b.Position)).ToList();
            if (bags.Count == 0) return;
            IntVec3 center = rect.CenterCell;
            foreach (Building b in map.listerBuildings.allBuildingsNonColonist.ToList())
            {
                if (b.Faction != f || !(b is Building_Turret t) || t.TryGetComp<CompMannable>() != null || b.def.building?.IsMortar == true) continue;
                if (bags.Any(x => x.Position.DistanceTo(b.Position) <= 2.2f)) continue;
                IntVec3 d = b.Position - center;
                IntVec3 outward = Math.Abs(d.x) >= Math.Abs(d.z) ? new IntVec3(Math.Sign(d.x), 0, 0) : new IntVec3(0, 0, Math.Sign(d.z));
                Rot4 rot = b.Rotation;
                IntVec3 spot = IntVec3.Invalid;
                foreach (Thing bag in bags.Where(x => (outward.x != 0 ? Math.Sign(x.Position.x - center.x) == outward.x : Math.Sign(x.Position.z - center.z) == outward.z))
                                          .OrderBy(x => x.Position.DistanceToSquared(b.Position)))
                {
                    IntVec3 c = bag.Position - outward;
                    if (c.GetFirstItem(map) == null && FootprintFree(map, b.def, c, rot)) { spot = c; break; }
                }
                if (!spot.IsValid) continue;
                b.DeSpawn();
                GenSpawn.Spawn(b, spot, map, rot);
                EdgeTurretsMoved++;
            }
        }

        /// <summary>A bare outpost: the turrets, mortars and their shells vanilla's edge defence put there are removed.</summary>
        private static int Strip(Map map, CellRect rect, Faction f)
        {
            int n = 0;
            foreach (Building b in map.listerBuildings.allBuildingsNonColonist.ToList())
            {
                if (b.Faction != f || b.Destroyed || !rect.ExpandedBy(8).Contains(b.Position)) continue;
                if (b is Building_Turret) { b.Destroy(DestroyMode.Vanish); n++; }
            }
            foreach (Lord l in map.lordManager.lords.ToList())   // their gunners rejoin the defence
                if (l.faction == f && l.LordJob is LordJob_ManTurrets)
                {
                    Lord defend = map.lordManager.lords.FirstOrDefault(x => x.faction == f && x.LordJob is LordJob_DefendBase);
                    var crew = l.ownedPawns.ToList();
                    foreach (Pawn p in crew) { l.RemovePawn(p); defend?.AddPawn(p); }
                }
            Bare++;
            return n;
        }

        /// <summary>Remove the base's turrets beyond maxTurrets and mortars beyond maxMortars (the ones farthest out first).</summary>
        private static int LimitVanilla(Map map, CellRect rect, Faction f, int maxTurrets, int maxMortars)
        {
            int removed = 0;
            IntVec3 c = rect.CenterCell;
            var mine = map.listerBuildings.allBuildingsNonColonist.Where(b => b.Faction == f && b is Building_Turret && rect.ExpandedBy(10).Contains(b.Position)).ToList();
            foreach (var group in new[] { (mine.Where(b => b.def.building?.IsMortar == true).ToList(), maxMortars), (mine.Where(b => b.def.building?.IsMortar != true).ToList(), maxTurrets) })
            {
                foreach (Building b in group.Item1.OrderBy(b => b.Position.DistanceToSquared(c)).Skip(group.Item2).ToList()) { b.Destroy(DestroyMode.Vanish); removed++; }
            }
            if (removed > 0)
                foreach (Lord l in map.lordManager.lords.ToList())   // gunners of removed guns rejoin the defence
                    if (l.faction == f && l.LordJob is LordJob_ManTurrets)
                    {
                        Lord defend = map.lordManager.lords.FirstOrDefault(x => x.faction == f && x.LordJob is LordJob_DefendBase);
                        foreach (Pawn p in l.ownedPawns.ToList()) { l.RemovePawn(p); defend?.AddPawn(p); }
                    }
            return removed;
        }

        // ---------------- crew guns ----------------

        private static int PlaceGuns(Map map, CellRect rect, Faction f, List<Pawn> defenders, int want)
        {
            // no anti-tank launchers (TOW and the like): their HEAT rounds take a man out of the approach with every shot
            var candidates = CrewWeapons.BaseCandidatesFor(f.def.techLevel).Where(d => d.defName.IndexOf("TOW", StringComparison.Ordinal) < 0 && d.defName.IndexOf("SPG", StringComparison.Ordinal) < 0 && d.defName.IndexOf("Missile", StringComparison.OrdinalIgnoreCase) < 0).ToList();
            if (candidates.Count == 0) return 0;
            // the middles of the four sides, just outside the walls, facing out
            var sides = new List<(IntVec3 c, Rot4 rot, IntVec3 outward)>
            {
                (new IntVec3(rect.CenterCell.x, 0, rect.maxZ + 2), Rot4.North, IntVec3.North),
                (new IntVec3(rect.CenterCell.x, 0, rect.minZ - 2), Rot4.South, IntVec3.South),
                (new IntVec3(rect.maxX + 2, 0, rect.CenterCell.z), Rot4.East, IntVec3.East),
                (new IntVec3(rect.minX - 2, 0, rect.CenterCell.z), Rot4.West, IntVec3.West),
            };
            // more than one post per side (fortifyScale): a second ring of posts a quarter along each side
            var order = sides.OrderBy(x => Rand.Value).ToList();
            if (want > 4)
                foreach (var sd in sides.OrderBy(x => Rand.Value).ToList())
                {
                    IntVec3 along = new IntVec3(sd.outward.z, 0, sd.outward.x) * (Math.Max(rect.Width, rect.Height) / 4);
                    order.Add((sd.c + (Rand.Bool ? along : -along), sd.rot, sd.outward));
                }
            int placed = 0;
            var free = new List<Pawn>(defenders);
            foreach (var side in order)
            {
                if (placed >= want) break;
                // behind the base's own sandbag line on this side if it has one (the player's screenshot: posts stood in the open
                // outside the sandbags), else just outside the walls with an arc of our own
                ThingDef def = candidates.RandomElement();
                bool behindLine = TryBehindSandbags(map, rect, f, side.c, side.outward, def, side.rot, out IntVec3 c);
                if (!behindLine) c = CellFinder.StandableCellNear(side.c, map, 4f, x => !rect.Contains(x) && FootprintFree(map, def, x, side.rot));
                if (!c.IsValid) continue;
                Thing gun = ThingMaker.MakeThing(def, def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null);
                gun.SetFaction(f);
                GenSpawn.Spawn(gun, c, map, side.rot);
                Guns++;
                placed++;
                if (TaiLog.Summary) TaiLog.Msg("crew-gun post: " + def.defName + " at " + c + " facing " + side.rot.ToStringHuman() + (behindLine ? " behind the sandbag line" : " outside the walls, own sandbags"));
                // sandbags in an arc in front
                if (!behindLine) foreach (IntVec3 sb in SandbagArc(c, side.outward))
                    if (sb.InBounds(map) && sb.Standable(map) && sb.GetEdifice(map) == null && sb.GetFirstPawn(map) == null)
                    {
                        Thing bag = ThingMaker.MakeThing(ThingDefOf.Sandbags, ThingDefOf.Cloth);
                        bag.SetFaction(f);
                        GenSpawn.Spawn(bag, sb, map);
                    }
                // ammo beside it
                ThingDef ammo = Launchers.TurretAmmo(def.building?.turretGunDef, out int mag);
                if (ammo != null)
                {
                    Thing a = ThingMaker.MakeThing(ammo);
                    a.stackCount = Mathf.Min(ammo.stackLimit, Math.Max(50, mag * 4));
                    GenPlace.TryPlaceThing(a, c - side.outward, map, ThingPlaceMode.Near);
                }
                // the nearest defender mans it, in his own ManTurrets lord (as vanilla's manned mortars)
                // (a walled Medieval town keeps its archers for the slits)
                Pawn crew = free.OrderBy(p => f.def.techLevel == TechLevel.Medieval && !TownWall.Melee(p) ? 1 : 0).ThenBy(p => p.Position.DistanceToSquared(c)).FirstOrDefault();
                if (crew == null) continue;
                free.Remove(crew);
                crew.GetLord()?.RemovePawn(crew);
                if (ammo != null && crew.inventory?.innerContainer != null)
                {
                    Thing more = ThingMaker.MakeThing(ammo);
                    more.stackCount = Mathf.Min(ammo.stackLimit, Math.Max(30, mag * 3));
                    crew.inventory.innerContainer.TryAdd(more);
                }
                crew.Position = ThingUtility.InteractionCellWhenAt(def, c, side.rot, map).IsValid ? ThingUtility.InteractionCellWhenAt(def, c, side.rot, map) : crew.Position;
                LordMaker.MakeNewLord(f, new LordJob_ManTurrets(), map, new[] { crew });
                Crews++;
            }
            return placed;
        }

        /// <summary>A free cell just inside one of the faction's sandbags on this side (the base's edge line), nearest the
        /// side's middle: sandbag at c + outward, the gun on c, the gunner's side open.</summary>
        private static bool TryBehindSandbags(Map map, CellRect rect, Faction f, IntVec3 mid, IntVec3 outward, ThingDef def, Rot4 rot, out IntVec3 cell)
        {
            cell = IntVec3.Invalid;
            CellRect band = rect.ExpandedBy(8).ClipInsideMap(map);
            var bags = map.listerThings.ThingsOfDef(ThingDefOf.Sandbags).Where(b => b.Faction == f && band.Contains(b.Position)
                           && (outward.x != 0 ? Math.Sign(b.Position.x - rect.CenterCell.x) == outward.x && Math.Abs(b.Position.x - rect.CenterCell.x) >= rect.Width / 2 - 2
                                              : Math.Sign(b.Position.z - rect.CenterCell.z) == outward.z && Math.Abs(b.Position.z - rect.CenterCell.z) >= rect.Height / 2 - 2))
                           .OrderBy(b => b.Position.DistanceToSquared(mid)).ToList();
            foreach (Thing b in bags)
            {
                IntVec3 c = b.Position - outward;
                if (!c.InBounds(map) || c.GetFirstItem(map) != null || !FootprintFree(map, def, c, rot)) continue;
                IntVec3 back = c - outward;
                if (!back.InBounds(map) || !back.Standable(map)) continue;   // the gunner stands behind it
                cell = c;
                return true;
            }
            return false;
        }

        /// <summary>
        /// The whole footprint of a gun or mortar free (standable, no building, open sky) and a one-cell margin around it
        /// with no wall or other building but sandbags, and its gunner's cell standable (the player's screenshot: a 2x2 mortar
        /// placed by one cell overlapped a wall corner).
        /// </summary>
        internal static bool FootprintFree(Map map, ThingDef def, IntVec3 c, Rot4 rot)
        {
            CellRect fp = GenAdj.OccupiedRect(c, rot, def.size);
            foreach (IntVec3 x in fp)
                if (!x.InBounds(map) || !x.Standable(map) || x.GetEdifice(map) != null || x.Roofed(map)) return false;
            foreach (IntVec3 x in fp.ExpandedBy(1).EdgeCells)
            {
                if (!x.InBounds(map)) return false;
                Building e = x.GetEdifice(map);
                if (e != null && e.def != ThingDefOf.Sandbags) return false;
            }
            if (def.hasInteractionCell)
            {
                IntVec3 ic = ThingUtility.InteractionCellWhenAt(def, c, rot, map);
                if (!ic.InBounds(map) || !ic.Standable(map)) return false;
            }
            return true;
        }

        private static IEnumerable<IntVec3> SandbagArc(IntVec3 c, IntVec3 outward)
        {
            IntVec3 side = new IntVec3(outward.z, 0, outward.x);
            IntVec3 front = c + outward;
            yield return front;
            yield return front + side;
            yield return front - side;
            yield return c + side + side;
            yield return c - side - side;
        }

        // ---------------- mortars ----------------

        private static int PlaceMortars(Map map, CellRect rect, Faction f, int want)
        {
            int placed = 0;
            for (int i = 0; i < want; i++)
            {
                CellRect inner = rect.ContractedBy(3);
                if (inner.Width < 6 || inner.Height < 6) break;
                ThingDef mdef = Patch_BaseMortarTech.MortarFor(f, heavy: i == 0 && f.def.techLevel >= TechLevel.Spacer && map.mapPawns.SpawnedPawnsInFaction(f).Count(p => p.RaceProps.Humanlike) >= 20);
                if (mdef == null) break;
                Rot4 rot = Rot4.North;
                IntVec3 c = inner.Cells.InRandomOrder().FirstOrDefault(x => FootprintFree(map, mdef, x, rot));
                if (!c.IsValid || c == default) break;
                Thing m = ThingMaker.MakeThing(mdef, mdef.MadeFromStuff ? GenStuff.DefaultStuffFor(mdef) : null);
                m.SetFaction(f);
                GenSpawn.Spawn(m, c, map, rot);   // crew: the crew keeper; shells: the ammo top-up below
                placed++; Mortars++;
            }
            return placed;
        }

        // ---------------- traps ----------------

        private static int PlaceTraps(Map map, CellRect rect, Faction f, int want, int from = 3)
        {
            ThingDef trap = f.def.techLevel >= TechLevel.Industrial
                ? DefDatabase<ThingDef>.GetNamedSilentFail("TrapIED_HighExplosive")
                : DefDatabase<ThingDef>.GetNamedSilentFail("TrapSpike");
            if (trap == null) return 0;
            var ring = rect.ExpandedBy(from + 11).ClipInsideMap(map).Cells.Where(c => !rect.ExpandedBy(from).Contains(c) && c.Standable(map) && c.GetEdifice(map) == null
                                                                            && !c.Roofed(map) && c.GetFirstPawn(map) == null).InRandomOrder().ToList();
            int placed = 0;
            var used = new List<IntVec3>();
            foreach (IntVec3 c in ring)
            {
                if (placed >= want) break;
                if (used.Any(u => u.DistanceToSquared(c) < 9)) continue;   // spread out
                Thing t = ThingMaker.MakeThing(trap, trap.MadeFromStuff ? (GenStuff.DefaultStuffFor(trap) ?? ThingDefOf.WoodLog) : null);
                t.SetFaction(f);
                GenSpawn.Spawn(t, c, map);
                used.Add(c);
                placed++;
                Traps++;
            }
            return placed;
        }
    }

    /// <summary>
    /// Keep the base's crew weapons manned: every 250 ticks, on a map where a hostile faction defends its base
    /// (LordJob_DefendBase), each of its mannable guns (crew-gun posts and mortars, vanilla's or ours) whose gunner is
    /// gone, down or no longer at it gets the nearest able defender within 30 cells as its new gunner (out of the
    /// defending lord, into his own ManTurrets lord, as vanilla mans its mortars). At most half the able defenders are
    /// tied to guns, so posts are never emptied for them.
    /// </summary>
    public static class CrewKeeper
    {
        public static int Replaced, Reloads, Loaded, NoCrew, CapHit;

        /// <summary>CE magazine (by reflection, CE stays optional): (current, size), or (-1, -1) without CE.</summary>
        internal static (int cur, int size) Mag(Building_Turret t, out ThingComp ammoUser)
        {
            ammoUser = null;
            Thing gun = t.GetType().GetProperty("Gun")?.GetValue(t) as Thing ?? (t as Building_TurretGun)?.gun;   // CE turrets are not Building_TurretGun
            if (!(gun is ThingWithComps g)) return (-1, -1);
            foreach (var comp in g.AllComps)
            {
                if (comp.GetType().Name != "CompAmmoUser") continue;
                ammoUser = comp;
                object size = comp.props?.GetType().GetField("magazineSize")?.GetValue(comp.props);
                object cur = comp.GetType().GetProperty("CurMagCount")?.GetValue(comp);
                return (cur == null ? -1 : Convert.ToInt32(cur), size == null ? -1 : Convert.ToInt32(size));
            }
            return (-1, -1);
        }

        /// <summary>Fill a CE gun's magazine outright (base generation: the guns start loaded).</summary>
        internal static void Fill(Building_Turret t)
        {
            var (cur, size) = Mag(t, out ThingComp au);
            if (au == null || size <= 0 || cur >= size) return;
            var prop = au.GetType().GetProperty("CurMagCount");
            if (prop != null && prop.CanWrite) { prop.SetValue(au, size); Loaded++; }
        }

        /// <summary>An empty manned gun reloads from its gunner's pack or ammo lying within 8 cells.</summary>
        private static bool Reload(Building_Turret t, Map map)
        {
            var (cur, size) = Mag(t, out ThingComp au);
            if (au == null || size <= 0 || cur != 0) return false;   // only a truly empty gun (CE may be reloading it itself)
            ThingDef ammo = Launchers.TurretAmmo(t.def.building?.turretGunDef, out int _);
            if (ammo == null) return false;
            Thing stack = GenRadial.RadialDistinctThingsAround(t.Position, map, 8f, true).FirstOrDefault(x => x.def == ammo);
            if (stack == null)
                foreach (Pawn p in map.mapPawns.SpawnedPawnsInFaction(t.Faction))
                {
                    if (p.Position.DistanceTo(t.Position) > 8f || p.inventory?.innerContainer == null) continue;
                    stack = p.inventory.innerContainer.FirstOrDefault(x => x.def == ammo);
                    if (stack != null) break;
                }
            if (stack == null) return false;
            int take = Math.Min(size, stack.stackCount);
            var prop = au.GetType().GetProperty("CurMagCount");
            if (prop == null || !prop.CanWrite) return false;
            prop.SetValue(au, take);
            if (take >= stack.stackCount) stack.Destroy(DestroyMode.Vanish); else stack.stackCount -= take;
            return true;
        }

        /// <summary>Lab readout: every mannable gun of the faction - manned, magazine, ammo within 8 cells.</summary>
        public static string Readout(Map map, Faction f)
        {
            var parts = new List<string>();
            foreach (Building b in map.listerBuildings.allBuildingsNonColonist)
            {
                if (b.Faction != f || !(b is Building_Turret t) || t.TryGetComp<CompMannable>() == null) continue;
                var (cur, size) = Mag(t, out ThingComp au);
                ThingDef ammo = Launchers.TurretAmmo(t.def.building?.turretGunDef, out int _);
                int near = ammo == null ? 0 : GenRadial.RadialDistinctThingsAround(t.Position, map, 8f, true).Where(x => x.def == ammo).Sum(x => x.stackCount);
                parts.Add(t.def.defName + (t.TryGetComp<CompMannable>().MannedNow ? " manned" : " UNMANNED") + " mag " + cur + "/" + size + " ammo(" + (ammo?.defName ?? "?") + ") near " + near);
            }
            return string.Join("; ", parts);
        }

        public static void Tick(Map map)
        {
            var s = TacticalAIMod.Settings;
            if (s == null || !s.baseFortify) return;
            foreach (Lord lord in map.lordManager.lords.ToList())
            {
                if (lord.faction == null || !lord.faction.HostileTo(Faction.OfPlayer) || !DefenceLords.IsDefence(lord)) continue;
                try { Keep(map, lord); } catch (Exception e) { TaiLog.Caught("CrewKeeper", e); }
            }
        }

        private static void Keep(Map map, Lord defend)
        {
            Faction f = defend.faction;
            var guns = map.listerBuildings.allBuildingsNonColonist.Where(b => b.Faction == f && b is Building_Turret && b.TryGetComp<CompMannable>() != null && !b.Destroyed).ToList();
            if (guns.Count == 0) return;
            var crewed = new HashSet<Thing>();
            int crewCount = 0;
            foreach (Lord l in map.lordManager.lords)
            {
                if (l.faction != f || !(l.LordJob is LordJob_ManTurrets)) continue;
                foreach (Pawn p in l.ownedPawns)
                {
                    if (p.Dead || p.Downed || !p.Spawned) continue;
                    crewCount++;
                    Thing g = guns.Where(x => !crewed.Contains(x) && x.Position.DistanceTo(p.Position) <= 12f).OrderBy(x => x.Position.DistanceToSquared(p.Position)).FirstOrDefault();   // fetching shells counts as at it
                    if (g != null) crewed.Add(g);
                }
            }
            // keep them loaded: CE guns start empty and a base's gunners do not reliably reload (the player's screenshot: several
            // mortars, none firing) - a manned gun with an empty magazine is filled from its gunner's pack or a stack of its
            // ammo within 8 cells, using that ammo up
            foreach (Thing g in guns) if (crewed.Contains(g)) { if (Reload((Building_Turret)g, map)) Reloads++; }
            // which guns get crews first: mortars while the attackers are still far off, direct-fire guns once they are close
            IntVec3 home = DefenceLords.Center(defend);
            float nearest = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Where(p => !p.Downed && !p.Dead && (p.RaceProps.Humanlike || p.RaceProps.IsMechanoid))
                                .Select(p => home.IsValid ? p.Position.DistanceTo(home) : 999f).DefaultIfEmpty(999f).Min();
            bool far = nearest > 30f;
            guns = guns.OrderBy(g => (g.def.building?.IsMortar == true) == far ? 0 : 1).ToList();
            var able = defend.ownedPawns.Where(p => p.Spawned && !p.Downed && !p.Dead && !p.InMentalState && p.RaceProps.Humanlike && !p.WorkTagIsDisabled(WorkTags.Violent)).ToList();
            int free = able.Count;
            foreach (Thing g in guns)
            {
                if (crewed.Contains(g)) continue;
                if ((crewCount + 1) * 2 > crewCount + free) { CapHit++; break; }   // at most half the able defenders on guns
                // a mortar gets the best shot within reach (Lab: base mortar gunners with Shooting 3-4), a direct-fire gun the nearest man
                var cand = able.Where(p => p.Position.DistanceTo(g.Position) <= 45f && p.CanReach(g, PathEndMode.Touch, Danger.Deadly));
                if (TownWall.Walled(map, f) && cand.Any(TownWall.Melee)) cand = cand.Where(TownWall.Melee).ToList();   // the archers stay at their slits
                Pawn crew = g.def.building?.IsMortar == true
                    ? cand.OrderByDescending(p => p.skills?.GetSkill(SkillDefOf.Shooting)?.Level ?? 0).ThenBy(p => p.Position.DistanceToSquared(g.Position)).FirstOrDefault()
                    : cand.OrderBy(p => p.Position.DistanceToSquared(g.Position)).FirstOrDefault();
                if (crew == null) { NoCrew++; continue; }
                able.Remove(crew);
                free--;
                crewCount++;
                defend.RemovePawn(crew);
                LordMaker.MakeNewLord(f, new LordJob_ManTurrets(), map, new[] { crew });
                Replaced++;
                if (TaiLog.Summary) TaiLog.Msg(f.Name + ": " + crew.LabelShort + " takes over the unmanned " + g.LabelShort);
            }
        }
    }

    /// <summary>
    /// Vanilla's mannedMortar picks any building tagged Artillery_MannedMortar at random; HSK tags 155 mm howitzers,
    /// missile systems and catapults so, and pirate bases got howitzers. Now a base's mortar is one of its own top tech
    /// level (the highest it has any of, at most its own): Medieval catapults, Industrial mortars, Spacer howitzers and
    /// missile systems.
    /// </summary>
    [HarmonyPatch(typeof(SymbolResolver_MannedMortar), nameof(SymbolResolver_MannedMortar.Resolve))]
    public static class Patch_BaseMortarTech
    {
        /// <summary>A base mortar of the faction's top tech level it has any of (at most its own).</summary>
        /// <remarks>Lab, 2026-12-19: a Brotherhood town of 8 killed ten colonists before one of them had a target, with a 130 mm
        /// missile system; others had 155 mm howitzers. A base's artillery is the ordinary mortar now; heavy: one howitzer, for a
        /// city with 20+ defenders. Missile and rocket systems are nobody's base mortar.</remarks>
        public static ThingDef MortarFor(Faction f, bool heavy = false)
        {
            TechLevel limit = heavy || f.def.techLevel < TechLevel.Industrial ? f.def.techLevel : TechLevel.Industrial;
            var all = DefDatabase<ThingDef>.AllDefsListForReading.Where(d => d.category == ThingCategory.Building && d.building != null && d.building.IsMortar
                          && d.building.buildingTags.Contains("Artillery_MannedMortar") && d.techLevel != TechLevel.Undefined && d.techLevel <= limit
                          && (d.techLevel <= TechLevel.Industrial || d.defName.IndexOf("Howitzer", StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            if (all.Count == 0) return null;
            TechLevel top = all.Max(d => d.techLevel);
            return all.Where(d => d.techLevel == top).RandomElement();
        }

        public static void Prefix(ref ResolveParams rp)
        {
            try
            {
                if (rp.mortarDef != null || TacticalAIMod.Settings?.baseFortify != true) return;
                Faction f = rp.faction;
                if (f == null) return;
                rp.mortarDef = MortarFor(f) ?? rp.mortarDef;
            }
            catch (Exception e) { TaiLog.Caught("Patch_BaseMortarTech", e); }
        }
    }
    /// <summary>
    /// Camps that are not built through the settlement symbol (work sites and the like) still get their emplacements
    /// removed: after a site map is generated, a camp's hostile turrets and mortars go (their gunners rejoin the defence).
    /// </summary>
    [HarmonyPatch(typeof(MapGenerator), nameof(MapGenerator.GenerateMap))]
    public static class Patch_CampsBare
    {
        public static void Postfix(Map __result)
        {
            try
            {
                var s = TacticalAIMod.Settings;
                if (s == null || !s.baseFortify || __result == null || !(__result.Parent is RimWorld.Planet.Site)) return;
                if (BaseFortify.KindOf(__result, 0) != BaseFortify.Kind.Camp) return;
                int n = 0;
                foreach (Building b in __result.listerBuildings.allBuildingsNonColonist.ToList())
                    if (b is Building_Turret && b.Faction != null && b.Faction.HostileTo(Faction.OfPlayer)) { b.Destroy(DestroyMode.Vanish); n++; }
                foreach (Lord l in __result.lordManager.lords.ToList())
                    if (l.LordJob is LordJob_ManTurrets && l.faction != null && l.faction.HostileTo(Faction.OfPlayer))
                    {
                        Lord defend = __result.lordManager.lords.FirstOrDefault(x => x.faction == l.faction && x != l && !(x.LordJob is LordJob_ManTurrets));
                        foreach (Pawn p in l.ownedPawns.ToList()) { l.RemovePawn(p); defend?.AddPawn(p); }
                    }
                // and the camp kit for the camp's faction (mines, sandbag arcs, guard animals), unless the settlement path gave it one
                var people = __result.mapPawns.AllPawnsSpawned.Where(p => p.RaceProps.Humanlike && p.Faction != null && p.Faction.HostileTo(Faction.OfPlayer)).ToList();
                Faction cf = people.GroupBy(p => p.Faction).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
                string kit = "";
                if (cf != null && BaseFortify.LastKitMap != __result.uniqueID)   // not "has sandbags": work sites come with vanilla's own (Lab worldchain)
                {
                    IntVec3 c = new IntVec3((int)people.Where(p => p.Faction == cf).Average(p => p.Position.x), 0, (int)people.Where(p => p.Faction == cf).Average(p => p.Position.z));
                    BaseFortify.CampKit(__result, c, 10, cf, people.Count(p => p.Faction == cf));
                    kit = ", camp kit: " + BaseFortify.CampLast;
                }
                if (TaiLog.Summary) TaiLog.Msg("camp: " + n + " emplacements removed" + kit + " (" + __result.Parent.Label + ")");
            }
            catch (Exception e) { TaiLog.Caught("Patch_CampsBare", e); }
        }
    }

    [HarmonyPatch(typeof(SymbolResolver_Settlement), nameof(SymbolResolver_Settlement.Resolve))]
    public static class Patch_FortifyNote
    {
        public static void Prefix(ResolveParams rp) { try { BaseFortify.Note(rp); } catch (Exception e) { TaiLog.Caught("BaseFortify.Note", e); } }
    }

    [HarmonyPatch(typeof(BaseGen), nameof(BaseGen.Generate))]
    public static class Patch_FortifyAfterGenerate
    {
        public static void Postfix() => BaseFortify.AfterGenerate();
    }
}
