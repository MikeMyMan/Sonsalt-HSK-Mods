using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace HSKTacticalAI
{
    /// <summary>How a breach point's wall comes down.</summary>
    public enum BreachMethod { None, Charge, Launcher, Tool, Fire, Tunnel, Grenade, Bash }

    /// <summary>
    /// One breach point of a breach plan: the wall layer to open, where its group stacks, the covered route there, and
    /// the specialists who open it. A plan has 1-3 of these on different sides, opened at the same time.
    /// </summary>
    public class BreachPoint
    {
        public int index;
        public int replacements;                      // new teams drafted after the team went down (TryReplaceTeam)
        public readonly List<Building> walls = new List<Building>();
        public float hp;
        public IntVec3 entry = IntVec3.Invalid;       // first wall cell: the way in once it's open
        public IntVec3 staging = IntVec3.Invalid;     // stack point beside the breach
        public IntVec3 plantSide = IntVec3.Invalid;   // route cell in front of the wall (raid's side)
        public readonly List<IntVec3> route = new List<IntVec3>();   // covered route to the stack point (waypoints)
        public readonly HashSet<Pawn> team = new HashSet<Pawn>();     // specialists assigned here
        public readonly HashSet<Pawn> reachedStaging = new HashSet<Pawn>();
        public Pawn planter;                          // one charge planter / fire starter at a time
        public BreachMethod method = BreachMethod.None;
        public bool flammable;
        public bool rock;                             // the layer is natural rock: dig a tunnel
        public bool door;                             // the breach point is a player door (cheap: grenades, Bomb x2 vs doors)
        public readonly List<IntVec3> line = new List<IntVec3>();   // cells in walking order (4-connected) through the layer
        public readonly List<IntVec3> line2 = new List<IntVec3>();  // tunnel: second lane beside the first (2-wide exit, 2 faces)
        public readonly List<Building> walls2 = new List<Building>();
        public readonly Dictionary<Pawn, int> laneOf = new Dictionary<Pawn, int>();
        public float etaTicks;                        // tunnel: estimated digging time
        public bool blasting;                          // tunnel with mining charges (Industrial+) instead of picks
        public bool abandoned, smoked;
        public int noMeansSince = -1;                 // first tick the team looked out of means (reloading, a sidearm swap): only a lasting lack counts
        public int fragsNeeded, fragsThrown;           // grenade door breach: frags planned (HP / fragDoorDamage) and frags thrown so far
        public float bearing;                         // from the objective, degrees
        public float cost;
        public float score;

        public Building CurrentWall()
        {
            foreach (var b in walls) if (b != null && !b.Destroyed && b.Spawned) return b;
            return null;
        }

        public bool WallsGone => CurrentWall() == null;

        public bool TeamAlive => team.Any(p => p.Spawned && !p.Dead && !p.Downed);

        public string Describe() =>
            "#" + index + " " + method + (flammable ? "(wood)" : "") + (rock ? "(rock " + walls.Count + " cells, eta " + etaTicks.ToString("0") + ")" : "") + " " + Mathf.RoundToInt(bearing) + "deg hp=" + hp.ToString("0") +
            " team=" + team.Count + " stack=" + staging + (abandoned ? " ABANDONED" : WallsGone ? " open" : "");
    }

    /// <summary>
    /// Force ratio. A rough, mod-agnostic fighting value per pawn - weapon (by market value), skill, armour, health -
    /// and per turret.
    /// 0.5.0: the defenders' side counts who can actually fight the raid (it used to be every colonist and every powered
    /// turret on the map, which a raid met at 3:1 only with 45-55 raiders against an ordinary HSK colony):
    /// - colonists with a weapon: drafted in full, undrafted x forceUndraftedWeight (0.5 - not 0, or undrafting at the
    ///   raid's arrival would be an exploit); without a weapon x forceUnarmedWeight (0.2);
    /// - turrets only when they can fire: powered (or needing no power) and, if they need a gunner, manned; a turret more
    ///   than forceTurretNearCells (45) from both the objective and the raid's way to it counts x forceTurretFarWeight (0.5);
    /// - armour no longer saturates (see ArmourTerm).
    /// </summary>
    public static class ForceEstimate
    {
        private static bool ceChecked, ceLoaded;

        /// <summary>Combat Extended rates armour in mm of steel (its AverageSharpArmor stat exists), vanilla in shares of 1.</summary>
        private static bool CELoaded
        {
            get
            {
                if (!ceChecked) { ceChecked = true; ceLoaded = DefDatabase<StatDef>.GetNamedSilentFail("AverageSharpArmor") != null; }
                return ceLoaded;
            }
        }

        /// <summary>
        /// Worn sharp armour weighted by the body it covers, plus the body's own. This is the sum CE's AverageSharpArmor stat
        /// makes (StatWorker_ArmorCoverage: apparel ArmorRating_Sharp x HumanBodyCoverage); done here so it also works
        /// without CE. A pawn's own StatDefOf.ArmorRating_Sharp is only its natural armour - under CE 0.125 mm for a human
        /// (RaceAutoPatcher), several mm for mechanoids - never what it wears.
        /// </summary>
        public static float SharpArmour(Pawn p)
        {
            float a = Mathf.Max(0f, p.GetStatValue(StatDefOf.ArmorRating_Sharp));
            var worn = p.apparel?.WornApparel;
            if (worn != null)
                for (int i = 0; i < worn.Count; i++)
                {
                    Apparel ap = worn[i];
                    if (ap?.def?.apparel == null) continue;
                    a += Mathf.Max(0f, ap.GetStatValue(StatDefOf.ArmorRating_Sharp)) * ap.def.apparel.HumanBodyCoverage;
                }
            return a;
        }

        /// <summary>
        /// 1 + a / (a + k), from 1 (naked) towards 2 (0.4.1: 1 + Clamp01(natural armour), which was 1.0-1.1 for every human
        /// whatever he wore). k = forceArmourK (6) under CE, where the coverage-weighted sum is in mm: tribal wear ~0.3 ->
        /// 1.05, flak vest and pants ~4 -> 1.40, full plate / marine armour ~14 -> 1.70. Without CE the ratings are shares
        /// (a flak vest 1.0 over 40 % of the body), so k is a tenth of it: 0.6.
        /// </summary>
        public static float ArmourTerm(Pawn p)
        {
            float k = Mathf.Max(0.01f, TacticalAIMod.Settings.forceArmourK * (CELoaded ? 1f : 0.1f));
            float a = SharpArmour(p);
            return 1f + a / (a + k);
        }

        public static float PawnScore(Pawn p)
        {
            if (p == null || p.Dead || p.Downed || !p.Spawned) return 0f;
            if (p.RaceProps.Humanlike && p.WorkTagIsDisabled(WorkTags.Violent)) return 0f;
            float w;
            ThingWithComps eq = p.equipment?.Primary;
            bool ranged = eq != null && eq.def.IsRangedWeapon;
            if (!p.RaceProps.Humanlike)
                w = Mathf.Sqrt(Mathf.Max(10f, (p.kindDef?.combatPower ?? 50f) * 4f));   // animals, mechs
            else if (eq != null)
                w = Mathf.Sqrt(Mathf.Max(10f, eq.MarketValue)) * (ranged ? 1f : 0.6f);
            else
                w = 3f;
            float skill = 1f;
            if (p.skills != null && p.RaceProps.Humanlike)
                skill = 0.5f + (p.skills.GetSkill(ranged ? SkillDefOf.Shooting : SkillDefOf.Melee)?.Level ?? 5) / 20f;
            float armor = ArmourTerm(p);
            float health = p.health?.summaryHealth?.SummaryHealthPercent ?? 1f;
            return w * skill * armor * health;
        }

        /// <summary>
        /// A colonist as a defender: drafted and armed in full, armed but not drafted and unarmed at a share. `alertGrace`:
        /// the raid has only just been planned (forceUndraftedGraceTicks), so an armed colonist who is not drafted yet counts
        /// in full - the player has not had time to draft (AI Lab k050, defenders at work: at 0.5 the raids planned at 4.6:1
        /// and 1.9:1 instead of about 2 and 1.45, walked in and lost 60 % with no defender down).
        /// </summary>
        public static float DefenderScore(Pawn p, bool alertGrace = false)
        {
            float score = PawnScore(p);
            if (score <= 0f || !p.RaceProps.Humanlike) return score;   // colony mechs and attack animals: as they are
            var s = TacticalAIMod.Settings;
            if (p.equipment?.Primary == null) return score * s.forceUnarmedWeight;
            return p.Drafted || alertGrace ? score : score * s.forceUndraftedWeight;
        }

        /// <summary>Can this turret fire now? Not a mortar, powered if it needs power, manned if it needs a gunner.</summary>
        public static bool TurretReady(Building_Turret t)
        {
            if (t == null || t.Destroyed || !t.Spawned) return false;
            if (t.def.building != null && t.def.building.IsMortar) return false;
            var power = t.TryGetComp<CompPowerTrader>();
            if (power != null && !power.PowerOn) return false;
            var man = t.TryGetComp<CompMannable>();
            if (man != null && !man.MannedNow) return false;
            return true;
        }

        public static float TurretScore(Building_Turret t)
        {
            if (!TurretReady(t)) return 0f;
            var s = TacticalAIMod.Settings;
            // 0.5.0 (Lab castle: raids attacked four sandbagged mini-turrets at 1.3-1.6 and lost 16-20): turrets weigh more,
            // and more again in cover - sandbags, walls, embrasures next to them (cover 0-1: three such cells or more = 1)
            float score = Mathf.Sqrt(Mathf.Max(10f, t.MarketValue)) * 1.2f * Mathf.Max(0f, s.forceTurretWeight);
            if (s.forceTurretCoverBonus > 0f && t.Spawned)
            {
                int n = 0;
                foreach (IntVec3 c in GenAdj.CellsAdjacent8Way(t))
                {
                    if (!c.InBounds(t.Map)) continue;
                    Building b = c.GetEdifice(t.Map);
                    if (b != null && b != t && b.def.fillPercent >= 0.4f) n++;
                }
                score *= 1f + s.forceTurretCoverBonus * Mathf.Clamp01(n / 3f);
            }
            return score;
        }

        public static float Attackers(IEnumerable<Pawn> pawns) => pawns.Sum(PawnScore);

        /// <summary>The player's fighters on the map, every turret in full (no objective known).</summary>
        public static float Defenders(Map map) => Defenders(map, IntVec3.Invalid, IntVec3.Invalid);

        /// <summary>
        /// The player's fighters on the map, as seen by a raid coming from `from` for `objective`: colonists, colony mechs and
        /// animals that fight, turrets that can fire - those far from the objective and from the way to it at a share.
        /// </summary>
        public static float Defenders(Map map, IntVec3 objective, IntVec3 from, bool alertGrace = false)
        {
            var s = TacticalAIMod.Settings;
            float sum = 0f;
            foreach (Pawn p in map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer))
            {
                if (p.IsPrisoner || p.IsSlave && !p.IsColonist) continue;
                if (!p.RaceProps.Humanlike && !p.RaceProps.IsMechanoid && p.training?.HasLearned(TrainableDefOf.Release) != true) continue;
                sum += DefenderScore(p, alertGrace);
            }
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
            {
                if (!(b is Building_Turret t)) continue;
                float score = TurretScore(t);
                if (score <= 0f) continue;
                if (objective.IsValid && !NearApproach(t.Position, objective, from, s.forceTurretNearCells)) score *= s.forceTurretFarWeight;
                sum += score;
            }
            return sum;
        }

        /// <summary>Within `cells` of the objective, or of the straight line from the raid to it.</summary>
        private static bool NearApproach(IntVec3 c, IntVec3 objective, IntVec3 from, float cells)
        {
            if (c.DistanceTo(objective) <= cells) return true;
            if (!from.IsValid) return false;
            float ax = from.x, az = from.z, bx = objective.x, bz = objective.z;
            float dx = bx - ax, dz = bz - az, len2 = dx * dx + dz * dz;
            if (len2 < 1f) return false;
            float t = Mathf.Clamp01(((c.x - ax) * dx + (c.z - az) * dz) / len2);
            float px = ax + t * dx - c.x, pz = az + t * dz - c.z;
            return px * px + pz * pz <= cells * cells;
        }
    }
}
