using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// The right shell for the target (playtest 2026-12-18: "it fires toxic shells for mortar - choose right ammunition for
    /// right target"). CE's siege supply picks shells at random from the mortar's ammo set (TurretGunUtility.TryFindRandomShellDef;
    /// Waster pirates are allowed tox), and the mortar then fires whatever lies in the camp at whatever it aims at - tox gas
    /// at a stone wall or a turret does nothing.
    ///
    /// 1. When a raiders' overhead gun (mortar, howitzer) picks its target, its selected ammo is set to the round that
    ///    suits the target, among the rounds of its ammo set that lie within 20 cells of it or are carried by its faction's
    ///    pawns there: an EMP-stunnable turret -> EMP (else HE); a flammable building -> incendiary (else HE); any other
    ///    building -> HE; a mechanoid -> EMP (else HE); a flesh pawn -> tox gas if there is some (Waster doctrine), else HE.
    ///    Never smoke, gas or firefoam at buildings. With no suitable round in reach, CE's own choice stands. The round
    ///    already in the tube is fired first (one shell).
    /// 2. Siege supply: a drop of a shell that cannot break anything (gas, smoke, EMP, firefoam) becomes half that shell,
    ///    half the HE round of the same gun - no extra shells, but the siege can always breach.
    /// </summary>
    public static class MortarAmmo
    {
        public static int Picks, Kept, MixedDrops;
        public static string LastPick = "";

        public enum Kind { None, HE, Incendiary, EMP, Gas, Smoke }

        public static Kind KindOf(ThingDef proj)
        {
            if (proj?.projectile == null) return Kind.None;
            if (Launchers.IsEmpRound(proj)) return Kind.EMP;
            if (Launchers.IsSmokeRound(proj)) return Kind.Smoke;
            if (Launchers.IsGasProjectile(proj)) return Kind.Gas;
            string d = proj.projectile.damageDef?.defName ?? "";
            bool fire = d.Contains("Flame") || d.Contains("Fire") || d.Contains("Burn") || d.Contains("Incend") || d.Contains("Napalm")
                        || proj.defName.Contains("Incendiary") || proj.defName.Contains("Napalm");
            if (fire && proj.projectile.damageDef.harmsHealth) return Kind.Incendiary;
            if (Launchers.BreachRound(proj)) return Kind.HE;
            return Kind.None;
        }

        /// <summary>The kinds wanted for this target, best first.</summary>
        private static IEnumerable<Kind> Wanted(LocalTargetInfo t)
        {
            Thing th = t.Thing;
            if (th is Building_Turret bt)
            {
                var stun = bt.TryGetComp<CompStunnable>();
                if (stun != null && stun.CanBeStunnedByDamage(DamageDefOf.EMP) && !stun.StunHandler.Stunned) yield return Kind.EMP;
                yield return Kind.HE;
                yield break;
            }
            if (th is Building b)
            {
                if (b.GetStatValue(StatDefOf.Flammability) >= 0.5f) yield return Kind.Incendiary;
                yield return Kind.HE;
                yield return Kind.Incendiary;
                yield break;
            }
            if (th is Pawn p)
            {
                if (p.RaceProps.IsMechanoid) { yield return Kind.EMP; yield return Kind.HE; yield break; }
                yield return Kind.Gas;
                yield return Kind.HE;
                yield return Kind.Incendiary;
                yield break;
            }
            yield return Kind.HE;
        }

        /// <summary>Set the gun's selected ammo for its target (see the class comment). Returns the kind chosen or None.</summary>
        public static Kind Choose(Building_Turret gun, LocalTargetInfo target)
        {
            var s = TacticalAIMod.Settings;
            if (s == null || !s.mortarAmmoChoice || !target.IsValid || gun?.Map == null) return Kind.None;
            var links = Launchers.GunAmmoLinks(gun);
            if (links.Count == 0) return Kind.None;
            Map map = gun.Map;
            // what is at hand: on the ground near the gun, or in the faction's pawns' packs near it
            var have = new HashSet<ThingDef>();
            foreach (var l in links)
            {
                if (l.ammo == null) continue;
                foreach (Thing a in map.listerThings.ThingsOfDef(l.ammo))
                    if (a.Spawned && a.Position.DistanceToSquared(gun.Position) <= 400) { have.Add(l.ammo); break; }
            }
            foreach (Pawn p in map.mapPawns.SpawnedPawnsInFaction(gun.Faction))
            {
                if (p.inventory?.innerContainer == null || p.Position.DistanceToSquared(gun.Position) > 900) continue;
                foreach (Thing a in p.inventory.innerContainer) if (links.Any(l => l.ammo == a.def)) have.Add(a.def);
            }
            // gas drifts: none where the gun's own people stand
            bool ownNear = map.mapPawns.SpawnedPawnsInFaction(gun.Faction).Any(p => !p.Dead && p.Position.DistanceTo(target.Cell) <= 14f);
            foreach (Kind k in Wanted(target))
            {
                if (k == Kind.Gas && ownNear) continue;
                var link = links.FirstOrDefault(l => l.ammo != null && have.Contains(l.ammo) && KindOf(l.proj) == k);
                if (link.ammo == null) continue;
                if (Launchers.SelectedAmmo(gun) == link.ammo) { Kept++; return k; }
                Launchers.SetSelectedAmmo(gun, link.ammo);
                Picks++;
                LastPick = k + " (" + link.ammo.defName + ") at " + (target.Thing?.LabelShort ?? target.Cell.ToString());
                if (TaiLog.Detailed) TaiLog.Detail("mortar " + gun.LabelShort + ": " + LastPick);
                return k;
            }
            return Kind.None;
        }
    }

    /// <summary>After a raiders' CE overhead gun found its target: pick the round for it (MortarAmmo).</summary>
    [HarmonyPatch]
    public static class Patch_MortarAmmoChoice
    {
        public static bool Prepare() => AccessTools.TypeByName("CombatExtended.Building_TurretGunCE") != null;
        public static System.Reflection.MethodBase TargetMethod() => AccessTools.Method(AccessTools.TypeByName("CombatExtended.Building_TurretGunCE"), "TryFindNewTarget");

        [HarmonyPriority(Priority.Low)]   // after Patch_SiegeGunStructureTarget may have set the target
        public static void Postfix(Building_Turret __instance, LocalTargetInfo __result)
        {
            try
            {
                if (!__result.IsValid || __instance?.Faction == null || __instance.Map == null || !__instance.Faction.HostileTo(Faction.OfPlayer)) return;
                Verb v = __instance.AttackVerb;
                if (v == null || !(v.ProjectileFliesOverhead() || v.GetType().Name.Contains("Mortar"))) return;
                MortarAmmo.Choose(__instance, __result);
            }
            catch (Exception e) { TaiLog.Caught("MortarAmmo (choosing the shell)", e); }
        }
    }

    /// <summary>Siege supply: a drop of shells that cannot break anything comes half as HE (MortarAmmo, point 2).</summary>
    [HarmonyPatch(typeof(LordToil_Siege), "DropSupplies")]
    public static class Patch_SiegeShellMix
    {
        private static bool inside;

        public static void Prefix(LordToil_Siege __instance, ref ThingDef thingDef, ref int count)
        {
            var s = TacticalAIMod.Settings;
            if (inside || SiegeGas.sending || s == null || !s.mortarAmmoChoice || thingDef == null || count < 2 || __instance?.lord == null) return;
            ThingDef dropped = thingDef;
            try
            {
                // the shells of a siege gun of this lord: find the gun whose ammo set holds this round
                foreach (Thing b in __instance.lord.ownedBuildings)
                {
                    ThingDef gunDef = b.def.building?.turretGunDef;
                    if (gunDef == null) continue;
                    var links = Launchers.GunDefAmmoLinks(gunDef);
                    var me = links.FirstOrDefault(l => l.ammo == dropped);
                    if (me.ammo == null) continue;
                    var kind = MortarAmmo.KindOf(me.proj);
                    if (kind == MortarAmmo.Kind.HE || kind == MortarAmmo.Kind.Incendiary) return;
                    var he = links.FirstOrDefault(l => l.ammo != null && MortarAmmo.KindOf(l.proj) == MortarAmmo.Kind.HE);
                    if (he.ammo == null) return;
                    int half = count / 2;
                    inside = true;
                    try { AccessTools.Method(typeof(LordToil_Siege), "DropSupplies").Invoke(__instance, new object[] { he.ammo, half }); }
                    finally { inside = false; SiegeCaravan.Begin(__instance); }   // the inner drop ends the caravan context: the rest of this drop goes by caravan too (pre-industrial sieges)
                    count -= half;
                    MortarAmmo.MixedDrops++;
                    if (TaiLog.Summary) TaiLog.Msg("siege supply: " + half + " of " + (count + half) + " " + thingDef.defName + " sent as " + he.ammo.defName + " (a siege must be able to breach)");
                    return;
                }
            }
            catch (Exception e) { TaiLog.Caught("MortarAmmo (siege supply mix)", e); }
        }
    }
}
