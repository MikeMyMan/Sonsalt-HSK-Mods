using System;
using System.Collections.Generic;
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
    /// Medieval towns and cities (playtest 2026-12-19: "Look at the medieval towns and how to better defend them? In this
    /// case, probably walls and other things might be able to help"). In the Lab ten riflemen took them without a loss: two
    /// thirds of the defenders carry hand weapons, stood at the front sandbags and then charged across open ground.
    ///
    /// - A stone wall around the place, five cells out, with firing bays (three of CE's embrasures side by side) every six cells and before its
    ///   crew guns, one gate (a city: two), spikes outside the gate, and the trees and bushes before it cleared.
    /// - Three in five of the defenders are archers: hand-weapon fighters beyond that are exchanged for the faction's own
    ///   ranged kind.
    /// - Archers wait behind the solid wall beside their slit until an attacker is in reach of their bow, then step up to it:
    ///   rifles cannot pick them off from afar. The others wait inside by the gate, out of the line of the slits, and
    ///   go for whoever comes close or gets in (DefencePosts asks Posts).
    /// - While the wall has its slits they do not charge out (DefenceHold).
    /// The slits on the map say whether a place is walled, so nothing extra is saved.
    /// </summary>
    public static class TownWall
    {
        public const int Out = 5;
        public static int Walls, Slits, Gates, Rearmed, Gaps;
        public static string LastWhy = "";

        private static ThingDef slitDef;
        private static ThingDef SlitDef => slitDef ?? (slitDef = DefDatabase<ThingDef>.GetNamedSilentFail("CE_Embrasure"));

        public static bool Wanted(Faction f, BaseFortify.Kind kind) => TacticalAIMod.Settings.medievalWalls && SlitDef != null && f.def.techLevel == TechLevel.Medieval && (kind == BaseFortify.Kind.Town || kind == BaseFortify.Kind.City);

        // ---------------- archers ----------------

        private static float Reach(Pawn p) { Verb v = p.equipment?.PrimaryEq?.PrimaryVerb; return v == null || v.IsMeleeAttack ? 0f : v.verbProps.range; }
        /// <summary>No archer: hand weapons, but also throwers (the kingdom's grenadiers reach ten cells).</summary>
        internal static bool Melee(Pawn p) => Reach(p) < 22f;

        /// <summary>Exchange hand-weapon fighters for the faction's own archers until three in five shoot (the crew guns take the others).</summary>
        public static void Rearm(Map map, Faction f, List<Pawn> defenders)
        {
            var kinds = (f.def.pawnGroupMakers ?? new List<PawnGroupMaker>()).Where(g => g.kindDef == PawnGroupKindDefOf.Settlement || g.kindDef == PawnGroupKindDefOf.Combat).SelectMany(g => g.options).Select(o => o.kind).Distinct()
                .Where(k => k.weaponTags != null && k.weaponTags.Any(t => t.IndexOf("Ranged", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Bow", StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            if (kinds.Count == 0) return;
            int want = Mathf.CeilToInt(defenders.Count * 0.6f) - defenders.Count(p => !Melee(p));
            float top = defenders.Max(p => p.kindDef.combatPower);
            foreach (Pawn old in defenders.Where(p => Melee(p) && p != f.leader && p.kindDef.combatPower < Mathf.Max(top, 200f)).OrderBy(p => p.skills?.GetSkill(SkillDefOf.Melee)?.Level ?? 0).Take(Math.Max(0, want)).ToList())
            {
                Pawn p = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kinds.RandomElement(), f, PawnGenerationContext.NonPlayer, map.Tile, mustBeCapableOfViolence: true, inhabitant: true));
                if (Melee(p)) { Find.WorldPawns.PassToWorld(p, RimWorld.Planet.PawnDiscardDecideMode.Discard); continue; }
                IntVec3 at = old.Position;
                Lord lord = old.GetLord();
                lord?.RemovePawn(old);
                old.Destroy(DestroyMode.Vanish);
                GenSpawn.Spawn(p, at, map);
                lord?.AddPawn(p);
                defenders.Remove(old);
                defenders.Add(p);
                Rearmed++;
            }
        }

        // ---------------- the wall ----------------

        private static ThingDef Stone(Map map, ThingDef forDef)
        {
            foreach (ThingDef rock in Find.World.NaturalRockTypesIn(map.Tile))
            {
                ThingDef block = rock.building?.mineableThing?.butcherProducts?.FirstOrDefault()?.thingDef;
                if (block?.stuffProps != null && block.stuffProps.CanMake(forDef)) return block;
            }
            return GenStuff.DefaultStuffFor(forDef);
        }

        public static void Build(Map map, CellRect rect, Faction f, BaseFortify.Kind kind)
        {
            CellRect ring = rect.ExpandedBy(Out);
            if (!ring.ExpandedBy(6).InBounds(map)) ring = ring.ClipInsideRect(map.BoundsRect(6));
            ThingDef stone = Stone(map, ThingDefOf.Wall), slitStone = Stone(map, SlitDef);
            int walls = 0, slits = 0, gaps = 0;
            // the gates first: a cell with free ground on both sides and a way out to the edge of the map
            var gates = new List<(IntVec3 c, IntVec3 outward)>();
            foreach (IntVec3 o in GenAdj.CardinalDirections.InRandomOrder().ToList())
            {
                if (gates.Count >= (kind == BaseFortify.Kind.City ? 2 : 1)) break;
                IntVec3 c = Side(ring, o).OrderBy(x => x.DistanceToSquared(ring.CenterCell)).FirstOrDefault(x => Free(map, x) && Free(map, x + o) && Free(map, x - o) && Free(map, x + o * 2)
                            && !GunNear(map, f, x, 4f) && map.reachability.CanReachMapEdge(x + o, TraverseParms.For(TraverseMode.PassDoors)));
                if (c != default) gates.Add((c, o));
            }
            var guns = map.listerBuildings.allBuildingsNonColonist.Where(b => b.Faction == f && b is Building_Turret && b.def.building?.IsMortar != true).ToList();
            // field of fire: no trees or bushes within ten cells of the wall
            foreach (IntVec3 c in ring.ExpandedBy(10).ClipInsideMap(map))
                if (!ring.ContractedBy(1).Contains(c))
                    foreach (Thing t in c.GetThingList(map).ToList())
                        if (t is Plant && t.def.fillPercent > 0.1f || t is Plant && ring.EdgeCells.Contains(c)) t.Destroy(DestroyMode.Vanish);
            foreach (IntVec3 o in GenAdj.CardinalDirections)
            {
                IntVec3 along = new IntVec3(o.z, 0, o.x);
                int i = 0;
                foreach (IntVec3 c in Side(ring, o))
                {
                    i++;
                    if (c.GetEdifice(map) == null || c.GetEdifice(map).def.Fillage != FillCategory.Full) Foundation(map, c);
                    if (gates.Any(g => g.c == c))
                    {
                        Thing door = ThingMaker.MakeThing(ThingDefOf.Door, stone);
                        if (!Put(map, f, door, c)) gaps++;
                        continue;
                    }
                    bool corner = Math.Abs(c.x - ring.CenterCell.x) >= ring.Width / 2 - 1 && Math.Abs(c.z - ring.CenterCell.z) >= ring.Height / 2 - 1;
                    // firing bays of three slits, three cells of solid wall between them (Lab: through a single slit an archer saw
                    // nobody but the man straight ahead, with ten attackers in reach); before a crew gun the wall is slits for four cells to
                    // either side (Lab: one slit straight ahead left a city's guns a field of fire of a few degrees)
                    bool gun = !corner && guns.Any(g => (g.Position - c).x * o.x + (g.Position - c).z * o.z < 0 && Math.Abs((g.Position - c).x * o.x + (g.Position - c).z * o.z) <= 8 && Math.Abs((g.Position - c).x * along.x + (g.Position - c).z * along.z) <= 4);
                    bool slit = gun || !corner && i % 6 >= 3 && !gates.Any(g => g.c.DistanceTo(c) < 1.5f) && (c - o).InBounds(map) && (c - o).Standable(map);
                    ThingDef def = slit && GenConstruct.CanBuildOnTerrain(SlitDef, c, map, Rot4.North) ? SlitDef : ThingDefOf.Wall;
                    if (c.GetEdifice(map) != null && c.GetEdifice(map).def.Fillage == FillCategory.Full) continue;   // rock or a house stands there: as good as a wall
                    if (!GenConstruct.CanBuildOnTerrain(def, c, map, Rot4.North) || !Put(map, f, ThingMaker.MakeThing(def, def == SlitDef ? slitStone : stone), c)) { gaps++; continue; }
                    if (def == SlitDef) slits++; else walls++;
                }
            }
            // spikes before the gate, beside the path out of it
            ThingDef spike = DefDatabase<ThingDef>.GetNamedSilentFail("TrapSpike");
            if (spike != null)
                foreach (var g in gates)
                    foreach (int k in new[] { -3, -2, 2, 3 })
                    {
                        IntVec3 c = g.c + g.outward * 2 + new IntVec3(g.outward.z, 0, g.outward.x) * k;
                        if (Free(map, c)) Put(map, f, ThingMaker.MakeThing(spike, spike.MadeFromStuff ? GenStuff.DefaultStuffFor(spike) : null), c);
                    }
            Walls += walls; Slits += slits; Gates += gates.Count; Gaps += gaps;
            cache.Remove(map.uniqueID);
            LastWhy = "wall of " + (stone?.label ?? "?") + ": " + walls + " walls, " + slits + " slits, " + gates.Count + " gates, " + gaps + " gaps";
        }

        /// <summary>Soft ground, marsh and shallow water cannot carry stone: they filled it in (deep water stays, nobody walks there).</summary>
        private static void Foundation(Map map, IntVec3 c)
        {
            TerrainDef dirt = DefDatabase<TerrainDef>.GetNamedSilentFail("PackedDirt");
            if (dirt == null || !c.InBounds(map) || c.Impassable(map) || GenConstruct.CanBuildOnTerrain(ThingDefOf.Wall, c, map, Rot4.North)) return;
            map.terrainGrid.SetTerrain(c, dirt);
        }

        private static IEnumerable<IntVec3> Side(CellRect r, IntVec3 o)
        {
            // each corner belongs to one side only
            if (o.x != 0) for (int z = r.minZ; z <= r.maxZ; z++) yield return new IntVec3(o.x > 0 ? r.maxX : r.minX, 0, z);
            else for (int x = r.minX + 1; x < r.maxX; x++) yield return new IntVec3(x, 0, o.z > 0 ? r.maxZ : r.minZ);
        }

        private static CellRect BoundsRect(this Map map, int margin) => new CellRect(margin, margin, map.Size.x - 2 * margin, map.Size.z - 2 * margin);
        private static bool Free(Map map, IntVec3 c) => c.InBounds(map) && c.Standable(map) && c.GetEdifice(map) == null && !c.GetTerrain(map).IsWater;
        private static bool GunNear(Map map, Faction f, IntVec3 c, float r) => map.listerBuildings.allBuildingsNonColonist.Any(b => b.Faction == f && b is Building_Turret && b.Position.DistanceTo(c) <= r);

        private static bool Put(Map map, Faction f, Thing t, IntVec3 c)
        {
            if (!c.InBounds(map) || c.GetEdifice(map) != null && !c.GetEdifice(map).def.destroyable) return false;
            foreach (Thing x in c.GetThingList(map).ToList())
            {
                if (x is Pawn p) { IntVec3 to = CellFinder.StandableCellNear(c, map, 5f, y => y != c); if (to.IsValid) { p.Position = to; p.Notify_Teleported(); } }
                else if (x is Plant || x.def.category == ThingCategory.Building && x.def.Fillage != FillCategory.Full) x.Destroy(DestroyMode.Vanish);
                else if (x.def.category == ThingCategory.Item) { if (x.def.EverHaulable && x.def.stackLimit == 1 && x.def.thingCategories?.Any(y => y.defName.Contains("Chunk")) == true) x.Destroy(DestroyMode.Vanish); else { x.DeSpawn(); GenPlace.TryPlaceThing(x, c, map, ThingPlaceMode.Near, null, y => y != c); } }
            }
            t.SetFaction(f);
            GenSpawn.Spawn(t, c, map);
            return true;
        }

        // ---------------- how it is held ----------------

        private static readonly Dictionary<int, (int tick, Faction f, List<IntVec3> slits)> cache = new Dictionary<int, (int, Faction, List<IntVec3>)>();
        public static void ResetForGame() => cache.Clear();

        /// <summary>The slits of the faction's wall still standing (looked up every 250 ticks).</summary>
        public static List<IntVec3> SlitsOf(Map map, Faction f)
        {
            int now = Find.TickManager.TicksGame;
            if (cache.TryGetValue(map.uniqueID, out var c) && c.f == f && now - c.tick < 250 && now >= c.tick) return c.slits;
            var l = SlitDef == null ? new List<IntVec3>() : map.listerThings.ThingsOfDef(SlitDef).Where(t => t.Faction == f).Select(t => t.Position).ToList();
            cache[map.uniqueID] = (now, f, l);
            return l;
        }

        public static bool Walled(Map map, Faction f) => TacticalAIMod.Settings.medievalWalls && f != null && f.def.techLevel == TechLevel.Medieval && SlitsOf(map, f).Count >= 6;

        /// <summary>A post for every defender of a walled place; false: not walled, the ordinary posts.</summary>
        public static bool Assign(Map map, Lord lord, IntVec3 center, Vector3 toThreat, List<Pawn> attackers, List<Pawn> defenders)
        {
            if (!Walled(map, lord.faction)) return false;
            var slits = new List<(IntVec3 slit, IntVec3 post, IntVec3 hide, float score)>();
            foreach (IntVec3 s in SlitsOf(map, lord.faction))
            {
                IntVec3 d = s - center;
                IntVec3 o = Math.Abs(d.x) >= Math.Abs(d.z) ? new IntVec3(Math.Sign(d.x), 0, 0) : new IntVec3(0, 0, Math.Sign(d.z));
                IntVec3 post = s - o;
                if (!post.InBounds(map) || !post.Standable(map)) continue;
                IntVec3 along = new IntVec3(o.z, 0, o.x);
                IntVec3 hide = new[] { post + along, post - along, post + along * 2, post - along * 2 }.FirstOrDefault(h => h.InBounds(map) && h.Standable(map) && (h + o).GetEdifice(map)?.def.Fillage == FillCategory.Full);
                if (hide == default) hide = post - o;
                float near = attackers.Min(a => a.Position.DistanceTo(s));
                slits.Add((s, post, hide, Vector3.Dot(o.ToVector3(), toThreat) * 40f - near));
            }
            var archers = defenders.Where(p => !Melee(p)).OrderByDescending(p => p.equipment.PrimaryEq?.PrimaryVerb?.verbProps.range ?? 0f).ToList();
            // who already holds a slit that still is among the best keeps it: no running to and fro along the wall
            // two cells between posts: at most two men to a bay, so one grenade does not take them all
            var best = new List<(IntVec3 slit, IntVec3 post, IntVec3 hide, float score)>();
            foreach (var x in slits.OrderByDescending(x => x.score))
            {
                if (best.Count >= archers.Count) break;
                if (best.All(b => b.post.DistanceToSquared(x.post) >= 4 && b.hide != x.hide)) best.Add(x);
            }
            var open = new List<(IntVec3 slit, IntVec3 post, IntVec3 hide, float score)>(best);
            int sent = 0, up = 0;
            foreach (Pawn p in archers.OrderBy(p => best.Any(b => Has(p, b.post) || Has(p, b.hide)) ? 0 : 1))
            {
                if (open.Count == 0) break;
                int i = open.FindIndex(b => Has(p, b.post) || Has(p, b.hide));
                if (i < 0) { i = 0; for (int k = 1; k < open.Count; k++) if (open[k].post.DistanceToSquared(p.Position) < open[i].post.DistanceToSquared(p.Position)) i = k; }
                var b0 = open[i];
                open.RemoveAt(i);
                float range = p.equipment.PrimaryEq?.PrimaryVerb?.verbProps.range ?? 20f;
                bool see = attackers.Any(a => a.Position.DistanceTo(b0.slit) <= range + 8f);   // four seconds between two looks: he is there before they are in reach
                if (see) up++;
                if (Send(p, see ? b0.post : b0.hide, see ? 1.5f : 0.5f)) sent++;
            }
            // the rest wait inside, two cells behind solid wall, by the gate that faces the attackers
            var swords = defenders.Where(Melee).ToList();
            if (swords.Count > 0)
            {
                var inside = attackers.Where(a => Inside(map, a.Position, center, slits.Select(x => x.slit))).ToList();
                Building gate = map.listerBuildings.allBuildingsNonColonist.Where(b => b.Faction == lord.faction && b.def.IsDoor && !b.Position.Roofed(map) && b.Position.DistanceTo(center) <= 60f)
                    .OrderByDescending(b => Vector3.Dot((b.Position - center).ToVector3().normalized, toThreat)).FirstOrDefault();
                IntVec3 at = inside.Count > 0 ? inside.OrderBy(a => a.Position.DistanceToSquared(center)).First().Position : gate != null ? gate.Position + ((center - gate.Position).ToVector3().normalized * 5f).ToIntVec3() : center;
                var lanes = new HashSet<int>(slits.Select(x => x.post.x * 1000 + x.post.z));
                var spots = GenRadial.RadialCellsAround(at, 9f, true).Where(c => c.InBounds(map) && c.Standable(map) && !c.Roofed(map) && !lanes.Contains(c.x * 1000 + c.z) && (gate == null || c.x != gate.Position.x && c.z != gate.Position.z)
                             && (inside.Count > 0 || Inside(map, c, center, slits.Select(x => x.slit)))).Where((c, k) => k % 3 == 0).Take(swords.Count).ToList();
                for (int i = 0; i < swords.Count && i < spots.Count; i++)
                {
                    // close enough already: stay
                    if (swords[i].mindState.duty?.def == DutyDefOf.Defend && swords[i].mindState.duty.focus.Cell.DistanceTo(at) <= 10f) continue;
                    if (Send(swords[i], spots[i], inside.Count > 0 ? 14f : 8f)) sent++;
                }
            }
            DefencePosts.Assigned += sent;
            DefencePosts.LastWhy = lord.faction.def.defName + " behind the wall: " + archers.Count + " archers (" + up + " at their slits), " + swords.Count + " in reserve, facing " + attackers.Count + " attackers";
            return true;
        }

        private static bool Inside(Map map, IntVec3 c, IntVec3 center, IEnumerable<IntVec3> slits)
        {
            int rx = 0, rz = 0;
            foreach (IntVec3 s in slits) { rx = Math.Max(rx, Math.Abs(s.x - center.x)); rz = Math.Max(rz, Math.Abs(s.z - center.z)); }
            return Math.Abs(c.x - center.x) < rx && Math.Abs(c.z - center.z) < rz;
        }

        /// <summary>Standing at a slit of his faction's wall, or beside it behind the stone. Lab: archers pinned by rifles left
        /// their slits ("RunForCover") without a shot, and the attackers walked up to the wall.</summary>
        public static bool Sheltered(Pawn p)
        {
            if (p.Faction == null || p.Faction.def.techLevel != TechLevel.Medieval || !p.Spawned || SlitDef == null || !Walled(p.Map, p.Faction)) return false;
            foreach (IntVec3 d in GenAdj.AdjacentCells) { IntVec3 c = p.Position + d; if (c.InBounds(p.Map) && c.GetEdifice(p.Map)?.def == SlitDef) return true; }
            return false;
        }

        private static bool Has(Pawn p, IntVec3 c) => p.mindState.duty != null && p.mindState.duty.def == DutyDefOf.Defend && p.mindState.duty.focus.Cell == c;

        private static bool Send(Pawn p, IntVec3 c, float radius)
        {
            if (Has(p, c) && Math.Abs(p.mindState.duty.radius - radius) < 0.1f) return false;
            p.mindState.duty = new PawnDuty(DutyDefOf.Defend, c, radius);
            p.jobs?.CheckForJobOverride();
            return true;
        }
    }
}