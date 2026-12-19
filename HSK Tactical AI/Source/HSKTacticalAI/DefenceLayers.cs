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
    /// NPC base defence, steps 4-6 (plan_defence.md; playtest 2026-12-18 "go"): the inner keep, alarm and reinforcements,
    /// evacuation. Per hostile base lord (LordJob_DefendBase), checked every 250 ticks with DefencePosts:
    ///
    /// - Keep: once the outer line is breached (an attacker within the base's sandbag ring) or defenceKeepLoss (40%) of
    ///   the defenders are down, the posts move inside: the indoor cell beside each of the faction's doors facing the
    ///   attackers - every door a killing ground (DefencePosts.Assign asks InKeep).
    /// - Reinforcements: Industrial and up, once attackers are at the base, call help from a nearby settlement after
    ///   defenceReinforceDelay (2500 ticks): defenceReinforceShare (40%) of the starting defenders' strength, walking in
    ///   from the edge away from the attackers (Spacer and up: drop pods by the base centre). Up to defenceReinforceWaves
    ///   (2) calls, each only while the base's leader (its best fighter at the start, or the faction leader if present)
    ///   still stands. Human-wave factions and dull commands (no Reinforce-type doctrine) do not call.
    /// - Evacuation: when defenceEvacuateLoss (75%) are down and the odds are below 0.35, the survivors leave the map
    ///   (fleeing, not a charge); the leader first.
    /// </summary>
    public static class DefenceLayers
    {
        public static int KeepFalls, ReinforceCalls, ReinforcePawns, Evacuations;
        public static string LastWhy = "";

        /// <summary>One base's defence state; saved with the game (GameComponent_DefenceState), so a reload in the middle of
        /// a base fight keeps its starting strength, leader, reinforcement calls and keep/evacuation decisions.</summary>
        public class BaseState : IExposable
        {
            public int lordId;
            public IntVec3 center;
            public int startCount;
            public float startScore;
            public float ringRadius;
            public Pawn leader;
            public int contactTick = -1;
            public int calls;
            public int lastCall = -99999;
            public bool keep, evacuated;
            public List<Pawn> pending = new List<Pawn>();

            public void ExposeData()
            {
                Scribe_Values.Look(ref lordId, "lordId", 0);
                Scribe_Values.Look(ref center, "center");
                Scribe_Values.Look(ref startCount, "startCount", 0);
                Scribe_Values.Look(ref startScore, "startScore", 0f);
                Scribe_Values.Look(ref ringRadius, "ringRadius", 22f);
                Scribe_References.Look(ref leader, "leader");
                Scribe_Values.Look(ref contactTick, "contactTick", -1);
                Scribe_Values.Look(ref calls, "calls", 0);
                Scribe_Values.Look(ref lastCall, "lastCall", -99999);
                Scribe_Values.Look(ref keep, "keep", false);
                Scribe_Values.Look(ref evacuated, "evacuated", false);
                Scribe_Collections.Look(ref pending, "pending", LookMode.Reference);
                if (Scribe.mode == LoadSaveMode.PostLoadInit) { if (pending == null) pending = new List<Pawn>(); pending.RemoveAll(p => p == null); }
            }
        }
        internal static readonly Dictionary<int, BaseState> states = new Dictionary<int, BaseState>();
        public static void ResetForGame() => states.Clear();

        public static bool InKeep(Lord lord) => states.TryGetValue(lord.loadID, out var st) && st.keep;

        public static void Tick(Map map)
        {
            var s = TacticalAIMod.Settings;
            if (s == null || !s.defenceLayers) return;
            foreach (Lord lord in map.lordManager.lords.ToList())
            {
                if (lord.faction == null || !lord.faction.HostileTo(Faction.OfPlayer) || !DefenceLords.IsDefence(lord)) continue;
                try { Step(map, lord); } catch (Exception e) { TaiLog.Caught("DefenceLayers", e); }
            }
        }

        private static BaseState StateFor(Map map, Lord lord)
        {
            if (states.TryGetValue(lord.loadID, out var st)) return st;
            IntVec3 c = DefenceLords.Center(lord);
            if (!c.IsValid) return null;
            var able = lord.ownedPawns.Where(p => p.Spawned && !p.Downed && !p.Dead).ToList();
            float ring = 0f;
            foreach (Thing b in map.listerThings.ThingsOfDef(ThingDefOf.Sandbags))
                if (b.Faction == lord.faction && b.Position.DistanceTo(c) <= 45f) ring = Mathf.Max(ring, b.Position.DistanceTo(c));
            if (ring <= 0f) ring = 22f;
            Pawn leader = able.FirstOrDefault(p => p == lord.faction.leader) ?? able.OrderByDescending(ForceEstimate.PawnScore).FirstOrDefault();
            st = new BaseState { lordId = lord.loadID, center = c, startCount = able.Count, startScore = able.Sum(ForceEstimate.PawnScore), ringRadius = ring, leader = leader };
            states[lord.loadID] = st;
            return st;
        }

        private static void Step(Map map, Lord lord)
        {
            var s = TacticalAIMod.Settings;
            var st = StateFor(map, lord);
            if (st == null || st.evacuated || st.startCount == 0) return;
            if (st.pending.Count > 0)
            {
                var landed = st.pending.Where(p => p != null && p.Spawned && !p.Dead && p.Map == map).ToList();
                st.pending.RemoveAll(p => p == null || p.Dead || p.Destroyed || landed.Contains(p));
                if (landed.Count > 0) lord.AddPawns(landed);
            }
            int now = Find.TickManager.TicksGame;
            var attackers = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer)
                .Where(p => !p.Downed && !p.Dead && (p.RaceProps.Humanlike || p.RaceProps.IsMechanoid) && p.Position.DistanceTo(st.center) <= 70f).ToList();
            if (attackers.Count == 0) return;
            if (st.contactTick < 0) st.contactTick = now;
            var able = lord.ownedPawns.Where(p => p.Spawned && !p.Downed && !p.Dead).ToList();
            float lost = 1f - (float)able.Count / st.startCount;

            // ---- keep ----
            if (!st.keep && (lost >= s.defenceKeepLoss || attackers.Count(a => a.Position.DistanceTo(st.center) < st.ringRadius - 1f) >= Math.Min(s.defenceKeepAttackers, attackers.Count)))
            {
                st.keep = true;
                KeepFalls++;
                LastWhy = lord.faction.Name + ": outer line " + (lost >= s.defenceKeepLoss ? "bled (" + lost.ToStringPercent() + " down)" : "breached") + " - falling back to the doors";
                if (TaiLog.Summary) TaiLog.Msg(LastWhy);
            }

            // ---- evacuation ----
            float att = attackers.Sum(ForceEstimate.PawnScore);
            float def = able.Sum(ForceEstimate.PawnScore);
            if (lost >= s.defenceEvacuateLoss && att > 0f && def / att < 0.35f && !Temperament.IsWave(lord.faction))
            {
                st.evacuated = true;
                Evacuations++;
                if (s.defenceScorch && Rand.Chance(s.defenceScorchChance)) Scorch(map, lord.faction, st.center, able.FirstOrDefault());
                var go = able.Where(p => !p.InMentalState).OrderBy(p => p == st.leader ? 0 : 1).ToList();
                foreach (Pawn p in go) lord.RemovePawn(p);
                if (go.Count > 0) LordMaker.MakeNewLord(lord.faction, new LordJob_ExitMapBest(LocomotionUrgency.Sprint, canDig: false, canDefendSelf: true), map, go);
                LastWhy = lord.faction.Name + ": base lost (" + lost.ToStringPercent() + " down, odds " + (def / att).ToString("0.00") + ") - " + go.Count + " survivors evacuate";
                if (TaiLog.Summary) TaiLog.Msg(LastWhy);
                return;
            }

            // ---- reinforcements ---- (a base's; the few guards of a quest or event site have nobody to call)
            if (!(lord.LordJob is LordJob_DefendBase)) return;
            if (lord.faction.def.techLevel < TechLevel.Industrial || Temperament.IsWave(lord.faction) || !Competence.KnowsLord(lord, Doctrine.ForceCheck)) return;
            if (st.calls >= s.defenceReinforceWaves || now - st.contactTick < s.defenceReinforceDelay || now - st.lastCall < s.defenceReinforceDelay) return;
            if (st.leader == null || st.leader.Dead || st.leader.Downed || !st.leader.Spawned) return;   // no one left to call
            Reinforce(map, lord, st, attackers);
        }

        private static void Reinforce(Map map, Lord lord, BaseState st, List<Pawn> attackers)
        {
            var s = TacticalAIMod.Settings;
            st.lastCall = Find.TickManager.TicksGame;   // the call itself is counted when they arrive
            float points = Mathf.Max(250f, st.startScore * s.defenceReinforceShare * 10f);
            var parms = new PawnGroupMakerParms { groupKind = PawnGroupKindDefOf.Combat, faction = lord.faction, points = points, tile = map.Tile, inhabitants = true };
            int cap = Mathf.Max(2, Mathf.RoundToInt(st.startCount * s.defenceReinforceShare));
            GroupTrickle.Begin(map, parms, cap, () => !st.evacuated && map.lordManager.lords.Contains(lord), pawns => Arrive(map, lord, st, pawns), "base reinforcements");
        }

        private static void Arrive(Map map, Lord lord, BaseState st, List<Pawn> pawns)
        {
            var s = TacticalAIMod.Settings;
            st.calls++;
            var attackers = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Where(p => !p.Downed && !p.Dead).ToList();
            if (attackers.Count == 0) attackers = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).ToList();
            if (attackers.Count == 0) { foreach (Pawn p in pawns) Find.WorldPawns.PassToWorld(p, RimWorld.Planet.PawnDiscardDecideMode.Discard); return; }
            Vector3 threat = Vector3.zero;
            foreach (Pawn a in attackers) threat += a.Position.ToVector3();
            threat /= attackers.Count;
            if (lord.faction.def.techLevel >= TechLevel.Spacer)
            {
                IntVec3 drop = DropCellFinder.TradeDropSpot(map);
                if (!CellFinder.TryFindRandomCellNear(st.center, map, 8, c => c.Standable(map) && !c.Roofed(map) && !c.Fogged(map), out drop)) drop = st.center;
                DropPodUtility.DropThingsNear(drop, map, pawns.Cast<Thing>(), 110, false, false, true, false, true, lord.faction);
                st.pending.AddRange(pawns);   // they join when they land
            }
            else
            {
                // from the edge away from the attackers
                Vector3 away = (st.center.ToVector3() - threat).normalized;
                IntVec3 target = (st.center.ToVector3() + away * 200f).ToIntVec3().ClampInsideMap(map);
                if (!CellFinder.TryFindRandomEdgeCellWith(c => c.Standable(map) && c.DistanceTo(target) < 60f && map.reachability.CanReach(c, st.center, PathEndMode.Touch, TraverseMode.PassDoors, Danger.Deadly), map, 0f, out IntVec3 edge)
                    && !CellFinder.TryFindRandomEdgeCellWith(c => c.Standable(map) && map.reachability.CanReach(c, st.center, PathEndMode.Touch, TraverseMode.PassDoors, Danger.Deadly), map, 0f, out edge))
                {
                    foreach (Pawn p in pawns) Find.WorldPawns.PassToWorld(p, RimWorld.Planet.PawnDiscardDecideMode.Discard);
                    return;
                }
                foreach (Pawn p in pawns) GenSpawn.Spawn(p, CellFinder.RandomClosewalkCellNear(edge, map, 5), map);
                foreach (Pawn p in pawns) lord.AddPawn(p);
            }
            ReinforceCalls++;
            ReinforcePawns += pawns.Count;
            LastWhy = lord.faction.Name + ": reinforcements called (" + st.calls + "/" + s.defenceReinforceWaves + "): " + pawns.Count + (lord.faction.def.techLevel >= TechLevel.Spacer ? " by drop pod" : " from the edge");
            if (TaiLog.Summary) TaiLog.Msg(LastWhy);
        }

        public static int Scorched, ScorchFires, ScorchWrecked;

        /// <summary>
        /// Scorched earth (playtest 2026-12-18: "destroy their own base before fleeing, so set everything on fire and then
        /// retreating, so to not leave anything to the enemy"): the base's guns, turrets and mortars are wrecked, and fires
        /// are started in its buildings and stores - one per roofed room and stockpile area, up to 20.
        /// </summary>
        private static void Scorch(Map map, Faction f, IntVec3 center, Pawn instigator)
        {
            int wrecked = 0, fires = 0;
            foreach (Building b in map.listerBuildings.allBuildingsNonColonist.ToList())
            {
                if (b.Faction != f || b.Destroyed || b.Position.DistanceTo(center) > 45f) continue;
                if (b is Building_Turret || b.def.building?.IsMortar == true) { b.Destroy(DestroyMode.KillFinalize); wrecked++; }
            }
            var rooms = new HashSet<Room>();
            var lit = new List<IntVec3>();
            foreach (Building b in map.listerBuildings.allBuildingsNonColonist.ToList())
            {
                if (fires >= 20) break;
                if (b.Faction != f || b.Destroyed || b.Position.DistanceTo(center) > 45f || !b.def.useHitPoints || b.GetStatValue(StatDefOf.Flammability) <= 0f) continue;
                IntVec3 c = b.InteractionCell.IsValid && b.def.hasInteractionCell ? b.InteractionCell : b.Position;
                Room r = c.GetRoom(map);
                if (r != null && !r.PsychologicallyOutdoors && !rooms.Add(r)) continue;   // one fire per room is enough
                if (lit.Any(x => x.DistanceToSquared(c) < 25)) continue;
                if (FireUtility.TryStartFireIn(c, map, 1f, instigator)) { fires++; lit.Add(c); }
            }
            // their stores: stacks of items lying in the base
            foreach (Thing t in map.listerThings.AllThings.Where(t => t.def.category == ThingCategory.Item && t.Spawned && t.Position.DistanceTo(center) <= 30f && t.GetStatValue(StatDefOf.Flammability) > 0f).InRandomOrder().ToList())
            {
                if (fires >= 20) break;
                if (lit.Any(x => x.DistanceToSquared(t.Position) < 25)) continue;
                if (FireUtility.TryStartFireIn(t.Position, map, 1f, instigator)) { fires++; lit.Add(t.Position); }
            }
            Scorched++; ScorchFires += fires; ScorchWrecked += wrecked;
            LastWhy = f.Name + ": scorched earth - " + wrecked + " guns wrecked, " + fires + " fires set";
            if (TaiLog.Summary) TaiLog.Msg(LastWhy);
        }

        /// <summary>Keep posts: the indoor cell beside each of the faction's doors, the doors facing the attackers first.</summary>
        public static List<IntVec3> KeepPosts(Map map, Faction f, IntVec3 center, Vector3 toThreat, int want)
        {
            var cand = new List<(IntVec3 c, float score)>();
            foreach (Building b in map.listerBuildings.allBuildingsNonColonist)
            {
                if (b.Faction != f || !b.def.IsDoor || b.Destroyed || b.Position.DistanceTo(center) > 40f) continue;
                foreach (IntVec3 adj in GenAdj.CardinalDirections.Select(d => b.Position + d))
                {
                    if (!adj.InBounds(map) || !adj.Standable(map) || !adj.Roofed(map) || adj.GetEdifice(map) != null) continue;
                    // a step back from the door, if the room allows: out of the doorway's line, still covering it
                    IntVec3 back = adj + (adj - b.Position);
                    IntVec3 post = back.InBounds(map) && back.Standable(map) && back.Roofed(map) && back.GetEdifice(map) == null ? back : adj;
                    float facing = Vector3.Dot((b.Position - center).ToVector3().normalized, toThreat);
                    cand.Add((post, facing));
                }
            }
            var chosen = new List<IntVec3>();
            foreach (var x in cand.OrderByDescending(x => x.score))
            {
                if (chosen.Count >= want) break;
                if (chosen.Contains(x.c)) continue;
                chosen.Add(x.c);
            }
            return chosen;
        }
    }
}
