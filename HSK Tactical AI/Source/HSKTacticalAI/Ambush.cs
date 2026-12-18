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
    /// Real ambushes on caravans (Martin 2026-12-18, ailab/plan_ambush.md). Vanilla's caravan ambush makes a small map,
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
        public enum Type { LShaped, Linear, IED, Minefield }
        public static int Made, Detected, IedsFired;
        public static string LastWhy = "";
        public static Type LastType;

        /// <summary>Set up an ambush on this map: the enemies (already generated, not spawned) are placed and given their lord.</summary>
        public static bool Setup(Map map, List<Pawn> enemies, Faction f, IntVec3 caravanAt, Type? forced = null, bool? forceDetected = null)
        {
            var s = TacticalAIMod.Settings;
            if (enemies.NullOrEmpty() || f == null) return false;
            Pawn leader = enemies.Where(p => p.RaceProps.Humanlike).OrderByDescending(p => p.skills?.GetSkill(SkillDefOf.Intellectual)?.Level ?? 0).FirstOrDefault();
            float competence = leader == null ? 0.3f : Competence.Combine(Competence.TechCeiling(f.def.techLevel), Competence.Intelligence(leader, out _));
            TechLevel tech = f.def.techLevel;
            Type type = forced ?? PickType(tech, competence);

            // the scout
            var caravan = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).Where(p => p.RaceProps.Humanlike && !p.Downed).ToList();
            Pawn scout = caravan.OrderByDescending(ScoutSkill).FirstOrDefault();
            float concealment = Mathf.Lerp(0.05f, 0.35f, competence) + (map.skyManager.CurSkyGlow < 0.4f ? 0.1f : 0f);
            float chance = scout == null ? 0.05f : Mathf.Clamp(s.ambushScoutBase + ScoutSkill(scout) * 0.04f - concealment, 0.05f, 0.85f);
            bool detected = forceDetected ?? Rand.Chance(chance);

            // the route: through the caravan, along the map's longer free direction; the kill zone on the caravan, or ahead of it if seen
            Vector3 dir = RouteDir(map, caravanAt);
            IntVec3 zone = detected ? (caravanAt.ToVector3() + dir * 32f).ToIntVec3().ClampInsideMap(map) : caravanAt;
            Vector3 side = new Vector3(-dir.z, 0f, dir.x);
            if (Rand.Bool) side = -side;

            var posts = Positions(map, zone, dir, side, type, enemies);
            var placed = new List<Pawn>();
            foreach (Pawn p in enemies)
            {
                if (!posts.TryGetValue(p, out IntVec3 c) || !c.IsValid) c = CellFinder.RandomClosewalkCellNear((zone.ToVector3() + side * 22f).ToIntVec3().ClampInsideMap(map), map, 6);
                GenSpawn.Spawn(p, c, map, Rot4.Random);
                posts[p] = c;
                placed.Add(p);
            }
            Devices(map, f, zone, dir, side, type, tech, out List<IntVec3> commandIeds);

            var job = new LordJob_HSKTAI_Ambush(f, posts, competence, detected ? s.ambushPressTicks : Mathf.RoundToInt(s.ambushPressTicks * 0.5f));
            LordMaker.MakeNewLord(f, job, map, placed);
            if (!detected && commandIeds.Count > 0) FireIeds(map, commandIeds, leader);   // the initiation: the charges go first
            Made++;
            LastType = type;
            if (detected) Detected++;
            LastWhy = f.def.defName + " " + type + " ambush (" + tech + ", competence " + competence.ToString("0.00") + ", " + placed.Count + " ambushers), scout "
                      + (scout?.LabelShort ?? "none") + " " + (chance * 100f).ToString("0") + "% -> " + (detected ? "SPOTTED" : "missed");
            if (TaiLog.Summary) TaiLog.Msg(LastWhy);
            if (detected)
                Find.LetterStack.ReceiveLetter("HSKTAI_AmbushSpottedLabel".Translate(), "HSKTAI_AmbushSpottedText".Translate(scout.LabelShort, f.Name, TypeLabel(type)),
                    LetterDefOf.ThreatBig, new LookTargets(placed));
            return true;
        }

        public static string TypeLabel(Type t) => ("HSKTAI_AmbushType_" + t).Translate();

        private static float ScoutSkill(Pawn p)
        {
            float shoot = p.skills?.GetSkill(SkillDefOf.Shooting)?.Level ?? 0;
            float intel = p.skills?.GetSkill(SkillDefOf.Intellectual)?.Level ?? 0;
            float sight = p.health?.capacities?.GetLevel(PawnCapacityDefOf.Sight) ?? 1f;
            return (shoot * 0.6f + intel * 0.4f) * sight;
        }

        private static Type PickType(TechLevel tech, float competence)
        {
            bool explosives = tech >= TechLevel.Industrial;
            var w = new List<(Type t, float w)>
            {
                (Type.Linear, Mathf.Lerp(1.5f, 0.6f, competence)),
                (Type.LShaped, Mathf.Lerp(0.4f, 1.5f, competence)),
                (Type.IED, explosives ? Mathf.Lerp(0.2f, 1.2f, competence) : 0f),
                (Type.Minefield, Mathf.Lerp(0.2f, 1f, competence) * (explosives ? 1f : 0.4f)),   // tribes: spike bands
            };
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

        private static IntVec3 Covered(Map map, Vector3 want, IntVec3 lookAt, HashSet<IntVec3> taken)
        {
            IntVec3 w = want.ToIntVec3().ClampInsideMap(map);
            IntVec3 best = IntVec3.Invalid;
            float bs = float.MaxValue;
            foreach (IntVec3 c in GenRadial.RadialCellsAround(w, 5f, true))
            {
                if (!c.InBounds(map) || !c.Standable(map) || taken.Contains(c) || c.GetFirstPawn(map) != null) continue;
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
                    // overwatch far down the route with the long guns, a few riflemen by the roadblock
                    for (int i = 0; i < n; i++)
                    {
                        if (i < Mathf.Max(2, n / 2)) lines.Add(z + dir * 45f + side * Mathf.Lerp(-10f, 10f, (i + 0.5f) / Mathf.Max(2, n / 2)));
                        else lines.Add(z + dir * 18f + side * (i % 2 == 0 ? 9f : -9f) + dir * Rand.Range(-3f, 3f));
                    }
                    break;
            }
            for (int i = 0; i < n; i++)
            {
                Pawn p = type == Type.Minefield ? longGuns[i] : enemies[i];
                Vector3 want = lines[i];
                if (cut > 0 && i >= n - 2 * cut && type != Type.Minefield)
                    want = z + dir * ((i - (n - 2 * cut)) < cut ? -26f : 26f) + side * Rand.Range(-4f, 4f);   // cut-offs on the route at both ends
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
                for (int k = 7; k <= 15; k += 4) { IntVec3 c = (z + dir * k + side * Rand.Range(-1f, 1f)).ToIntVec3(); if (Place(map, f, ied, c)) command.Add(c); }
                for (int i = 0; i < 10; i++) Place(map, f, ied, (z - side * Rand.Range(5f, 12f) + dir * Rand.Range(-15f, 15f)).ToIntVec3());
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
                GenExplosion.DoExplosion(c, map, 3.9f, DamageDefOf.Bomb, instigator);
                IedsFired++;
            }
        }
    }

    /// <summary>
    /// The ambushers' lord: hold the positions and fire from them (Defend duty at each man's own post) - the volley is the
    /// moment they see the caravan; then press in (vanilla's assault, kidnapping allowed) once the caravan is half down or
    /// after pressTicks; withdraw when half of them are down.
    /// </summary>
    public class LordJob_HSKTAI_Ambush : LordJob
    {
        private Faction faction;
        private Dictionary<Pawn, IntVec3> posts = new Dictionary<Pawn, IntVec3>();
        private float competence;
        private int pressTicks;
        private List<Pawn> postPawns; private List<IntVec3> postCells;

        public LordJob_HSKTAI_Ambush() { }
        public LordJob_HSKTAI_Ambush(Faction f, Dictionary<Pawn, IntVec3> posts, float competence, int pressTicks)
        { faction = f; this.posts = posts; this.competence = competence; this.pressTicks = pressTicks; }

        public IntVec3 PostOf(Pawn p) => posts.TryGetValue(p, out IntVec3 c) ? c : IntVec3.Invalid;

        public override StateGraph CreateGraph()
        {
            var g = new StateGraph();
            var hold = new LordToil_HSKTAI_AmbushHold();
            g.AddToil(hold);
            var press = new LordToil_AssaultColony(attackDownedIfStarving: false, canPickUpOpportunisticWeapons: true);
            g.AddToil(press);
            var leave = new LordToil_ExitMap(LocomotionUrgency.Jog, canDig: false, interruptCurrentJob: true) { useAvoidGrid = true };
            g.AddToil(leave);
            var toPress = new Transition(hold, press);
            toPress.AddTrigger(new Trigger_TicksPassed(pressTicks));
            toPress.AddTrigger(new Trigger_TickCondition(() => CaravanBroken(), 120));
            g.AddTransition(toPress);
            var toLeave = new Transition(hold, leave);
            toLeave.AddSource(press);
            toLeave.AddTrigger(new Trigger_FractionPawnsLost(Mathf.Lerp(0.35f, 0.6f, competence)));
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

        public override void ExposeData()
        {
            Scribe_References.Look(ref faction, "faction");
            Scribe_Values.Look(ref competence, "competence", 0.5f);
            Scribe_Values.Look(ref pressTicks, "pressTicks", 2500);
            Scribe_Collections.Look(ref posts, "posts", LookMode.Reference, LookMode.Value, ref postPawns, ref postCells);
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
            try
            {
                var s = TacticalAIMod.Settings;
                if (s == null || !s.enabled || !s.ambushes || !(__instance is IncidentWorker_Ambush_EnemyFaction) || !(parms.target is Caravan caravan) || parms.faction == null
                    || generatedEnemies.NullOrEmpty() || !generatedEnemies.Any(p => p.RaceProps.Humanlike)) return true;
                // the map and the caravan as vanilla makes them; the enemy group is taken off again and laid in ambush
                Map map = CaravanIncidentUtility.SetupCaravanAttackMap(caravan, generatedEnemies, sendLetterIfRelatedPawns: false);
                foreach (Pawn p in generatedEnemies) if (p.Spawned) p.DeSpawn();
                var mine = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer).ToList();
                IntVec3 at = mine.Count > 0 ? new IntVec3((int)mine.Average(p => p.Position.x), 0, (int)mine.Average(p => p.Position.z)) : map.Center;
                Ambush.Setup(map, generatedEnemies, parms.faction, at);
                TaggedString label = __instance.def.letterLabel, text = __instance.def.letterText.Formatted(caravan.Name, parms.faction.def.pawnsPlural, parms.faction.NameColored).Resolve();
                PawnRelationUtility.Notify_PawnsSeenByPlayer_Letter(generatedEnemies, ref label, ref text, "LetterRelatedPawnsGroupGeneric".Translate(Faction.OfPlayer.def.pawnsPlural), true, true);
                Find.LetterStack.ReceiveLetter(label, text + "\n\n" + "HSKTAI_AmbushTypeLine".Translate(Ambush.TypeLabel(Ambush.LastType)), __instance.def.letterDef, new LookTargets(generatedEnemies), parms.faction);
                Find.TickManager.Notify_GeneratedPotentiallyHostileMap();
                __result = true;
                return false;
            }
            catch (Exception e) { TaiLog.Caught("Patch_AmbushExecute (vanilla ambush instead)", e); return true; }
        }
    }
}
