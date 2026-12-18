using System;
using System.Collections.Generic;
using RimWorld;

namespace HSKTacticalAI
{
    /// <summary>
    /// Faction temperament (Martin 2026-12-18: "Some Factions are more aggressive and less tactical. Human wave method").
    /// A human-wave faction (settings list waveFactions, by FactionDef defName; the AI Lab can force it) attacks whatever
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
            return waveDefs.Contains(f.def.defName);
        }

        /// <summary>Doctrines a human wave does not use.</summary>
        public static bool WaveSkips(Doctrine d) =>
            d == Doctrine.ForceCheck || d == Doctrine.PlannedWithdrawal || d == Doctrine.KeepRange || d == Doctrine.Overwatch
            || d == Doctrine.FunnelCaution || d == Doctrine.BreachFallback;
    }
}
