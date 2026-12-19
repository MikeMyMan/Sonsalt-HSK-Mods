using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
    /// Real ambushes on caravans (playtest 2026-12-18, ailab/plan_ambush.md). Vanilla's caravan ambush makes a small map,
    /// puts the caravan at one spot and the enemy group at another and sends it in as a raid. Now the enemy is already in
    /// position when the map opens: a kill zone along a route through the caravan, attackers in cover by type, prepared
    /// devices, and the ambush is sprung at once.
    ///
    /// Types (phase 1): L-shaped (a line along the route and one across its head), Linear (both sides, staggered so the
    /// two lines don't shoot each other), IED (command-detonated charges on the route go off first, an IED field on the
    /// side the caravan would run to), Minefield (roadblock ahead, IED or spike bands on the shoulders, overwatch with
    /// the long guns far down the route). The faction picks: tribes and Medieval factions no IEDs, dull commands the
    /// simple lines, sharp ones L and IED.
    ///
    /// Scout: the caravan's best scout may see it coming (skill vs concealment; ambushScoutBase, cap 85%). Seen: the kill
    /// zone lies ahead of the caravan instead of on it, the positions are visible, and a letter says so - the caravan can
    /// deploy, go round or leave. Missed: the caravan is in the middle of it.
    ///
    /// Only caravan ambushes (never the home map). Points, frequency and the enemy group stay vanilla's.
    /// </summary>
    public static class Ambush
    {
        // saved by name in the ambushers' lord; Decoy and Night since 0.6.0 (playtest 2026-12-19: "as their own types")
        public enum Type { LShaped, Linear, IED, Minefield, HitAndRun, Sniper, Toll, Stampede, Area, Ford, Kidnap, Decoy, Night }
        public static int Made, Detected, IedsFired, DecoysSprung;
        public static string LastWhy = "";
        public static Type LastType;
        /// <summary>The last ambush is a decoy nobody saw through: the letter must not give it away.</summary>
        public static bool LastDecoyHidden;
        public static string LastTypeLabel => LastDecoyHidden ? "HSKTAI_AmbushType_DecoySeen".Translate().Resolve() : TypeLabel(LastType);
        /// <summary>No gun or bow in hand: he is no use at a post 18 cells away.</summary>
        internal static bool Blade(Pawn p) { Verb v = p.equipment?.PrimaryEq?.PrimaryVerb; return v == null || v.IsMeleeAttack; }
        internal static bool MostlyBlades(List<Pawn> pawns) { var h = pawns.Where(p => p.RaceProps.Humanlike).ToList(); return h.Count > 0 && h.Count(Blade) * 2 >= h.Count; }
        internal static bool Dark(Map map) => map.skyManager.CurSkyGlow < 0.35f;

        /// <summary>
        /// Set up an ambush on this map: the enemies (already generated, not spawned) are placed and given their lord. At a
        /// site (site: true) your people are not on a road: only the types that need no road and no prepared ground, and
        /// only places the ambushers can walk from.
        /// </summary>
        public static bool Setup(Map map, List<Pawn> enemies, Faction f, IntVec3 caravanAt, Type? forced = null, bool? forceDetected = null, bool site = false)
        {
            var s = TacticalAIMod.Settings;
            if (enemies.NullOrEmpty() || f == null) return false;
            Pawn leader = enemies.Where(p => p.RaceProps.Humanlike).OrderByDescending(p => p.skills?.GetSkill(SkillDefOf.Intellectual)?.Level ?? 0).FirstOrDefault();
            float competence = leader == null ? 0.3f : Competence.Combine(Competence.TechCeiling(f.def.techLevel), Competence.Intelligence(leader, out _));
            TechLevel tech = f.def.techLevel;
            bool dark = Dark(map);
            // Waster and tribal groups are often all blades (Lab: 11 of them lay at their posts 13 cells off and were shot down without
            // reaching anyone): they lie closer and rush at once
            bool blades = MostlyBlades(enemies);
            Type type = forced ?? PickType(f, competence, enemies.Count, !site && FindFord(map, caravanAt).IsValid, dark, site, blades);
            if (type == Type.Decoy && enemies.Count < 4) type = Type.Linear;   // nobody left for the trap behind the bait

            // the scout
            var caravan = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Where(p => p.RaceProps.Humanlike && !p.Downed).ToList();
            Pawn scout = caravan.OrderByDescending(ScoutSkill).FirstOrDefault();
            float concealment = Mathf.Lerp(0.05f, 0.35f, competence) + (map.skyManager.CurSkyGlow < 0.4f ? 0.1f : 0f) + (type == Type.Night ? 0.1f : 0f);
            float chance = scout == null ? 0.05f : Mathf.Clamp(s.ambushScoutBase + ScoutSkill(scout) * 0.04f - concealment, 0.05f, 0.85f);
            bool detected = forceDetected ?? Rand.Chance(chance);

            // the route: through the caravan, along the map's longer free direction; the kill zone on the caravan, or ahead of it if seen
            Vector3 dir = RouteDir(map, caravanAt);
            // a ford: the kill zone is a stretch of shallow water near the caravan; unspotted, the caravan is caught crossing it
            if (type == Type.Ford)
            {
                IntVec3 ford = FindFord(map, caravanAt);
                if (!ford.IsValid) type = Type.Linear;
                else
                {
                    if ((ford - caravanAt).ToVector3().magnitude > 1f) dir = (ford - caravanAt).ToVector3().normalized;
                    if (!detected)
                    {
                        foreach (Pawn p in map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).ToList())
                        {
                            IntVec3 c = CellFinder.RandomClosewalkCellNear(ford, map, 4, x => x.GetTerrain(map).IsWater || x.GetTerrain(map).defName.Contains("Marsh"));
                            p.jobs?.StopAll(); p.pather?.StopDead(); p.Position = c;
                        }
                        caravanAt = ford;
                    }
                }
            }
            IntVec3 zone = detected ? (caravanAt.ToVector3() + dir * 32f).ToIntVec3().ClampInsideMap(map) : caravanAt;
            Vector3 side = new Vector3(-dir.z, 0f, dir.x);
            if (Rand.Bool) side = -side;

            // a decoy nobody saw through: only the bait is on the map, the others come out of cover when it is sprung
            var hidden = new List<Pawn>();
            if (type == Type.Decoy && !detected)
            {
                int bait = Mathf.Clamp(enemies.Count / 4, 1, 3);
                hidden = enemies.OrderByDescending(p => p.equipment?.Primary?.def.Verbs?.FirstOrDefault()?.range ?? 0f).Skip(bait).ToList();   // the long guns are the bait: they shoot first
            }
            siteFrom = zone; siteSky = site;
            Dictionary<Pawn, IntVec3> posts;
            try { posts = Positions(map, zone, dir, side, type, enemies); }
            finally { siteFrom = IntVec3.Invalid; }
            var placed = new List<Pawn>();
            foreach (Pawn p in enemies)
            {
                if (!posts.TryGetValue(p, out IntVec3 c) || !c.IsValid) c = CellFinder.RandomClosewalkCellNear(site ? zone : (zone.ToVector3() + side * 22f).ToIntVec3().ClampInsideMap(map), map, site ? 14 : 6);
                posts[p] = c;
                if (hidden.Contains(p)) continue;
                GenSpawn.Spawn(p, c, map, Rot4.Random);
                placed.Add(p);
            }
            Devices(map, f, zone, dir, side, type, tech, out List<IntVec3> commandIeds);
            if (type == Type.Stampede) Stampede(map, zone, side);

            int press = detected ? s.ambushPressTicks : Mathf.RoundToInt(s.ambushPressTicks * 0.5f);
            if (type == Type.Kidnap) press = Mathf.RoundToInt(press * 0.4f);
            if (blades) press = Math.Min(press, 120);
            if (type == Type.Night) press = Mathf.RoundToInt(press * 0.6f);   // close in before they can see (softened from 0.35 and 13 cells: Lab, 6 of 6 colonists down for one ambusher)
            var job = new LordJob_HSKTAI_Ambush(f, posts, competence, press, type, dir, side);
            if (hidden.Count > 0) job.Hide(hidden, (zone.ToVector3() + dir * 14f).ToIntVec3().ClampInsideMap(map));
            LordMaker.MakeNewLord(f, job, map, placed);
            if (type == Type.Toll) Toll(map, f, job);
            if (!detected && commandIeds.Count > 0) FireIeds(map, commandIeds, leader);   // the initiation: the charges go first
            Made++;
            LastType = type;
            LastDecoyHidden = hidden.Count > 0;
            if (detected) Detected++;
            LastWhy = f.def.defName + " " + type + (site ? " site" : "") + " ambush (" + tech + ", competence " + competence.ToString("0.00") + ", " + placed.Count + " ambushers" + (hidden.Count > 0 ? " as bait, " + hidden.Count + " hidden" : "") + "), scout "
                      + (scout?.LabelShort ?? "none") + " " + (chance * 100f).ToString("0") + "% -> " + (detected ? "SPOTTED" : "missed");
            if (TaiLog.Summary) TaiLog.Msg(LastWhy);
            if (detected)
                Find.LetterStack.ReceiveLetter("HSKTAI_AmbushSpottedLabel".Translate(), "HSKTAI_AmbushSpottedText".Translate(scout.LabelShort, f.Name, TypeLabel(type)),
                    LetterDefOf.ThreatBig, new LookTargets(placed));
            return true;
        }

        public static string TypeLabel(Type t) => ("HSKTAI_AmbushType_" + t).Translate();
        public static int TollsPaid;

        private static IntVec3 FindFord(Map map, IntVec3 at)
        {
            foreach (IntVec3 c in GenRadial.RadialCellsAround(at, 35f, true))
            {
                if (!c.InBounds(map)) continue;
                TerrainDef t = c.GetTerrain(map);
                if ((t.IsWater && t.passability != Traversability.Impassable) || t.defName.Contains("Marsh")) return c;
            }
            return IntVec3.Invalid;
        }

        /// <summary>Tribal stampede: a herd of the biome's animals, maddened, driven at the caravan from one side.</summary>
        private static void Stampede(Map map, IntVec3 zone, Vector3 side)
        {
            PawnKindDef kind = map.Biome.AllWildAnimals.Where(k => k.RaceProps.herdAnimal && k.RaceProps.baseBodySize >= 1f).RandomElementWithFallback()
                               ?? DefDatabase<PawnKindDef>.GetNamedSilentFail("Muffalo");
            if (kind == null) return;
            IntVec3 from = CellFinder.RandomClosewalkCellNear((zone.ToVector3() - side * 30f).ToIntVec3().ClampInsideMap(map), map, 6);
            int n = Rand.RangeInclusive(5, 8);
            for (int i = 0; i < n; i++)
            {
                Pawn a = PawnGenerator.GeneratePawn(kind);
                GenSpawn.Spawn(a, CellFinder.RandomClosewalkCellNear(from, map, 4), map);
                a.mindState.mentalStateHandler.TryStartMentalState(MentalStateDefOf.Manhunter, forced: true);
            }
        }

        /// <summary>
        /// Roadblock with a toll: the price of TollRule, but never more than 60% of the silver at hand (at least 50): they take nothing else. Paid, they let it pass (their
        /// lord leaves); refused, or nothing to pay with, they open fire. In the Lab the answer is -Extra ambushToll (pay / refuse).
        /// </summary>
        private static void Toll(Map map, Faction f, LordJob_HSKTAI_Ambush job)
        {
            var silverStacks = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Where(p => p.inventory != null)
                .SelectMany(p => p.inventory.innerContainer.Where(t => t.def == ThingDefOf.Silver)).ToList();
            int have = silverStacks.Sum(t => t.stackCount);
            int demand = Mathf.Clamp(TollRule.Price(TollRule.Read(map, f)), 50, Mathf.Max(50, Mathf.RoundToInt(have * 0.6f)));
            void Pay()
            {
                int left = demand;
                foreach (Thing t in silverStacks.ToList())
                {
                    if (left <= 0) break;
                    int take = Math.Min(left, t.stackCount);
                    t.SplitOff(take).Destroy();
                    left -= take;
                }
                job.paid = true;
                TollsPaid++;
            }
            if (AILab.Active)
            {
                if (AILab.Config.ambushToll == "pay" && have >= demand) Pay();
                return;
            }
            var root = new DiaNode("HSKTAI_TollDemand".Translate(f.Name, demand, have));
            var pay = new DiaOption("HSKTAI_TollPay".Translate(demand)) { action = Pay, resolveTree = true };
            if (have < demand) pay.Disable("HSKTAI_TollNotEnough".Translate());
            root.options.Add(pay);
            root.options.Add(new DiaOption("HSKTAI_TollRefuse".Translate()) { resolveTree = true });
            Find.WindowStack.Add(new Dialog_NodeTree(root, true, false, "HSKTAI_TollTitle".Translate()));
        }

        internal static float ScoutSkill(Pawn p)
        {
            float shoot = p.skills?.GetSkill(SkillDefOf.Shooting)?.Level ?? 0;
            float intel = p.skills?.GetSkill(SkillDefOf.Intellectual)?.Level ?? 0;
            float sight = p.health?.capacities?.GetLevel(PawnCapacityDefOf.Sight) ?? 1f;
            return (shoot * 0.6f + intel * 0.4f) * sight;
        }

        /// <summary>
        /// The faction's style decides: tribes hit and run and stampede herds; Medieval factions hit and run and block
        /// roads; outlaws (pirates, wasters, bandits) set tolls and take captives; Industrial and Spacer factions use IEDs,
        /// minefields and snipers; sharp commands the L, dull ones the simple lines; big groups an area ambush; a ford when
        /// there is water to catch the caravan in.
        /// </summary>
        private static Type PickType(Faction f, float competence, int n, bool water, bool dark, bool site, bool blades)
        {
            TechLevel tech = f.def.techLevel;
            bool explosives = tech >= TechLevel.Industrial;
            string fn = f.def.defName;
            bool outlaw = fn.IndexOf("Pirate", StringComparison.OrdinalIgnoreCase) >= 0 || fn.IndexOf("Waster", StringComparison.OrdinalIgnoreCase) >= 0
                          || fn.IndexOf("Bandit", StringComparison.OrdinalIgnoreCase) >= 0 || fn.IndexOf("Outlaw", StringComparison.OrdinalIgnoreCase) >= 0
                          || fn.IndexOf("Raider", StringComparison.OrdinalIgnoreCase) >= 0;
            bool slaver = fn.IndexOf("Slav", StringComparison.OrdinalIgnoreCase) >= 0;
            var w = new List<(Type t, float w)>
            {
                (Type.Linear, Mathf.Lerp(1.5f, 0.6f, competence)),
                (Type.LShaped, Mathf.Lerp(0.4f, 1.5f, competence)),
                (Type.IED, explosives ? Mathf.Lerp(0.2f, 1.2f, competence) : 0f),
                (Type.Minefield, Mathf.Lerp(0.2f, 1f, competence) * (explosives ? 1f : 0.4f)),   // tribes: spike bands
                (Type.HitAndRun, tech <= TechLevel.Medieval ? 1.2f : 0.4f),
                (Type.Sniper, explosives ? Mathf.Lerp(0.1f, 1f, competence) * (tech >= TechLevel.Spacer ? 1.5f : 1f) : 0f),
                (Type.Toll, outlaw ? 0.8f : tech == TechLevel.Medieval ? 0.4f : 0.1f),
                (Type.Stampede, tech <= TechLevel.Neolithic ? 0.8f : 0f),
                (Type.Area, n >= 10 ? Mathf.Lerp(0.2f, 0.8f, competence) : 0f),
                (Type.Ford, water ? 0.7f : 0f),
                (Type.Kidnap, slaver ? 1.5f : outlaw ? 0.4f : 0.1f),
                (Type.Decoy, n >= 6 ? Mathf.Lerp(0.1f, 1f, competence) : 0f),
                (Type.Night, dark ? 2f : 0f),
            };
            // no road and no prepared ground at a site: no roadblock, toll, ford, herd or second ambush down the route
            if (site) w.RemoveAll(x => x.t == Type.Minefield || x.t == Type.Toll || x.t == Type.Ford || x.t == Type.Stampede || x.t == Type.Area);
            if (blades) w.RemoveAll(x => x.t == Type.Minefield || x.t == Type.Sniper || x.t == Type.Area || x.t == Type.HitAndRun);   // all of these live by the gun
            return w.RandomElementByWeight(x => x.w).t;
        }

        /// <summary>The route through the caravan: the direction with most open ground (so the kill zone has room).</summary>
        private static Vector3 RouteDir(Map map, IntVec3 at)
        {
            Vector3 best = Vector3.right;
            float bs = -1f;
            for (int a = 0; a < 8; a++)
            {
                Vector3 d = Quaternion.AngleAxis(a * 22.5f, Vector3.up) * Vector3.right;
                float sc = 0f;
                for (int k = -30; k <= 30; k += 3)
                {
                    IntVec3 c = (at.ToVector3() + d * k).ToIntVec3();
                    if (c.InBounds(map) && c.Standable(map)) sc += 1f;
                }
                if (sc > bs) { bs = sc; best = d; }
            }
            return best.normalized;
        }

        // set while an ambush is laid out: every position must be within walking reach of this cell (at a site also open sky)
        private static IntVec3 siteFrom = IntVec3.Invalid;
        private static bool siteSky;
        private static bool SiteOk(Map map, IntVec3 c) => !siteFrom.IsValid || ((!siteSky || (!c.Roofed(map) && !c.Fogged(map))) && map.reachability.CanReach(c, siteFrom, PathEndMode.Touch, TraverseParms.For(TraverseMode.PassDoors)));

        /// <summary>For the hidden part of a decoy: a covered free cell near its place, at least 10 cells from any of yours.</summary>
        internal static IntVec3 ComeOut(Map map, IntVec3 post, IntVec3 lookAt, HashSet<IntVec3> taken, List<Pawn> ours)
        {
            IntVec3 best = IntVec3.Invalid;
            float bs = float.MaxValue;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(post, 12f, true))
            {
                if (!c.InBounds(map) || !c.Standable(map) || taken.Contains(c) || c.GetFirstPawn(map) != null || ours.Any(o => o.Position.DistanceTo(c) < 10f)) continue;
                float sc = c.DistanceTo(post) + (JobGiver_HSKTAI_Support.HasCover(c, lookAt, map) ? 0f : 4f);
                if (sc < bs) { bs = sc; best = c; }
            }
            if (best.IsValid) taken.Add(best);
            return best;
        }

        private static IntVec3 Covered(Map map, Vector3 want, IntVec3 lookAt, HashSet<IntVec3> taken)
        {
            IntVec3 w = want.ToIntVec3().ClampInsideMap(map);
            IntVec3 best = IntVec3.Invalid;
            float bs = float.MaxValue;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(w, 5f, true))
            {
                if (!c.InBounds(map) || !c.Standable(map) || taken.Contains(c) || c.GetFirstPawn(map) != null || !SiteOk(map, c)) continue;
                float sc = c.DistanceTo(w) + (JobGiver_HSKTAI_Support.HasCover(c, lookAt, map) ? 0f : 4f);
                if (sc < bs) { bs = sc; best = c; }
            }
            if (best.IsValid) taken.Add(best);
            return best;
        }

        /// <summary>Where each ambusher lies in wait, by type.</summary>
        private static Dictionary<Pawn, IntVec3> Positions(Map map, IntVec3 zone, Vector3 dir, Vector3 side, Type type, List<Pawn> enemies)
        {
            var posts = new Dictionary<Pawn, IntVec3>();
            var taken = new HashSet<IntVec3>();
            Vector3 z = zone.ToVector3();
            var longGuns = enemies.OrderByDescending(p => p.equipment?.Primary?.def.Verbs?.FirstOrDefault()?.range ?? 0f).ToList();
            int n = enemies.Count;
            int cut = n >= 8 ? 2 : n >= 5 ? 1 : 0;   // cut-off men at each end of the kill zone
            float close = MostlyBlades(enemies) && type != Type.Toll ? 0.6f : 1f;   // blades lie at 10-12 cells, not 17-20
            var lines = new List<Vector3>();
            switch (type)
            {
                case Type.LShaped:
                    // two thirds along the route on one side, a third across the head
                    for (int i = 0; i < n; i++)
                    {
                        if (i < n * 2 / 3) lines.Add(z + side * 18f + dir * Mathf.Lerp(-14f, 14f, (i + 0.5f) / Mathf.Max(1, n * 2 / 3)));
                        else lines.Add(z + dir * 22f + side * Mathf.Lerp(-6f, 12f, (i - n * 2 / 3 + 0.5f) / Mathf.Max(1, n - n * 2 / 3)));
                    }
                    break;
                case Type.Linear:
                    // both sides, staggered along the route: the near half of one line faces the far half of the other
                    for (int i = 0; i < n; i++)
                    {
                        bool left = i % 2 == 0;
                        float along = Mathf.Lerp(-14f, 14f, ((i / 2) + 0.5f) / Mathf.Max(1, (n + 1) / 2)) + (left ? -5f : 5f);
                        lines.Add(z + (left ? side : -side) * 17f + dir * along);
                    }
                    break;
                case Type.IED:
                    // one long line on the side away from the IED field
                    for (int i = 0; i < n; i++) lines.Add(z + side * 20f + dir * Mathf.Lerp(-16f, 16f, (i + 0.5f) / n));
                    break;
                case Type.Minefield:
                case Type.Toll:
                    // overwatch far down the route with the long guns, a few riflemen by the roadblock (toll: the gang
                    // stands at the roadblock in sight, the long guns on the flanks)
                    for (int i = 0; i < n; i++)
                    {
                        if (type == Type.Toll)
                            lines.Add(i < Mathf.Max(2, n / 3) ? z + dir * 16f + side * Rand.Range(-4f, 4f) : z + dir * Rand.Range(4f, 18f) + (i % 2 == 0 ? side : -side) * 16f);
                        else if (i < Mathf.Max(2, n / 2)) lines.Add(z + dir * 45f + side * Mathf.Lerp(-10f, 10f, (i + 0.5f) / Mathf.Max(2, n / 2)));
                        else lines.Add(z + dir * 18f + side * (i % 2 == 0 ? 9f : -9f) + dir * Rand.Range(-3f, 3f));
                    }
                    break;
                case Type.HitAndRun:
                case Type.Stampede:
                    // one side, a loose line: strike and go (stampede: the herd comes from the other side)
                    for (int i = 0; i < n; i++) lines.Add(z + side * 19f + dir * Mathf.Lerp(-12f, 12f, (i + 0.5f) / n) + side * Rand.Range(-2f, 2f));
                    break;
                case Type.Sniper:
                    // the long guns 45-55 out down the route, in a wide spread; nobody close
                    for (int i = 0; i < n; i++) lines.Add(z + dir * Rand.Range(42f, 55f) + side * Mathf.Lerp(-18f, 18f, (i + 0.5f) / n));
                    break;
                case Type.Area:
                    // a first ambush (L) on the caravan, a second one (both sides) 40 cells down the route for when it moves on
                    for (int i = 0; i < n; i++)
                    {
                        if (i < n * 3 / 5) lines.Add(z + side * 18f + dir * Mathf.Lerp(-12f, 12f, (i + 0.5f) / Mathf.Max(1, n * 3 / 5)));
                        else lines.Add(z + dir * 40f + (i % 2 == 0 ? side : -side) * 15f + dir * Rand.Range(-8f, 8f));
                    }
                    break;
                case Type.Ford:
                    // on the far bank, along the water; cut-offs on the near bank
                    for (int i = 0; i < n; i++) lines.Add(z + dir * 16f + side * Mathf.Lerp(-16f, 16f, (i + 0.5f) / n));
                    break;
                case Type.Kidnap:
                    // close in, both sides, to grab and go
                    for (int i = 0; i < n; i++) lines.Add(z + (i % 2 == 0 ? side : -side) * 12f + dir * Mathf.Lerp(-10f, 10f, (i / 2 + 0.5f) / Mathf.Max(1, (n + 1) / 2)));
                    break;
                case Type.Decoy:
                    // the bait (long guns) in the open down the route; the others on one flank of the ground between, and behind
                    // it across the way back
                    int bait = Mathf.Clamp(n / 4, 1, 3), rest = Mathf.Max(1, n - bait);
                    for (int i = 0; i < n; i++)
                    {
                        int k = i - bait;
                        if (k < 0) lines.Add(z + dir * 27f + side * (i * 3f - bait * 1.5f));
                        else if (k < rest * 2 / 3) lines.Add(z + side * 18f + dir * Mathf.Lerp(0f, 24f, (k + 0.5f) / Mathf.Max(1, rest * 2 / 3)));
                        else lines.Add(z - dir * 16f + side * Mathf.Lerp(-8f, 10f, (k - rest * 2 / 3 + 0.5f) / Mathf.Max(1, rest - rest * 2 / 3)));
                    }
                    break;
                case Type.Night:
                    // crept up close on three sides, the short guns and blades nearest; the long guns a little back down the route
                    for (int i = 0; i < n; i++)
                    {
                        if (i < n / 4) lines.Add(z + dir * 24f + side * Mathf.Lerp(-8f, 8f, (i + 0.5f) / Mathf.Max(1, n / 4)));
                        else
                        {
                            float a = Mathf.Lerp(-110f, 110f, (i - n / 4 + 0.5f) / Mathf.Max(1, n - n / 4));
                            lines.Add(z + Quaternion.AngleAxis(a, Vector3.up) * side * 17f);
                        }
                    }
                    break;
            }
            for (int i = 0; i < n; i++)
            {
                bool byRange = type == Type.Minefield || type == Type.Sniper || type == Type.Decoy || type == Type.Night;
                Pawn p = byRange ? longGuns[i] : enemies[i];
                Vector3 want = lines[i];
                if (cut > 0 && i >= n - 2 * cut && !byRange && type != Type.Toll && type != Type.Area)
                    want = z + dir * ((i - (n - 2 * cut)) < cut ? -26f : 26f) + side * Rand.Range(-4f, 4f);   // cut-offs on the route at both ends
                if (close < 1f) want = z + (want - z) * close;
                posts[p] = Covered(map, want, zone, taken);
            }
            return posts;
        }

        /// <summary>IEDs, minefields, roadblocks; the command IEDs (fired at the initiation) are returned.</summary>
        private static void Devices(Map map, Faction f, IntVec3 zone, Vector3 dir, Vector3 side, Type type, TechLevel tech, out List<IntVec3> command)
        {
            command = new List<IntVec3>();
            ThingDef ied = DefDatabase<ThingDef>.GetNamedSilentFail("TrapIED_HighExplosive");
            ThingDef spike = DefDatabase<ThingDef>.GetNamedSilentFail("TrapSpike");
            ThingDef trap = tech >= TechLevel.Industrial ? ied : spike;
            Vector3 z = zone.ToVector3();
            if (type == Type.IED && ied != null)
            {
                // command charges on the route at the head of the caravan (the lead element), not on all of it - the blast breaks
                // the caravan, it does not wipe it (Lab: 5 charges along the whole kill zone downed all 6 colonists in 16 s);
                // a pressure field on the far side, where the cover is
                // softened (playtest 2026-12-18): 2 charges, smaller blasts, 6 in the pressure field (Lab: 3 charges still broke a
                // 6-man caravan against Waster pirates)
                for (int k = 9; k <= 13; k += 4) { IntVec3 c = (z + dir * k + side * Rand.Range(-1f, 1f)).ToIntVec3(); if (Place(map, f, ied, c)) command.Add(c); }
                for (int i = 0; i < 6; i++) Place(map, f, ied, (z - side * Rand.Range(5f, 12f) + dir * Rand.Range(-15f, 15f)).ToIntVec3());
            }
            if (type == Type.Toll)
            {
                // the roadblock the toll is taken at; a few mines on its shoulders
                for (int k = -4; k <= 4; k++)
                {
                    IntVec3 c = (z + dir * 14f + side * k).ToIntVec3();
                    if (!c.InBounds(map) || !c.Standable(map) || c.GetEdifice(map) != null || c.GetFirstPawn(map) != null) continue;
                    Thing bag = ThingMaker.MakeThing(ThingDefOf.Sandbags, ThingDefOf.Cloth);
                    bag.SetFaction(f);
                    GenSpawn.Spawn(bag, c, map);
                }
                if (trap != null) for (int i = 0; i < 6; i++) Place(map, f, trap, (z + dir * Rand.Range(10f, 18f) + side * ((i % 2 == 0 ? 1f : -1f) * Rand.Range(6f, 10f))).ToIntVec3());
            }
            if (type == Type.Minefield)
            {
                // roadblock across the route ahead, mine bands on both shoulders of it
                for (int k = -5; k <= 5; k++)
                {
                    IntVec3 c = (z + dir * 14f + side * k).ToIntVec3();
                    if (!c.InBounds(map) || !c.Standable(map) || c.GetEdifice(map) != null || c.GetFirstPawn(map) != null) continue;
                    Thing bag = ThingMaker.MakeThing(ThingDefOf.Sandbags, ThingDefOf.Cloth);
                    bag.SetFaction(f);
                    GenSpawn.Spawn(bag, c, map);
                }
                if (trap != null)
                    for (int i = 0; i < 16; i++)
                    {
                        float s = (i % 2 == 0 ? 1f : -1f) * Rand.Range(6f, 12f);
                        Place(map, f, trap, (z + dir * Rand.Range(8f, 18f) + side * s).ToIntVec3());
                    }
            }
        }

        private static bool Place(Map map, Faction f, ThingDef def, IntVec3 c)
        {
            if (!c.InBounds(map) || !c.Standable(map) || c.GetEdifice(map) != null || c.GetFirstPawn(map) != null || c.GetFirstItem(map) != null) return false;
            Thing t = ThingMaker.MakeThing(def, def.MadeFromStuff ? (GenStuff.DefaultStuffFor(def) ?? ThingDefOf.WoodLog) : null);
            t.SetFaction(f);
            GenSpawn.Spawn(t, c, map);
            return true;
        }

        /// <summary>The initiation: the command charges on the route go off (the IEDs themselves are used up).</summary>
        private static void FireIeds(Map map, List<IntVec3> cells, Pawn instigator)
        {
            foreach (IntVec3 c in cells)
            {
                Thing t = c.GetFirstThing(map, DefDatabase<ThingDef>.GetNamedSilentFail("TrapIED_HighExplosive"));
                if (t == null) continue;
                t.Destroy(DestroyMode.Vanish);
                GenExplosion.DoExplosion(c, map, 2.9f, DamageDefOf.Bomb, instigator);   // softened from 3.9
                IedsFired++;
            }
        }
    }

    /// <summary>
    /// The ambushers' lord: hold the positions and fire from them (Defend duty at each man's own post) - the volley is the
    /// moment they see the caravan - then by type:
    /// - most: press in (vanilla's assault, kidnapping allowed) once the caravan is half down or after pressTicks;
    /// - hit and run: after 15 s of fire they go 30 cells on along the route and strike again, then leave;
    /// - sniper: they never close; when one of the caravan gets within 15 cells of any of them, they break contact;
    /// - kidnap: they press early, and leave as soon as one of them carries off a captive;
    /// - toll: paid, they let the caravan pass (leave at once).
    /// All withdraw when 35-60% of them are down (by the commander).
    /// </summary>
    public class LordJob_HSKTAI_Ambush : LordJob
    {
        private Faction faction;
        private Dictionary<Pawn, IntVec3> posts = new Dictionary<Pawn, IntVec3>();
        private float competence;
        private int pressTicks;
        private Ambush.Type type;
        private float dirX, dirZ;
        public bool paid;
        public int stage;   // hit and run: 0 first position, 1 second
        private List<Pawn> postPawns; private List<IntVec3> postCells;

        // decoy: the men behind the bait, not on the map until it is sprung. The lord owns and saves them, and lives on without
        // pawns until then (a bait shot down at once must not take the trap with it)
        private List<Pawn> hidden = new List<Pawn>();
        private IntVec3 trapAt = IntVec3.Invalid;
        private int startTick = -1, sprungTick = -1;
        public bool rushed;
        private const int DecoyWait = 1800;   // 30 s: by then the caravan has not taken the bait, they come anyway
        public int HiddenCount => hidden.Count;
        internal string HiddenState => string.Join(",", hidden.Select(p => p.ThingID + " " + (p.equipment?.Primary?.def.defName ?? "-") + " post " + (posts.TryGetValue(p, out IntVec3 c) ? c.ToString() : "none")));
        public override bool ShouldExistWithoutPawns => hidden.Count > 0;
        public override bool AddFleeToil => type != Ambush.Type.Decoy;   // vanilla's panic counts the bait alone; the withdrawal below counts everyone

        public void Hide(List<Pawn> pawns, IntVec3 at) { hidden = pawns.ToList(); trapAt = at; }

        public override void LordJobTick()
        {
            int now = Find.TickManager.TicksGame;
            if (startTick < 0) startTick = now;
            // the men without a gun go in after the first volleys (a group of mostly blades: at once); snipers' guards stay back
            if (!rushed && type != Ambush.Type.Sniper && hidden.Count == 0 && now % 30 == 0 && !paid && now - Math.Max(startTick, sprungTick) >= (Ambush.MostlyBlades(lord.ownedPawns) ? 60 : 300))
            {
                rushed = true;
                if (lord.CurLordToil is LordToil_HSKTAI_AmbushHold)
                {
                    lord.CurLordToil.UpdateAllDuties();
                    // at once: a duty alone lets them finish their wandering or their meal first (Lab, night ambush)
                    foreach (Pawn p in lord.ownedPawns.ToList()) if (p.Spawned && !p.Downed && Ambush.Blade(p)) p.jobs?.EndCurrentJob(JobCondition.InterruptForced);
                }
            }
            if (type != Ambush.Type.Decoy || hidden.Count == 0) return;
            if (now % 30 != 0) return;
            var ours = Map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Where(p => p.RaceProps.Humanlike && !p.Downed && !p.Dead).ToList();
            bool bitten = ours.Any(p => p.Position.DistanceTo(trapAt) <= 12f);
            bool baitLost = lord.numPawnsLostViolently > 0 || lord.ownedPawns.Count == 0;
            if (!bitten && !baitLost && now - startTick < DecoyWait) return;
            try { Spring(ours, bitten ? "bitten" : baitLost ? "bait lost" : "waited long enough"); }
            catch (Exception e) { TaiLog.Caught("LordJob_HSKTAI_Ambush.Spring", e); DiscardHidden(); }
        }

        /// <summary>The trap closes: the hidden men come out of cover at their places, never within 10 cells of one of yours.</summary>
        private void Spring(List<Pawn> ours, string why)
        {
            var taken = new HashSet<IntVec3>();
            IntVec3 look = ours.Count > 0 ? ours[0].Position : trapAt;
            var outNow = new List<Pawn>();
            foreach (Pawn p in hidden.ToList())
            {
                IntVec3 post = posts.TryGetValue(p, out IntVec3 w) ? w : trapAt;
                IntVec3 c = Ambush.ComeOut(Map, post, look, taken, ours);
                if (!c.IsValid && !CellFinder.TryFindRandomEdgeCellWith(x => x.Standable(Map) && Map.reachability.CanReach(x, trapAt, PathEndMode.Touch, TraverseParms.For(TraverseMode.PassDoors)), Map, 0f, out c)) continue;
                GenSpawn.Spawn(p, c, Map, Rot4.Random);
                posts[p] = c;
                hidden.Remove(p);
                outNow.Add(p);
            }
            DiscardHidden();   // no cell for them at all
            sprungTick = Find.TickManager.TicksGame;
            Ambush.DecoysSprung++;
            if (outNow.Count == 0) return;
            lord.AddPawns(outNow);
            if (TaiLog.Summary) TaiLog.Msg("decoy sprung (" + why + "): " + outNow.Count + " come out of cover");
            Messages.Message("HSKTAI_DecoySprung".Translate(outNow.Count, faction?.Name ?? "?"), new LookTargets(outNow), MessageTypeDefOf.ThreatBig);
        }

        private void DiscardHidden()
        {
            foreach (Pawn p in hidden) if (!p.Spawned && !p.Destroyed) Find.WorldPawns.PassToWorld(p, PawnDiscardDecideMode.Discard);
            hidden.Clear();
        }

        public override void Notify_MapRemoved() { base.Notify_MapRemoved(); DiscardHidden(); }
        public override void Notify_LordDestroyed() { base.Notify_LordDestroyed(); DiscardHidden(); }

        public LordJob_HSKTAI_Ambush() { }
        public LordJob_HSKTAI_Ambush(Faction f, Dictionary<Pawn, IntVec3> posts, float competence, int pressTicks, Ambush.Type type, Vector3 dir, Vector3 side)
        { faction = f; this.posts = posts; this.competence = competence; this.pressTicks = pressTicks; this.type = type; dirX = dir.x; dirZ = dir.z; }

        public IntVec3 PostOf(Pawn p)
        {
            if (!posts.TryGetValue(p, out IntVec3 c)) return IntVec3.Invalid;
            if (stage == 0 || Map == null) return c;
            // hit and run, second strike: the same line 30 cells on along the route
            return (c.ToVector3() + new Vector3(dirX, 0f, dirZ) * 30f).ToIntVec3().ClampInsideMap(Map);
        }

        public override StateGraph CreateGraph()
        {
            var g = new StateGraph();
            var hold = new LordToil_HSKTAI_AmbushHold();
            g.AddToil(hold);
            var leave = new LordToil_ExitMap(LocomotionUrgency.Jog, canDig: false, interruptCurrentJob: true) { useAvoidGrid = true };
            var press = new LordToil_AssaultColony(attackDownedIfStarving: false, canPickUpOpportunisticWeapons: true);
            if (type == Ambush.Type.HitAndRun)
            {
                var hold2 = new LordToil_HSKTAI_AmbushHold();
                g.AddToil(hold2);
                g.AddToil(leave);
                var t1 = new Transition(hold, hold2);
                t1.AddTrigger(new Trigger_TicksPassed(900));
                t1.AddPreAction(new TransitionAction_Custom(() => stage = 1));
                g.AddTransition(t1);
                var t2 = new Transition(hold2, leave);
                t2.AddTrigger(new Trigger_TicksPassed(1200));
                g.AddTransition(t2);
            }
            else
            {
                g.AddToil(press);
                g.AddToil(leave);
                if (type != Ambush.Type.Sniper)
                {
                    var toPress = new Transition(hold, press);
                    if (type == Ambush.Type.Decoy) toPress.AddTrigger(new Trigger_TickCondition(() => hidden.Count == 0 && Find.TickManager.TicksGame - sprungTick >= pressTicks, 60));   // the clock runs from the trap closing
                    else toPress.AddTrigger(new Trigger_TicksPassed(pressTicks));
                    toPress.AddTrigger(new Trigger_TickCondition(() => hidden.Count == 0 && CaravanBroken(), 120));
                    toPress.AddPostAction(new TransitionAction_EndAllJobs());
                    g.AddTransition(toPress);
                }
                else
                {
                    var breakContact = new Transition(hold, leave);
                    breakContact.AddTrigger(new Trigger_TickCondition(() => Closing(15f), 60));
                    g.AddTransition(breakContact);
                }
                if (type == Ambush.Type.Kidnap)
                {
                    var away = new Transition(press, leave);
                    away.AddSource(hold);
                    away.AddTrigger(new Trigger_TickCondition(() => lord.ownedPawns.Any(p => p.carryTracker?.CarriedThing is Pawn c && c.Faction == Faction.OfPlayer), 60));
                    g.AddTransition(away);
                }
                if (type == Ambush.Type.Night)
                {
                    var dawn = new Transition(hold, leave);   // the dark was their cover
                    dawn.AddSource(press);
                    dawn.AddTrigger(new Trigger_TickCondition(() => Map != null && Map.skyManager.CurSkyGlow > 0.6f, 250));
                    dawn.AddPostAction(new TransitionAction_Message("HSKTAI_NightAmbushDawn".Translate(faction?.Name ?? "?")));
                    g.AddTransition(dawn);
                }
                if (type == Ambush.Type.Toll)
                {
                    var letPass = new Transition(hold, leave);
                    letPass.AddTrigger(new Trigger_TickCondition(() => paid, 30));
                    letPass.AddPostAction(new TransitionAction_Message("HSKTAI_TollPaid".Translate(faction?.Name ?? "?")));
                    g.AddTransition(letPass);
                }
            }
            var toLeave = new Transition(hold, leave);
            if (type != Ambush.Type.HitAndRun) toLeave.AddSource(press);
            float breakAt = Mathf.Lerp(0.35f, 0.6f, competence);
            if (type == Ambush.Type.Decoy) toLeave.AddTrigger(new Trigger_TickCondition(() => hidden.Count == 0 && lord.numPawnsLostViolently >= lord.numPawnsEverGained * breakAt, 60));   // the bait alone is no defeat
            else toLeave.AddTrigger(new Trigger_FractionPawnsLost(breakAt));
            toLeave.AddPostAction(new TransitionAction_Message("HSKTAI_AmbushWithdraws".Translate(faction?.Name ?? "?")));
            g.AddTransition(toLeave);
            return g;
        }

        private bool CaravanBroken()
        {
            var mine = Map?.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Where(p => p.RaceProps.Humanlike).ToList();
            if (mine == null || mine.Count == 0) return true;
            return mine.Count(p => p.Downed) >= mine.Count * 0.5f;
        }

        private bool Closing(float r)
        {
            var mine = Map?.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Where(p => p.RaceProps.Humanlike && !p.Downed).ToList();
            if (mine == null) return false;
            return lord.ownedPawns.Any(a => a.Spawned && mine.Any(m => m.Position.DistanceTo(a.Position) <= r));
        }

        public override void ExposeData()
        {
            Scribe_References.Look(ref faction, "faction");
            Scribe_Values.Look(ref competence, "competence", 0.5f);
            Scribe_Values.Look(ref pressTicks, "pressTicks", 2500);
            Scribe_Values.Look(ref type, "type", Ambush.Type.LShaped);
            Scribe_Values.Look(ref dirX, "dirX", 1f);
            Scribe_Values.Look(ref dirZ, "dirZ", 0f);
            Scribe_Values.Look(ref paid, "paid", false);
            Scribe_Values.Look(ref stage, "stage", 0);
            Scribe_Collections.Look(ref hidden, "hidden", LookMode.Deep);   // before the posts, which refer to them
            Scribe_Values.Look(ref trapAt, "trapAt", IntVec3.Invalid);
            Scribe_Values.Look(ref startTick, "startTick", -1);
            Scribe_Values.Look(ref sprungTick, "sprungTick", -1);
            Scribe_Values.Look(ref rushed, "rushed", false);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) { if (hidden == null) hidden = new List<Pawn>(); hidden.RemoveAll(p => p == null); }
            Scribe_Collections.Look(ref posts,"posts", LookMode.Reference, LookMode.Value, ref postPawns, ref postCells);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && posts == null) posts = new Dictionary<Pawn, IntVec3>();
        }
    }

    public class LordToil_HSKTAI_AmbushHold : LordToil
    {
        public override bool ForceHighStoryDanger => true;
        public override void UpdateAllDuties()
        {
            var job = lord.LordJob as LordJob_HSKTAI_Ambush;
            foreach (Pawn p in lord.ownedPawns)
            {
                if (job != null && job.rushed && Ambush.Blade(p)) { p.mindState.duty = new PawnDuty(DutyDefOf.AssaultColony); continue; }
                IntVec3 post = job?.PostOf(p) ?? IntVec3.Invalid;
                p.mindState.duty = new PawnDuty(DutyDefOf.Defend, post.IsValid ? post : p.Position, 2f);
            }
        }
    }

    /// <summary>The hook: vanilla's enemy-faction ambush on a caravan is set up as a real ambush instead.</summary>
    [HarmonyPatch]
    public static class Patch_AmbushExecute
    {
        public static MethodBase TargetMethod() => AccessTools.Method(typeof(IncidentWorker_Ambush), "DoExecute");

        public static bool Prefix(IncidentWorker_Ambush __instance, IncidentParms parms, List<Pawn> generatedEnemies, ref bool __result)
        {
            Map map = null;
            try
            {
                var s = TacticalAIMod.Settings;
                if (s == null || !s.enabled || !s.ambushes || !(__instance is IncidentWorker_Ambush_EnemyFaction) || !(parms.target is Caravan caravan) || parms.faction == null
                    || generatedEnemies.NullOrEmpty() || !generatedEnemies.Any(p => p.RaceProps.Humanlike)) return true;
                // on a road it may be a toll checkpoint instead (Checkpoint); a revenge never asks for money
                bool checkpoint = !GameComponent_Revenge.IsRevenge(parms) && Checkpoint.Wanted(caravan, parms.faction, generatedEnemies);
                PlanetTile dest = caravan.pather != null && caravan.pather.Moving ? caravan.pather.Destination : PlanetTile.Invalid;
                // the map and the caravan as vanilla makes them; the enemy group is taken off again and laid in ambush
                map = CaravanIncidentUtility.SetupCaravanAttackMap(caravan, generatedEnemies, sendLetterIfRelatedPawns: false);
                foreach (Pawn p in generatedEnemies) if (p.Spawned) p.DeSpawn();
                if (checkpoint)
                {
                    Find.TickManager.Notify_GeneratedPotentiallyHostileMap();
                    Checkpoint.Setup(map, generatedEnemies, parms.faction, dest);   // its window is the message: no letter
                    __result = true;
                    return false;
                }
                var mine = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).ToList();
                IntVec3 at = mine.Count > 0 ? new IntVec3((int)mine.Average(p => p.Position.x), 0, (int)mine.Average(p => p.Position.z)) : map.Center;
                Ambush.Setup(map, generatedEnemies, parms.faction, at);
                TaggedString label = __instance.def.letterLabel, text = __instance.def.letterText.Formatted(caravan.Name, parms.faction.def.pawnsPlural, parms.faction.NameColored).Resolve();
                var seen = generatedEnemies.Where(p => p.Spawned).ToList();   // not the hidden part of a decoy
                PawnRelationUtility.Notify_PawnsSeenByPlayer_Letter(seen, ref label, ref text, "LetterRelatedPawnsGroupGeneric".Translate(Faction.OfPlayer.def.pawnsPlural), true, true);
                string revenge = GameComponent_Revenge.IsRevenge(parms) ? "\n\n" + "HSKTAI_RevengeLine".Translate(parms.faction.NameColored, GameComponent_Revenge.ForcedPlace) : "";
                Find.LetterStack.ReceiveLetter(label, text + "\n\n" + (Ambush.LastDecoyHidden ? Ambush.LastTypeLabel : "HSKTAI_AmbushTypeLine".Translate(Ambush.LastTypeLabel).Resolve()) + revenge, __instance.def.letterDef, new LookTargets(seen), parms.faction);
                Find.TickManager.Notify_GeneratedPotentiallyHostileMap();
                __result = true;
                return false;
            }
            catch (Exception e)
            {
                TaiLog.Caught("Patch_AmbushExecute (vanilla ambush instead)", e);
                if (map == null) return true;
                // the caravan is on the ambush map already: vanilla must not make a second one. Its plain attack instead
                var loose = generatedEnemies.Where(p => !p.Dead && !p.Destroyed && p.GetLord() == null).ToList();
                foreach (Pawn p in loose.Where(p => !p.Spawned))
                {
                    CellFinder.TryFindRandomEdgeCellWith(c => c.Standable(map), map, 0f, out IntVec3 edge);
                    GenSpawn.Spawn(p, edge, map);
                }
                if (loose.Count > 0) LordMaker.MakeNewLord(parms.faction, new LordJob_AssaultColony(parms.faction, canKidnap: true, canTimeoutOrFlee: false), map, loose);
                __result = true;
                return false;
            }
        }
    }
}
