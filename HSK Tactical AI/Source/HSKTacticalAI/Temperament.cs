using System;
using System.Collections.Generic;
using RimWorld;

namespace HSKTacticalAI
{
    /// <summary>
    /// Faction temperament (playtest 2026-12-18: "Some Factions are more aggressive and less tactical. Human wave method").
    /// Which factions (playtest 2026-12-18: "usually low-tech armies and certain factions that in the lore have low
    /// intelligence"): every Neolithic humanlike faction (waveNeolithic), plus by defName (waveFactions): Feral (savages of
    /// the ruins, Dova race with poor learning), NorbalTribe (Norbal race: poor intellectual and learning genes), HoraxCult,
    /// OgreMutants. Organised armies (Medieval kingdom, Imperial Legion), pirates and Spacer factions are not.
    /// A human-wave faction (the AI Lab can force it) attacks whatever
    /// the odds, has no orderly withdrawal and fights on to heavier losses (WithdrawLoss + waveExtraLoss), never falls back
    /// to a siege, and does not wait in overwatch or keep its distance. Competence (tech level, leader) still decides the
    /// rest - how it reads fire, picks breach points and so on.
    /// </summary>
    public static class Temperament
    {
        private static string cachedList;
        private static HashSet<string> waveDefs = new HashSet<string>();

        public static bool IsWave(Faction f)
        {
            var s = TacticalAIMod.Settings;
            if (s == null || !s.waveTemperament || f?.def == null) return false;
            if (AILab.Active && AILab.Config.forceWave) return true;
            if (!ReferenceEquals(cachedList, s.waveFactions))
            {
                cachedList = s.waveFactions;
                waveDefs = new HashSet<string>((s.waveFactions ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries));
            }
            if (s.waveNeolithic && f.def.humanlikeFaction && f.def.techLevel == TechLevel.Neolithic) return true;   // low-tech armies
            return waveDefs.Contains(f.def.defName);
        }

        /// <summary>Doctrines a human wave does not use.</summary>
        public static bool WaveSkips(Doctrine d) =>
            d == Doctrine.ForceCheck || d == Doctrine.PlannedWithdrawal || d == Doctrine.KeepRange || d == Doctrine.Overwatch
            || d == Doctrine.FunnelCaution || d == Doctrine.BreachFallback;
    }
}
