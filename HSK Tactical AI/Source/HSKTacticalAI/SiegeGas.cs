using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace HSKTacticalAI
{
    /// <summary>
    /// HSK Chemical Warfare's 81 mm shells in enemy sieges (playtest 2026-12-19). That mod keeps them out of the game's own
    /// siege supply (spawnAsSiegeAmmo false), so no siege ever had any.
    ///
    /// Some sieges are gas sieges - wasters and other tox factions mostly (siegeGasChanceTox), others seldom
    /// (siegeGasChance), Industrial and up. One gas per siege: barbsmoke, slumbercloud, dreadspore, rarely deathbreath.
    /// They start with a few shells, and a third of each later shell drop is gas instead of HE (never extra shells). Which
    /// round is fired at what is MortarAmmo's choice: gas at people only, and not where their own stand. A letter warns.
    /// Not used: shells that destroy loot, protect, or only hit mechs, insects or plants.
    /// </summary>
    public static class SiegeGas
    {
        public static int GasSieges, ShellsSent;
        public static string LastWhy = "";
        private static readonly (string def, float weight, float toxWeight)[] Shells =
        {
            ("PGP_Shell_TearGas", 3f, 1.5f), ("PGP_Shell_SleepGas", 1.5f, 1f), ("PGP_Shell_FearGas", 2f, 1.5f), ("PGP_Shell_ToxicGas", 0.3f, 1.5f),
        };

        private static bool ToxFaction(Faction f) =>
            new[] { "Waster", "Tox", "Chem" }.Any(n => f.def.defName.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0);

        /// <summary>This siege's gas shell for one of its guns, or null. Rolled from the lord's id: the same after a load.</summary>
        public static ThingDef ShellFor(Lord lord, IEnumerable<ThingDef> gunDefs)
        {
            var s = TacticalAIMod.Settings;
            Faction f = lord?.faction;
            if (s == null || !s.enabled || !s.siegeGasShells || !s.mortarAmmoChoice || f == null || f.def.techLevel < TechLevel.Industrial) return null;
            bool tox = ToxFaction(f);
            var usable = new HashSet<ThingDef>(gunDefs.Where(g => g != null).SelectMany(g => Launchers.GunDefAmmoLinks(g)).Where(l => l.ammo != null && MortarAmmo.KindOf(l.proj) == MortarAmmo.Kind.Gas).Select(l => l.ammo));
            var can = Shells.Select(x => (def: DefDatabase<ThingDef>.GetNamedSilentFail(x.def), w: tox ? x.toxWeight : x.weight)).Where(x => x.def != null && usable.Contains(x.def)).ToList();
            if (can.Count == 0) return null;
            Rand.PushState(Gen.HashCombineInt(lord.loadID, 60719));
            try
            {
                if (!Rand.Chance(tox ? s.siegeGasChanceTox : s.siegeGasChance)) return null;
                return can.RandomElementByWeight(x => x.w).def;
            }
            finally { Rand.PopState(); }
        }

        private static readonly MethodInfo drop = AccessTools.Method(typeof(LordToil_Siege), "DropSupplies");
        internal static bool sending;

        internal static void Send(LordToil_Siege toil, ThingDef shell, int count)
        {
            if (shell == null || count <= 0 || drop == null) return;
            sending = true;
            try { drop.Invoke(toil, new object[] { shell, count }); ShellsSent += count; }
            finally { sending = false; }
        }
    }

    /// <summary>The camp is laid out: a gas siege gets its first shells, and the player a warning.</summary>
    [HarmonyPatch(typeof(LordToil_Siege), nameof(LordToil_Siege.Init))]
    public static class Patch_SiegeGasStart
    {
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(LordToil_Siege __instance)
        {
            try
            {
                var data = __instance.data as LordToilData_Siege;
                var guns = data?.blueprints?.Select(b => (b.def.entityDefToBuild as ThingDef)?.building?.turretGunDef).Where(g => g != null).ToList();
                if (guns.NullOrEmpty()) return;
                ThingDef shell = SiegeGas.ShellFor(__instance.lord, guns);
                if (shell == null) return;
                SiegeGas.GasSieges++;
                SiegeGas.Send(__instance, shell, 4);
                SiegeGas.LastWhy = __instance.lord.faction.def.defName + ": " + shell.defName;
                if (TaiLog.Summary) TaiLog.Msg("gas siege: " + SiegeGas.LastWhy);
                Find.LetterStack.ReceiveLetter("HSKTAI_GasSiegeLabel".Translate(), "HSKTAI_GasSiegeText".Translate(__instance.lord.faction.NameColored, shell.label), LetterDefOf.ThreatSmall,
                    new TargetInfo(data.siegeCenter, __instance.Map), __instance.lord.faction);
            }
            catch (Exception e) { TaiLog.Caught("SiegeGas (start)", e); }
        }
    }

    /// <summary>A later drop of HE for a gas siege: a third of it comes as gas.</summary>
    [HarmonyPatch(typeof(LordToil_Siege), "DropSupplies")]
    public static class Patch_SiegeGasSupply
    {
        [HarmonyPriority(Priority.High)]   // before Patch_SiegeShellMix
        public static void Prefix(LordToil_Siege __instance, ThingDef thingDef, ref int count)
        {
            if (SiegeGas.sending || thingDef == null || count < 3 || __instance?.lord == null) return;
            try
            {
                var guns = __instance.lord.ownedBuildings.Select(b => b.def.building?.turretGunDef).Where(g => g != null).ToList();
                if (guns.Count == 0 || !guns.SelectMany(g => Launchers.GunDefAmmoLinks(g)).Any(l => l.ammo == thingDef && MortarAmmo.KindOf(l.proj) != MortarAmmo.Kind.Gas)) return;
                ThingDef shell = SiegeGas.ShellFor(__instance.lord, guns);
                if (shell == null) return;
                int n = count / 3;
                SiegeGas.Send(__instance, shell, n);
                count -= n;
            }
            catch (Exception e) { TaiLog.Caught("SiegeGas (supply)", e); }
        }
    }
}
