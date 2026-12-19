using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace HSKTacticalAI
{
    /// <summary>
    /// What a checkpoint or a roadblock asks for (playtest 2026-12-19: "depends on various factors, like the size of the group,
    /// the level of hostility, the wealth of the base ... and of course, the attackers themselves").
    /// A sum: what the caravan carries, its people and animals, what the colony at home is worth, and a share for each of
    /// them. Times: how hostile they are, the people of theirs you killed, how strong they are against the caravan, what they
    /// are (outlaws ask more; tribes less, a rich modern faction more). The best talker brings it down.
    /// </summary>
    public static class TollRule
    {
        public struct Facts
        {
            public float goods, wealth, strength;   // strength: theirs against the caravan's, 1 = even
            public int people, animals, theirs, goodwill, kills, social;
            public bool outlaws;
            public TechLevel tech;
        }

        private static readonly SimpleCurve Wealth = new SimpleCurve { new CurvePoint(0f, 0f), new CurvePoint(50000f, 60f), new CurvePoint(200000f, 200f), new CurvePoint(500000f, 400f), new CurvePoint(1000000f, 650f), new CurvePoint(3000000f, 1200f) };
        private static readonly SimpleCurve Strength = new SimpleCurve { new CurvePoint(0.4f, 0.7f), new CurvePoint(1f, 1f), new CurvePoint(2f, 1.25f), new CurvePoint(4f, 1.5f) };

        public static float ColonyShare(float wealth) => Wealth.Evaluate(wealth);
        public static float Grudge(int kills) => 1f + Mathf.Min(0.3f, kills * 0.03f);
        public static float Talk(int social) => 1f - Mathf.Min(0.3f, social * 0.015f);
        public static float Tech(TechLevel t) => t <= TechLevel.Neolithic ? 0.7f : t == TechLevel.Medieval ? 0.85f : t == TechLevel.Industrial ? 1f : t == TechLevel.Spacer ? 1.15f : 1.3f;

        public static int Price(Facts x)
        {
            float sum = x.goods * 0.12f + x.people * 25f + x.animals * 10f + ColonyShare(x.wealth) + x.theirs * 12f;
            float f = Mathf.Lerp(0.9f, 1.2f, -x.goodwill / 100f) * Grudge(x.kills) * Strength.Evaluate(x.strength) * (x.outlaws ? 1.2f : 1f) * Tech(x.tech) * Talk(x.social);
            return Mathf.Max(20, Mathf.RoundToInt(Mathf.Clamp(sum * f, 80f, 4000f) * (TacticalAIMod.Settings?.checkpointToll ?? 1f) / 10f) * 10);
        }

        public static float ColonyWealth() => Find.Maps.Where(m => m.IsPlayerHome).Sum(m => m.wealthWatcher.WealthTotal);

        public static Facts Read(Map map, Faction f)
        {
            var ours = Checkpoint.Ours(map);
            var theirs = map.mapPawns.SpawnedPawnsInFaction(f).Where(p => !p.Downed).ToList();
            float a = theirs.Sum(p => ForceEstimate.PawnScore(p)), b = ours.Where(p => p.IsFreeColonist && !p.Downed).Sum(p => ForceEstimate.PawnScore(p));
            return new Facts
            {
                goods = ours.Where(p => p.inventory != null).SelectMany(p => p.inventory.innerContainer).Where(t => !(t is Pawn)).Sum(t => t.MarketValue * t.stackCount),
                people = ours.Count(p => p.RaceProps.Humanlike), animals = ours.Count(p => p.RaceProps.Animal), theirs = theirs.Count(p => p.RaceProps.Humanlike),
                wealth = ColonyWealth(), strength = theirs.Count == 0 ? 1f : a / Mathf.Max(0.1f, b), goodwill = f.PlayerGoodwill,
                kills = GameComponent_Revenge.Instance?.grudges.Where(g => g.faction == f).Sum(g => g.kills) ?? 0,
                social = ours.Where(p => p.IsFreeColonist && !p.Downed).Select(p => p.skills?.GetSkill(SkillDefOf.Social)?.Level ?? 0).DefaultIfEmpty(0).Max(),
                outlaws = f.def.permanentEnemy, tech = f.def.techLevel
            };
        }

        /// <summary>What moved the price most, for the window; empty when nothing stands out.</summary>
        public static string Why(Facts x)
        {
            var l = new List<string>();
            if (ColonyShare(x.wealth) >= 100f) l.Add("HSKTAI_TollWhyWealth".Translate());
            if (x.goods >= 1500f) l.Add("HSKTAI_TollWhyGoods".Translate());
            if (x.kills >= 3) l.Add("HSKTAI_TollWhyKills".Translate(x.kills));
            if (x.strength >= 1.75f) l.Add("HSKTAI_TollWhyStrong".Translate());
            if (x.strength <= 0.7f) l.Add("HSKTAI_TollWhyWeak".Translate());
            if (x.social >= 6) l.Add("HSKTAI_TollWhyTalk".Translate());
            return l.Count == 0 ? "" : "\n\n" + string.Join("\n", l.Select(s => "- " + s));
        }

        public static string Line(Facts x) => "goods " + x.goods.ToString("0") + ", people " + x.people + ", animals " + x.animals + ", colony " + x.wealth.ToString("0") + ", theirs " + x.theirs + " strength " + x.strength.ToString("0.0") + ", goodwill " + x.goodwill + ", killed " + x.kills + ", " + x.tech + (x.outlaws ? " outlaws" : "") + ", social " + x.social + " = " + Price(x);
    }
}