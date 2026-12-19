using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// A toll checkpoint on a road (Martin 2026-12-19: "the caravan will be on a map with a road ... in front of it is a
    /// checkpoint with weapons and defenders that are all in defensive positions ... a prompt ... pay the toll or fight
    /// through. If they don't have enough money, they have to give up something else of value ... a pawn or something they
    /// have with them").
    ///
    /// When vanilla's ambush by a hostile faction meets a caravan on a road tile, it is a checkpoint instead of an ambush
    /// with checkpointChance (not for a revenge, nor for a group that has hardly any guns). The map has the road; the
    /// caravan stands on it, the checkpoint some 28 cells further on: a barrier across the road, a crew gun or two behind
    /// sandbags, a guard hut with the takings, mines on the shoulders, everybody in position. The game is paused and the
    /// player chooses: silver, goods, an animal, a person, or fight. Paid, the caravan is let through and goes on to where
    /// it was going; refused, the checkpoint opens fire. A scout who saw it in time can also turn the caravan round.
    /// </summary>
    public static class Checkpoint
    {
        public static int Made, Paid, Refused, TurnedRound;
        public static string LastWhy = "", LastPaid = "";
        public static bool ForceNext;   // Lab

        public static bool OnRoad(PlanetTile tile)
        {
            if (!tile.Valid) return false;
            var near = new List<PlanetTile>();
            Find.WorldGrid.GetTileNeighbors(tile, near);
            return near.Any(n => Find.WorldGrid.GetRoadDef(tile, n) != null);
        }

        public static bool Wanted(Caravan caravan, Faction f, List<Pawn> enemies)
        {
            var s = TacticalAIMod.Settings;
            if (ForceNext) { ForceNext = false; return true; }
            if (s == null || !s.checkpoints || caravan == null || f == null || !f.def.humanlikeFaction || !OnRoad(caravan.Tile)) return false;
            if (enemies.Count(p => p.RaceProps.Humanlike) < 3 || Ambush.MostlyBlades(enemies) || Temperament.IsWave(f)) return false;
            return Rand.Chance(s.checkpointChance);
        }

        // ---------------- the place ----------------

        /// <summary>Build it and put everybody in place. dest: where the caravan was going (it goes on there once let through).</summary>
        public static void Setup(Map map, List<Pawn> enemies, Faction f, PlanetTile dest)
        {
            var ours = Ours(map);
            if (!FindSpots(map, ours, out IntVec3 start, out IntVec3 cp, out Vector3 dir)) { start = map.Center; dir = Vector3.right; cp = (start.ToVector3() + dir * 28f).ToIntVec3().ClampInsideMap(map); }
            var side = new Vector3(-dir.z, 0f, dir.x);
            Vector3 at = cp.ToVector3();
            foreach (Pawn p in ours)
            {
                IntVec3 c = CellFinder.RandomClosewalkCellNear(start, map, 4);
                p.Position = c;
                p.Notify_Teleported();
            }
            TechLevel tech = f.def.techLevel;
            Clear(map, cp, 13f);
            // the barrier: across the road and its shoulders, one gap on the road itself
            for (int k = -7; k <= 7; k++)
                if (k != 0) Build(map, f, ThingDefOf.Sandbags, ThingDefOf.Cloth, (at + side * k).ToIntVec3(), Rot4.North);
            foreach (int k in new[] { -8, 8 }) Build(map, f, ThingDefOf.TorchLamp, null, (at + side * k + dir).ToIntVec3(), Rot4.North);

            // the guns: facing the caravan, sandbags before them
            var people = enemies.Where(p => p.RaceProps.Humanlike).ToList();
            var free = people.OrderByDescending(p => p.equipment?.Primary?.def.Verbs?.FirstOrDefault()?.range ?? 0f).ToList();
            Rot4 face = Rot4.FromAngleFlat((-dir).AngleFlat());
            int guns = tech < TechLevel.Medieval ? 0 : people.Count >= 8 ? 2 : people.Count >= 4 ? 1 : 0, placed = 0;
            var crews = new List<(Pawn p, IntVec3 c)>();
            var kinds = CrewWeapons.BaseCandidatesFor(tech).Where(d => d.defName.IndexOf("TOW", StringComparison.Ordinal) < 0 && d.defName.IndexOf("SPG", StringComparison.Ordinal) < 0
                                                                        && d.defName.IndexOf("Missile", StringComparison.OrdinalIgnoreCase) < 0 && d.defName.IndexOf("Cannon", StringComparison.OrdinalIgnoreCase) < 0).ToList();
            for (int g = 0; g < guns && kinds.Count > 0; g++)
            {
                ThingDef def = kinds.RandomElement();
                IntVec3 want = (at + dir * 3f + side * (g == 0 ? 5f : -5f)).ToIntVec3();
                IntVec3 c = GenRadial.RadialCellsAround(want, 3f, true).FirstOrDefault(x => x.InBounds(map) && Vector3.Dot(x.ToVector3() - at, dir) >= 2f && BaseFortify.FootprintFree(map, def, x, face));
                if (c == default) continue;
                Thing gun = ThingMaker.MakeThing(def, def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null);
                gun.SetFaction(f);
                GenSpawn.Spawn(gun, c, map, face);
                placed++;
                if (gun is Building_Turret t) CrewKeeper.Fill(t);
                ThingDef ammo = Launchers.TurretAmmo(def.building?.turretGunDef, out int mag);
                if (ammo != null)
                {
                    Thing a = ThingMaker.MakeThing(ammo);
                    a.stackCount = Mathf.Min(ammo.stackLimit, Math.Max(50, mag * 4));
                    GenPlace.TryPlaceThing(a, (c.ToVector3() + dir * 2f).ToIntVec3().ClampInsideMap(map), map, ThingPlaceMode.Near);
                }
                Pawn crew = free.LastOrDefault();   // the shortest gun: he is worth more at this one
                if (crew == null) continue;
                free.Remove(crew);
                IntVec3 seat = ThingUtility.InteractionCellWhenAt(def, c, face, map);
                crews.Add((crew, seat.IsValid && seat.InBounds(map) && seat.Standable(map) ? seat : c));
            }

            int hut = Hut(map, f, (at + dir * 11f + side * 9f).ToIntVec3(), tech);

            // everybody else: the first behind the barrier either side of the gap, then the long guns further back
            var posts = new Dictionary<Pawn, IntVec3>();
            var taken = new HashSet<IntVec3>(crews.Select(x => x.c));
            int n = 0;
            foreach (Pawn p in Enumerable.Reverse(free))
            {
                int row = n / 6;
                float off = (2f + (n % 6) / 2 * 2f) * (n % 2 == 0 ? 1f : -1f);
                Vector3 want = at + dir * (1f + row * 5f) + side * off;
                IntVec3 c = GenRadial.RadialCellsAround(want.ToIntVec3().ClampInsideMap(map), 4f, true).FirstOrDefault(x => x.InBounds(map) && x.Standable(map) && x.GetEdifice(map) == null && !taken.Contains(x) && Vector3.Dot(x.ToVector3() - at, dir) >= 0.9f);
                if (c == default) c = CellFinder.RandomClosewalkCellNear((at + dir * 6f).ToIntVec3().ClampInsideMap(map), map, 6);
                taken.Add(c);
                posts[p] = c;
                n++;
            }
            foreach (Pawn p in enemies.Where(x => !x.RaceProps.Humanlike)) posts[p] = CellFinder.RandomClosewalkCellNear((at + dir * 7f).ToIntVec3().ClampInsideMap(map), map, 5);
            foreach (var kv in posts) GenSpawn.Spawn(kv.Key, kv.Value, map, face);
            foreach (var x in crews) GenSpawn.Spawn(x.p, x.c, map, face);

            // mines on the shoulders, off the road: going round it has its price
            ThingDef trap = DefDatabase<ThingDef>.GetNamedSilentFail(tech >= TechLevel.Industrial ? "TrapIED_HighExplosive" : "TrapSpike");
            int mines = 0;
            if (trap != null)
                for (int i = 0; i < 10; i++)
                    if (Build(map, f, trap, trap.MadeFromStuff ? (GenStuff.DefaultStuffFor(trap) ?? ThingDefOf.WoodLog) : null, (at + dir * Rand.Range(-6f, 6f) + side * ((i % 2 == 0 ? 1f : -1f) * Rand.Range(10f, 19f))).ToIntVec3(), Rot4.North)) mines++;

            Pawn leader = people.OrderByDescending(p => p.skills?.GetSkill(SkillDefOf.Intellectual)?.Level ?? 0).FirstOrDefault();
            float competence = leader == null ? 0.3f : Competence.Combine(Competence.TechCeiling(tech), Competence.Intelligence(leader, out _));
            LordMaker.MakeNewLord(f, new LordJob_HSKTAI_Checkpoint(f, posts, cp, competence), map, posts.Keys.ToList());
            foreach (var x in crews) LordMaker.MakeNewLord(f, new LordJob_ManTurrets(), map, new[] { x.p });

            Pawn scout = ours.Where(p => p.RaceProps.Humanlike && !p.Downed).OrderByDescending(Ambush.ScoutSkill).FirstOrDefault();
            bool seen = scout != null && Rand.Chance(Mathf.Clamp(0.25f + Ambush.ScoutSkill(scout) * 0.04f, 0.1f, 0.9f));   // a lit barrier on a road is no hidden ambush
            Made++;
            LastWhy = f.def.defName + " checkpoint (" + tech + ", " + enemies.Count + " people, " + placed + " guns, " + mines + " mines, hut " + hut + "), caravan at " + start + ", barrier at " + cp + (seen ? ", seen in time by " + scout.LabelShort : "");
            if (TaiLog.Summary) TaiLog.Msg(LastWhy);
            CheckpointToll.Ask(map, f, seen, dest);
        }

        internal static List<Pawn> Ours(Map map) => map.mapPawns.AllPawnsSpawned.Where(p => p.Faction == Faction.OfPlayer || p.HostFaction == Faction.OfPlayer).ToList();

        /// <summary>The caravan's place and the barrier's on the road the game laid (GenStep_Roads keeps its course), else a track of our own.</summary>
        private static bool FindSpots(Map map, List<Pawn> ours, out IntVec3 start, out IntVec3 cp, out Vector3 dir)
        {
            start = cp = IntVec3.Invalid; dir = Vector3.right;
            var road = OnRoad(map.Tile) ? GenStep_Roads.paths.Where(p => p.Count > 60 && p.All(c => c.InBounds(map))).OrderByDescending(p => p.Count).FirstOrDefault() : null;
            IntVec3 mid = ours.Count > 0 ? new IntVec3((int)ours.Average(p => p.Position.x), 0, (int)ours.Average(p => p.Position.z)) : map.Center;
            if (road != null)
            {
                bool flip = Rand.Bool;
                for (int pass = 0; pass < 2; pass++, flip = !flip)
                {
                    var r = flip ? Enumerable.Reverse(road).ToList() : road;
                    int half = r.Count / 2;
                    foreach (int i in Enumerable.Range(0, r.Count).OrderBy(x => Math.Abs(x - half)).Take(60))
                    {
                        // 24-34 cells further along: a stretch with room for the barrier and a clear view down the road
                        int j = r.FindIndex(i, c => c.DistanceTo(r[i]) >= 28f);
                        if (j < 0 || !Room(map, r[j]) || !r[i].Standable(map) || r[j].DistanceToEdge(map) < 18 || r[i].DistanceToEdge(map) < 12) continue;
                        if (!GenSight.LineOfSight(r[i], r[j], map, true)) continue;
                        start = r[i]; cp = r[j];
                        // square to the road where the barrier stands, not to the line between the two
                        IntVec3 before = r[Math.Max(0, j - 6)];
                        dir = (cp - before).ToVector3().normalized;
                        if (dir == Vector3.zero) dir = (cp - start).ToVector3().normalized;
                        return true;
                    }
                }
            }
            // no road on the map (a path that could not be laid, a map without the step): a dirt track through the caravan
            for (int a = 0; a < 16; a++)
            {
                Vector3 d = Quaternion.AngleAxis(a * 22.5f + Rand.Range(0f, 10f), Vector3.up) * Vector3.right;
                IntVec3 c = (mid.ToVector3() + d * 28f).ToIntVec3();
                if (!c.InBounds(map) || c.DistanceToEdge(map) < 18 || !Room(map, c) || !map.reachability.CanReach(mid, c, PathEndMode.OnCell, TraverseParms.For(TraverseMode.PassDoors))) continue;
                start = mid; cp = c; dir = d.normalized;
                var across = new Vector3(-dir.z, 0f, dir.x);
                TerrainDef dirt = DefDatabase<TerrainDef>.GetNamedSilentFail("PackedDirt");
                if (dirt != null)
                    for (float k = -60f; k <= 90f; k += 0.5f)
                        for (int w = -1; w <= 1; w++)
                        {
                            IntVec3 x = (mid.ToVector3() + dir * k + across * w).ToIntVec3();
                            if (x.InBounds(map) && x.GetTerrain(map).natural && !x.GetTerrain(map).IsWater && x.GetEdifice(map) == null) map.terrainGrid.SetTerrain(x, dirt);
                        }
                return true;
            }
            return false;
        }

        /// <summary>At least 70% of the ground within 9 cells can be built on.</summary>
        private static bool Room(Map map, IntVec3 c)
        {
            int ok = 0, all = 0;
            foreach (IntVec3 x in GenRadial.RadialCellsAround(c, 9f, true))
            {
                all++;
                if (x.InBounds(map) && x.Walkable(map) && !x.GetTerrain(map).IsWater && x.GetEdifice(map) == null) ok++;
            }
            return ok >= all * 0.7f;
        }

        /// <summary>Trees, bushes and loose rock go: they keep their field of fire clear.</summary>
        private static void Clear(Map map, IntVec3 at, float radius)
        {
            foreach (IntVec3 c in GenRadial.RadialCellsAround(at, radius, true))
            {
                if (!c.InBounds(map)) continue;
                foreach (Thing t in c.GetThingList(map).ToList())
                    if (t is Plant || (t.def.category == ThingCategory.Item && t.def.thingCategories?.Any(x => x.defName.Contains("Chunk")) == true)) t.Destroy(DestroyMode.Vanish);
            }
        }

        private static bool Build(Map map, Faction f, ThingDef def, ThingDef stuff, IntVec3 c, Rot4 rot)
        {
            if (def == null || !c.InBounds(map) || !c.Standable(map) || c.GetEdifice(map) != null || c.GetFirstPawn(map) != null || !GenConstruct.CanBuildOnTerrain(def, c, map, rot)) return false;
            Thing t = ThingMaker.MakeThing(def, def.MadeFromStuff ? stuff ?? GenStuff.DefaultStuffFor(def) : null);
            t.SetFaction(f);
            GenSpawn.Spawn(t, c, map, rot);
            t.TryGetComp<CompRefuelable>()?.Refuel(20f);
            return true;
        }

        /// <summary>A guard hut, 5x5, its door towards the road, with what earlier travellers paid. Returns the silver in it.</summary>
        private static int Hut(Map map, Faction f, IntVec3 center, TechLevel tech)
        {
            CellRect r = CellRect.CenteredOn(center, 2);
            if (!r.InBounds(map) || r.Cells.Any(c => c.GetEdifice(map) != null || !c.Walkable(map) || c.GetTerrain(map).IsWater || c.GetFirstPawn(map) != null)) return 0;
            ThingDef stuff = tech >= TechLevel.Industrial ? ThingDefOf.Steel : ThingDefOf.WoodLog;
            foreach (IntVec3 c in r) foreach (Thing t in c.GetThingList(map).ToList()) if (t is Plant || t.def.category == ThingCategory.Item) t.Destroy(DestroyMode.Vanish);
            IntVec3 door = new IntVec3(r.CenterCell.x, 0, r.minZ);
            foreach (IntVec3 c in r.EdgeCells) Build(map, f, c == door ? ThingDefOf.Door : ThingDefOf.Wall, stuff, c, Rot4.North);
            foreach (IntVec3 c in r) map.roofGrid.SetRoof(c, RoofDefOf.RoofConstructed);
            Thing box = ThingMaker.MakeThing(ThingDefOf.Silver);
            box.stackCount = Rand.RangeInclusive(80, 400);
            GenPlace.TryPlaceThing(box, r.CenterCell, map, ThingPlaceMode.Near);
            return box.stackCount;
        }
    }

    /// <summary>The choice at the barrier: what they ask, what they take instead, and what happens then.</summary>
    public static class CheckpointToll
    {
        private static IEnumerable<Pawn> Animals(Map map) => Checkpoint.Ours(map).Where(p => p.RaceProps.Animal);
        private static List<Pawn> Free(Map map) => Checkpoint.Ours(map).Where(p => p.IsFreeColonist && !p.IsQuestLodger()).ToList();

        /// <summary>Who could be handed over: prisoners and slaves first, then colonists - never the last one, never a guest of a quest.</summary>
        public static List<Pawn> People(Map map)
        {
            var l = Checkpoint.Ours(map).Where(p => p.RaceProps.Humanlike && !p.IsQuestLodger() && (p.IsPrisonerOfColony || p.IsSlaveOfColony)).ToList();
            var free = Free(map).Where(p => !p.IsSlaveOfColony).ToList();
            if (free.Count >= 2) l.AddRange(free);
            return l;
        }

        /// <summary>What the caravan carries in its packs (not what they wear or hold).</summary>
        private static List<Thing> Goods(Map map) => Checkpoint.Ours(map).Where(p => p.inventory != null).SelectMany(p => p.inventory.innerContainer).Where(t => !(t is Pawn) && t.def != ThingDefOf.Silver && t.MarketValue * t.stackCount >= 1f).ToList();
        private static List<Thing> Silver(Map map) => Checkpoint.Ours(map).Where(p => p.inventory != null).SelectMany(p => p.inventory.innerContainer).Where(t => t.def == ThingDefOf.Silver).ToList();

        public static int Demand(Map map)
        {
            float carried = Goods(map).Sum(t => t.MarketValue * t.stackCount) + Silver(map).Sum(t => t.stackCount);
            int people = Checkpoint.Ours(map).Count(p => p.RaceProps.Humanlike), animals = Animals(map).Count();
            int social = Free(map).Select(p => p.skills?.GetSkill(SkillDefOf.Social)?.Level ?? 0).DefaultIfEmpty(0).Max();   // the best talker brings it down, 1.5% a level
            float d = Mathf.Clamp(carried * 0.12f + people * 25f + animals * 10f, 100f, 2500f) * TacticalAIMod.Settings.checkpointToll * (1f - Mathf.Min(0.3f, social * 0.015f));
            return Mathf.Max(20, Mathf.RoundToInt(d / 10f) * 10);
        }

        /// <summary>All the silver, and goods for the rest at four fifths of their value; null if that does not cover it.</summary>
        public static List<ThingCount> GoodsFor(Map map, int demand)
        {
            var take = new List<ThingCount>();
            float left = demand;
            foreach (Thing t in Silver(map)) { if (left <= 0f) break; int n = Mathf.Min(t.stackCount, Mathf.CeilToInt(left)); take.Add(new ThingCount(t, n)); left -= n; }
            foreach (Thing t in Goods(map).OrderByDescending(x => x.MarketValue * x.stackCount))
            {
                if (left <= 0.5f) break;
                float each = t.MarketValue * 0.8f;
                int n = Mathf.Clamp(Mathf.CeilToInt(left / each), 1, t.stackCount);
                take.Add(new ThingCount(t, n));
                left -= n * each;
            }
            return left <= 0.5f ? take : null;
        }

        /// <summary>Animals that cover it: each one that does alone (three quarters of the toll will do), else the fewest together.</summary>
        public static List<List<Pawn>> AnimalsFor(Map map, int demand)
        {
            var all = Animals(map).OrderBy(p => p.MarketValue).ToList();
            var one = all.Where(p => p.MarketValue >= demand * 0.75f).Select(p => new List<Pawn> { p }).ToList();
            if (one.Count > 0) return one;
            var some = new List<Pawn>();
            foreach (Pawn p in Enumerable.Reverse(all)) { some.Add(p); if (some.Sum(x => x.MarketValue) >= demand * 0.75f) return new List<List<Pawn>> { some }; }
            return new List<List<Pawn>>();
        }

        public static void Ask(Map map, Faction f, bool seen, PlanetTile dest)
        {
            if (AILab.Active) { Lab(map, f, seen, dest); return; }
            CameraJumper.TryJump(Checkpoint.Ours(map).First());
            Find.WindowStack.Add(Window(map, f, seen, dest));
        }

        internal static Dialog_NodeTree Window(Map map, Faction f, bool seen, PlanetTile dest) =>
            new Dialog_NodeTreeWithFactionInfo(Tree(map, f, seen, dest), f, delayInteractivity: true, radioMode: false, title: "HSKTAI_CheckpointTitle".Translate(f.Name));

        private static DiaNode Tree(Map map, Faction f, bool seen, PlanetTile dest)
        {
            int demand = Demand(map), have = Silver(map).Sum(t => t.stackCount);
            var root = new DiaNode("HSKTAI_CheckpointText".Translate(f.NameColored, demand, have));
            void Option(DiaNode node, string label, Action act, string disabled = null)
            {
                var o = new DiaOption(label) { action = act, resolveTree = true };
                if (disabled != null) o.Disable(disabled);
                node.options.Add(o);
            }
            DiaOption Back() => new DiaOption("HSKTAI_CheckpointBack".Translate()) { linkLateBind = () => root };

            Option(root, "HSKTAI_TollPay".Translate(demand), () => PaySilver(map, f, demand, dest), have >= demand ? null : "HSKTAI_TollNotEnough".Translate().Resolve());

            var goods = GoodsFor(map, demand);
            if (goods != null && goods.Any(x => x.Thing.def != ThingDefOf.Silver) || have < demand)
            {
                var o = new DiaOption("HSKTAI_CheckpointGoods".Translate());
                if (goods == null) o.Disable("HSKTAI_CheckpointGoodsNone".Translate());
                else
                {
                    var node = new DiaNode("HSKTAI_CheckpointGoodsText".Translate(GenLabel.ThingsLabel(goods)));
                    Option(node, "HSKTAI_CheckpointGive".Translate(), () => PayGoods(map, f, goods, dest));
                    node.options.Add(Back());
                    o.link = node;
                }
                root.options.Add(o);
            }
            var animals = AnimalsFor(map, demand);
            if (animals.Count > 0)
            {
                var node = new DiaNode("HSKTAI_CheckpointAnimalText".Translate());
                foreach (var set in animals.Take(8)) { var s = set; Option(node, s.Select(p => p.LabelShortCap + " (" + p.KindLabel + ", " + p.MarketValue.ToStringMoney() + ")").ToCommaList(), () => PayPawns(map, f, s, dest)); }
                node.options.Add(Back());
                root.options.Add(new DiaOption("HSKTAI_CheckpointAnimal".Translate()) { link = node });
            }
            var people = People(map);
            if (people.Count > 0)
            {
                var node = new DiaNode("HSKTAI_CheckpointPersonText".Translate(f.NameColored));
                foreach (Pawn p in people.Take(12))
                {
                    Pawn who = p;
                    string role = who.IsPrisonerOfColony ? "HSKTAI_CheckpointPrisoner".Translate().Resolve() : who.IsSlaveOfColony ? "HSKTAI_CheckpointSlave".Translate().Resolve() : "HSKTAI_CheckpointColonist".Translate().Resolve();
                    Option(node, who.LabelShortCap + " (" + role + ")", () => PayPawns(map, f, new List<Pawn> { who }, dest));
                }
                node.options.Add(Back());
                root.options.Add(new DiaOption("HSKTAI_CheckpointPerson".Translate()) { link = node });
            }
            if (seen) Option(root, "HSKTAI_CheckpointTurn".Translate(), () => { Checkpoint.TurnedRound++; Checkpoint.LastPaid = "turned round"; LetGo(map, PlanetTile.Invalid, "HSKTAI_CheckpointTurned".Translate(), stop: true); });
            Option(root, "HSKTAI_CheckpointFight".Translate(), () => Refuse(map));
            return root;
        }

        private static void Refuse(Map map) { Checkpoint.Refused++; Checkpoint.LastPaid = "refused"; }

        private static void PaySilver(Map map, Faction f, int demand, PlanetTile dest)
        {
            Take(Silver(map).Select(t => new ThingCount(t, t.stackCount)).ToList(), demand);
            Done(map, f, demand + " silver", dest);
        }

        private static void Take(List<ThingCount> from, int max)
        {
            foreach (ThingCount x in from) { if (max <= 0) return; int n = Mathf.Min(max, x.Count); x.Thing.SplitOff(n).Destroy(); max -= n; }
        }

        private static void PayGoods(Map map, Faction f, List<ThingCount> goods, PlanetTile dest)
        {
            string what = goods.Select(x => x.Thing.LabelCapNoCount + " x" + x.Count).ToCommaList();
            foreach (ThingCount x in goods) x.Thing.SplitOff(x.Count).Destroy();
            Done(map, f, what, dest);
        }

        private static void PayPawns(Map map, Faction f, List<Pawn> pawns, PlanetTile dest)
        {
            string what = pawns.Select(p => p.LabelShort).ToCommaList();
            foreach (Pawn p in pawns)
            {
                // what they carry for the caravan stays with it, as in vanilla's demand
                var carriers = Checkpoint.Ours(map).Where(c => !pawns.Contains(c) && c.inventory != null).OrderByDescending(MassUtility.FreeSpace).ToList();
                if (p.inventory != null && carriers.Count > 0)
                    foreach (Thing t in p.inventory.innerContainer.ToList())
                        p.inventory.innerContainer.TryTransferToContainer(t, carriers.MaxBy(MassUtility.FreeSpace).inventory.innerContainer, t.stackCount, out _);
                if (p.RaceProps.Humanlike && p.Faction != f) { f.kidnapped.Kidnap(p, null); continue; }   // theirs now: they may win them over, or you get them back
                if (p.RaceProps.Humanlike) p.guest?.SetGuestStatus(null);   // one of their own, your prisoner: free
                p.DeSpawnOrDeselect();
                if (p.RaceProps.Animal) p.SetFaction(f);
                if (!Find.WorldPawns.Contains(p)) Find.WorldPawns.PassToWorld(p);
            }
            Done(map, f, what, dest);
        }

        private static void Done(Map map, Faction f, string what, PlanetTile dest)
        {
            Checkpoint.Paid++;
            Checkpoint.LastPaid = what;
            if (TaiLog.Summary) TaiLog.Msg("checkpoint: paid with " + what);
            LetGo(map, dest, "HSKTAI_CheckpointPassed".Translate(f.Name, what));
        }

        /// <summary>Through the barrier (or back the way it came): the caravan is on the world map again and goes on to where it was going.</summary>
        private static void LetGo(Map map, PlanetTile dest, TaggedString message, bool stop = false)
        {
            var go = Checkpoint.Ours(map);
            PlanetTile tile = map.Tile;
            Caravan c = CaravanExitMapUtility.ExitMapAndCreateCaravan(go, Faction.OfPlayer, tile, tile, PlanetTile.Invalid, sendMessage: false);
            if (c != null && stop) c.pather.StopDead();   // the game remembers where it was going and sends it on, past the checkpoint
            else if (c != null && dest.Valid && dest != c.Tile) c.pather.StartPath(dest, null, repathImmediately: true);
            Messages.Message(message.Resolve(), c == null ? LookTargets.Invalid : new LookTargets(c), MessageTypeDefOf.NeutralEvent);
            if (c != null && !AILab.Active) CameraJumper.TryJumpAndSelect(c);
        }

        /// <summary>The Lab presses the options of the window itself, by its setting ambushToll: pay, goods, animal, person, turn; anything else fights.</summary>
        private static void Lab(Map map, Faction f, bool seen, PlanetTile dest)
        {
            string a = AILab.Config.ambushToll ?? "";
            DiaNode root = Tree(map, f, seen || a == "turn", dest);
            string key = a == "pay" ? "HSKTAI_TollPay" : a == "goods" ? "HSKTAI_CheckpointGoods" : a == "animal" ? "HSKTAI_CheckpointAnimal" : a == "person" ? "HSKTAI_CheckpointPerson" : a == "turn" ? "HSKTAI_CheckpointTurn" : "HSKTAI_CheckpointFight";
            var text = AccessTools.Field(typeof(DiaOption), "text");
            TaiLog.Lab("checkpoint window: " + root.text.Resolve().Replace("\n", " ") + " | " + string.Join(" / ", root.options.Select(o => (string)text.GetValue(o) + (o.disabled ? " [" + o.disabledReason + "]" : ""))) + " | answer: " + a);
            DiaOption pick = root.options.FirstOrDefault(o => (string)text.GetValue(o) == key.Translate(Demand(map)).Resolve());
            if (pick?.link != null)
            {
                TaiLog.Lab("checkpoint window, next page: " + pick.link.text.Resolve().Replace("\n", " ") + " | " + string.Join(" / ", pick.link.options.Select(o => (string)text.GetValue(o))));
                pick = a == "person" ? pick.link.options[pick.link.options.Count - 2] : pick.link.options[0];   // the last but one: the last is Back
            }
            if (pick?.action == null || pick.disabled) { TaiLog.Error("AI Lab (checkpoint): the window has no usable option for " + a); Refuse(map); return; }
            pick.action();
        }
    }
    /// <summary>
    /// The people at the barrier: each holds his post and fires from it. They do not chase: only when half of the caravan is
    /// down do they come out for the rest. They leave the checkpoint when 45-70% of them are down (by the commander).
    /// Gunners have their own lord (ManTurrets), as at a base.
    /// </summary>
    public class LordJob_HSKTAI_Checkpoint : LordJob
    {
        private Faction faction;
        private Dictionary<Pawn, IntVec3> posts = new Dictionary<Pawn, IntVec3>();
        private IntVec3 at;
        private float competence;
        private List<Pawn> postPawns; private List<IntVec3> postCells;

        public LordJob_HSKTAI_Checkpoint() { }
        public LordJob_HSKTAI_Checkpoint(Faction f, Dictionary<Pawn, IntVec3> posts, IntVec3 at, float competence) { faction = f; this.posts = posts; this.at = at; this.competence = competence; }
        public override bool AddFleeToil => false;   // the withdrawal below
        public IntVec3 PostOf(Pawn p) => posts.TryGetValue(p, out IntVec3 c) ? c : at;

        public override StateGraph CreateGraph()
        {
            var g = new StateGraph();
            var hold = new LordToil_HSKTAI_CheckpointHold();
            g.AddToil(hold);
            var press = new LordToil_AssaultColony(attackDownedIfStarving: false, canPickUpOpportunisticWeapons: true);
            g.AddToil(press);
            var leave = new LordToil_ExitMap(LocomotionUrgency.Jog, canDig: false, interruptCurrentJob: true) { useAvoidGrid = true };
            g.AddToil(leave);
            var t1 = new Transition(hold, press);
            t1.AddTrigger(new Trigger_TickCondition(Broken, 120));
            t1.AddPostAction(new TransitionAction_EndAllJobs());
            g.AddTransition(t1);
            var t2 = new Transition(hold, leave);
            t2.AddSource(press);
            t2.AddTrigger(new Trigger_FractionPawnsLost(Mathf.Lerp(0.45f, 0.7f, competence)));
            t2.AddPostAction(new TransitionAction_Message("HSKTAI_CheckpointLost".Translate(faction?.Name ?? "?")));
            g.AddTransition(t2);
            return g;
        }

        private bool Broken()
        {
            var mine = Map?.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Where(p => p.RaceProps.Humanlike).ToList();
            return mine != null && mine.Count > 0 && mine.Count(p => p.Downed) >= mine.Count * 0.5f;
        }

        public override void ExposeData()
        {
            Scribe_References.Look(ref faction, "faction");
            Scribe_Values.Look(ref at, "at");
            Scribe_Values.Look(ref competence, "competence", 0.5f);
            if (Scribe.mode == LoadSaveMode.Saving) posts.RemoveAll(x => x.Key == null || x.Key.Dead || x.Key.Destroyed);
            Scribe_Collections.Look(ref posts, "posts", LookMode.Reference, LookMode.Value, ref postPawns, ref postCells);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && posts == null) posts = new Dictionary<Pawn, IntVec3>();
        }
    }

    public class LordToil_HSKTAI_CheckpointHold : LordToil
    {
        public override bool ForceHighStoryDanger => true;
        public override void UpdateAllDuties()
        {
            var job = lord.LordJob as LordJob_HSKTAI_Checkpoint;
            foreach (Pawn p in lord.ownedPawns) p.mindState.duty = new PawnDuty(DutyDefOf.Defend, job?.PostOf(p) ?? p.Position, 2f);
        }
    }
}
