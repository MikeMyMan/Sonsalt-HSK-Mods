using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace HSKTacticalAI
{
    /// <summary>
    /// Revenge ambushes (playtest 2026-12-18: "after attacking a camp, there should be a higher chance to being ambushed from
    /// other members of the same faction ... if you're leaving, there's a good chance that they want to revenge the attack
    /// and thereby laying an ambush on your way out").
    ///
    /// - A grudge: one of your people kills a member of a faction on that faction's own map (its settlement, outpost or
    ///   camp). Kills there are counted, with the kind of place.
    /// - On the way out: when one of your caravans is on the world map at that tile (it has left the map), the faction may
    ///   lay an ambush for it: chance by the place (camp 35%, outpost 50%, town 65%, city 80%) + 5% per kill, at most 95%,
    ///   x revengeChanceScale; it comes 3-36 hours later, while the caravan travels, with 1.25x the storyteller's points,
    ///   and the letter says they followed you. One per raid on a place; the faction must still be hostile.
    /// The ambush itself is the caravan ambush (Ambush.Setup) with the faction forced.
    /// </summary>
    public class GameComponent_Revenge : GameComponent
    {
        public class Grudge : IExposable
        {
            public Faction faction;
            public int tile = -1;
            public int kills;
            public string kind = "";
            public string placeLabel = "";
            public int lastTick;
            public void ExposeData()
            {
                Scribe_References.Look(ref faction, "faction");
                Scribe_Values.Look(ref tile, "tile", -1);
                Scribe_Values.Look(ref kills, "kills", 0);
                Scribe_Values.Look(ref kind, "kind", "");
                Scribe_Values.Look(ref placeLabel, "placeLabel", "");
                Scribe_Values.Look(ref lastTick, "lastTick", 0);
            }
        }

        public class Pending : IExposable
        {
            public Faction faction;
            public Caravan caravan;
            public int dueTick;
            public string placeLabel = "";
            public void ExposeData()
            {
                Scribe_References.Look(ref faction, "faction");
                Scribe_References.Look(ref caravan, "caravan");
                Scribe_Values.Look(ref dueTick, "dueTick", 0);
                Scribe_Values.Look(ref placeLabel, "placeLabel", "");
            }
        }

        public List<Grudge> grudges = new List<Grudge>();
        public List<Pending> pending = new List<Pending>();
        public static int Scheduled, Fired, Rolled;
        public static GameComponent_Revenge Instance => Current.Game?.GetComponent<GameComponent_Revenge>();

        public GameComponent_Revenge(Game game) { }

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref grudges, "grudges", LookMode.Deep);
            Scribe_Collections.Look(ref pending, "pending", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (grudges == null) grudges = new List<Grudge>();
                if (pending == null) pending = new List<Pending>();
                grudges.RemoveAll(g => g.faction == null);
                pending.RemoveAll(p => p.faction == null || p.caravan == null);
            }
        }

        /// <summary>A member of faction f was killed by the player on f's own map.</summary>
        public void NoteKill(Map map, Faction f)
        {
            int tile = map.Tile;
            var g = grudges.FirstOrDefault(x => x.faction == f && x.tile == tile);
            if (g == null)
            {
                int people = map.mapPawns.SpawnedPawnsInFaction(f).Count(p => p.RaceProps.Humanlike);
                g = new Grudge { faction = f, tile = tile, kind = BaseFortify.KindOf(map, people + 1).ToString(), placeLabel = map.Parent?.LabelCap ?? "" };
                grudges.Add(g);
            }
            g.kills++;
            g.lastTick = Find.TickManager.TicksGame;
        }

        public override void GameComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            if (now % 250 != 0) return;
            var s = TacticalAIMod.Settings;
            if (s == null || !s.enabled || !s.ambushes || !s.revengeAmbushes) return;
            try
            {
                // a caravan leaving a place it raided: roll the revenge
                foreach (var g in grudges.ToList())
                {
                    if (g.faction == null || g.faction.defeated || !g.faction.HostileTo(Faction.OfPlayer) || now - g.lastTick > 10 * 60000) { grudges.Remove(g); continue; }
                    Caravan c = Find.WorldObjects.Caravans.FirstOrDefault(x => x.Faction == Faction.OfPlayer && x.Tile == g.tile && x.PawnsListForReading.Any(p => p.RaceProps.Humanlike));
                    if (c == null) continue;
                    grudges.Remove(g);
                    float baseChance = g.kind == "City" ? 0.8f : g.kind == "Town" ? 0.65f : g.kind == "Outpost" ? 0.5f : 0.35f;
                    float chance = Mathf.Min(0.95f, (baseChance + 0.05f * g.kills) * s.revengeChanceScale);
                    Rolled++;
                    bool hit = Rand.Chance(chance);
                    if (TaiLog.Summary) TaiLog.Msg("revenge: " + g.faction.Name + " (" + g.kind + " " + g.placeLabel + ", " + g.kills + " killed) " + (chance * 100f).ToString("0") + "% -> " + (hit ? "they will lay an ambush" : "they let it go"));
                    if (!hit) continue;
                    pending.Add(new Pending { faction = g.faction, caravan = c, dueTick = now + Rand.Range(7500, 90000), placeLabel = g.placeLabel });
                    Scheduled++;
                }
                // the ambush, once it is due and the caravan is travelling
                foreach (var p in pending.ToList())
                {
                    if (p.caravan == null || p.caravan.Destroyed || !p.caravan.Spawned || p.faction == null || !p.faction.HostileTo(Faction.OfPlayer)) { pending.Remove(p); continue; }
                    if (now < p.dueTick) continue;
                    if (p.caravan.Tile.Valid && Find.WorldObjects.AnySettlementBaseAt(p.caravan.Tile)) continue;   // not while it stands at a settlement
                    if (!CaravanIncidentUtility.CanFireIncidentWhichWantsToGenerateMapAt(p.caravan.Tile)) continue;
                    pending.Remove(p);
                    Fire(p);
                }
            }
            catch (Exception e) { TaiLog.Caught("GameComponent_Revenge", e); }
        }

        public static Faction ForcedFaction;
        public static string ForcedPlace = "";
        // the ambush map is made in a queued long event, after TryExecute has returned: the parms object tells the letter
        private static IncidentParms revengeParms;
        public static bool IsRevenge(IncidentParms parms) => parms != null && ReferenceEquals(parms, revengeParms);

        private static void Fire(Pending p)
        {
            IncidentDef def = DefDatabase<IncidentDef>.AllDefsListForReading.FirstOrDefault(d => d.workerClass == typeof(IncidentWorker_Ambush_EnemyFaction));
            if (def == null) return;
            IncidentParms parms = StorytellerUtility.DefaultParmsNow(IncidentCategoryDefOf.ThreatBig, p.caravan);
            parms.faction = p.faction;
            parms.points *= 1.25f;
            ForcedFaction = p.faction;
            ForcedPlace = p.placeLabel;
            revengeParms = parms;
            try { if (def.Worker.TryExecute(parms)) Fired++; }
            finally { ForcedFaction = null; }
        }
    }

    /// <summary>A kill on a hostile faction's own map, by one of yours: a grudge.</summary>
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.Kill))]
    public static class Patch_RevengeNoteKill
    {
        public static void Prefix(Pawn __instance, DamageInfo? dinfo, out (Map map, Faction f) __state)
        {
            __state = (__instance?.MapHeld, __instance?.Faction);
        }

        public static void Postfix(Pawn __instance, DamageInfo? dinfo, (Map map, Faction f) __state)
        {
            try
            {
                Map map = __state.map;
                Faction f = __state.f;
                if (map == null || f == null || f.IsPlayer || !f.HostileTo(Faction.OfPlayer) || !__instance.RaceProps.Humanlike) return;
                if (map.Parent == null || map.Parent.Faction != f) return;   // their own place: settlement, outpost, camp
                Thing by = dinfo?.Instigator;
                if (by == null || by.Faction != Faction.OfPlayer) return;
                GameComponent_Revenge.Instance?.NoteKill(map, f);
            }
            catch (Exception e) { TaiLog.Caught("Patch_RevengeNoteKill", e); }
        }
    }

    /// <summary>A revenge ambush is laid by the wronged faction, not a random one.</summary>
    [HarmonyPatch(typeof(IncidentWorker_Ambush_EnemyFaction), "GeneratePawns")]
    public static class Patch_RevengeFaction
    {
        public static bool Prefix(IncidentParms parms, ref List<Pawn> __result)
        {
            Faction f = GameComponent_Revenge.ForcedFaction;
            if (f == null) return true;
            parms.faction = f;
            var gp = IncidentParmsUtility.GetDefaultPawnGroupMakerParms(PawnGroupKindDefOf.Combat, parms);
            gp.generateFightersOnly = true;
            gp.dontUseSingleUseRocketLaunchers = true;
            __result = PawnGroupMakerUtility.GeneratePawns(gp).ToList();
            return false;
        }
    }
}
