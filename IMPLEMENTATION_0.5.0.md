# HSK Tactical AI 0.5.0: implementation notes

Branch `tai-0.5.0`, on top of `tai-0.4.1`. One commit per item. Spec: section 4 "0.5.0" of the second review, with the
corrections of its section 1.2.

Status of the work: **compiled, not run in the game.** The 1.7 build (net10.0) and the 1.6 build (net472, same
sources, to a throw-away folder) both end with 0 warnings and 0 errors. No Lab run was possible here, so every
"should show" below is a prediction to check, not a result.

Paths are relative to `HSK Tactical AI/Source/HSKTacticalAI/`. Line numbers are those of the branch head.

Aim of the release: raids commit and fight; they withdraw when beaten, not on timers, idle clocks, head-count
artefacts or over-cautious goals. Killbox and funnel avoidance at planning and the breach planning are kept.

Every changed number is a setting, scribed with its default, with the old value in a comment
(`TacticalAIMod.cs:305` and the lines above marked "0.4.1:"). `Scribe_Values.Look` does not write a value equal to its
default, so a player who never touched a setting gets the new default; a value he set himself is kept.

## 1. Force score, assault odds, H-hour hysteresis

- `BreachPoints.cs:112` `ArmourTerm`: 1 + a/(a+k). Under Combat Extended a pawn's `ArmorRating_Sharp` is natural
  armour only (0.125 mm for every human), so 0.4.1's `1 + Clamp01(armour)` was 1.0-1.1 for everybody. `a` is now natural
  armour plus worn armour weighted by body coverage (CE: mm RHA). `forceArmourK` 6 (mm; x0.1 without CE).
- `BreachPoints.cs:141` `DefenderScore`: drafted and armed 1.0, undrafted `forceUndraftedWeight` 0.5 (was 1), unarmed
  `forceUnarmedWeight` 0.2 (was 1).
- `BreachPoints.cs:151` `TurretReady`: no mortars, power on, manned if it needs a gunner. `BreachPoints.cs:192`
  `NearApproach`: a turret further than `forceTurretNearCells` 45 from the objective and from the line raid -> objective
  counts `forceTurretFarWeight` 0.5 (was 1).
- `AssaultPlanner.cs:550` `ForceRatio(map, plan, pawns, directions, out required)` replaces the old signature.
- `assaultOdds` 3 -> 1.6. `hHourHysteresis` 0.6 (new; 1 = old behaviour) at `AssaultPlanner.cs:2217`: at H-hour the raid
  turns back only below required x `commitRatioTolerance` x 0.6.
- Deviations: the walk re-plan has no force test of its own, so "re-plan hysteresis" is the hysteresis at the second
  H-hour it leads to. `boundOdds` / `overwhelmOdds` keep their defaults (the new score already loosens them).
- Risks: the score moved for both sides at once. 1.6 is the review's number, not a measured one. Heavily armoured
  defenders now count for more than before.
- Lab: any scenario with `defenderSizing: "colony"`; `planMode` should be Walk or Breach where 0.4.1 gave Standoff,
  `outcome` no longer a withdrawal before H-hour, `raidersLostBeforeHHour` unchanged.

## 2. Standoff

- `standoffTicks` 6000 -> 15000. `standoffReassessTicks` 2500 and `standoffCommitRatio` 1.0 (both new).
- `AssaultPlanner.cs:2174`: every 2500 ticks the standing-off raid weighs the odds again; at >= 1.0 x required it calls
  `StandoffCommit` (`AssaultPlanner.cs:1358`), which runs the normal way-in planning (`PlanWayIn`,
  `AssaultPlanner.cs:422`, extracted from `Build`). If that finds no way in it restores the standoff.
- Deviation: a late siege is not started from a standoff. `approachTick` restarts the approach clocks (sync timeout,
  preparation hold).
- Risks: a raid that commits after a long standoff has used ammunition; item 7's rule then decides.
- Lab: `standoffReassessed` > 0 in any standoff run; `standoffCommits` > 0 when defenders are removed during the
  standoff (`labDownRaiderTick`-style runs do not cover that: a defender-attrition run is still to be written).

## 3. Funnel dead end

- `Funnels.cs:33` `HoldRunning`, `Funnels.cs:37` `AwaitReplan`. After `funnelHoldTicks` the hold ends for everybody:
  a walk-mode raid that avoids funnels asks the planner once for a breach round it (`plan.funnelReplanAsked`,
  `AssaultPlanner.cs:2099`), waits at most 180 ticks more, then goes in. `Plunder.cs` refuses the chase only while
  `HoldRunning`.
- Deviation: `funnelHoldTicks` stays 1200 (the review suggested 2500). The hold is bounded now, so the longer value
  only delays the assault. It is in the settings window.
- Side effect: the re-plan block now resets `approachTick` and restores `entered` and the gather point when
  `PlanBreach` falls back to Walk. That also applies to the existing loss re-plan. The funnel re-plan shares the
  once-per-raid `replanned` flag with it.
- Risks: a raid whose only way is a real killbox corridor now enters it after about 1400 ticks instead of standing
  for good. That is the intended trade (the alternative was a raid that never fights), but watch the casualty figures.
- Lab: `killbox`, `fortress`: counters `Funnels.WentIn` / `ReplanAsked` in the log; no run should end with raiders
  standing at a mouth until the raid times out.

## 4. Threat map: latent fire

- `ThreatMap.cs:16` `PlanFireAt`, `ThreatMap.cs:28` latent grid. Undrafted colonists who are not shooting, and turrets
  without power or gunner, are latent: not in `FireAt` (what a raider reacts to in the fight), still in `PlanFireAt`.
  CE turrets are now asked for power through their power comp. Switch: `latentFire` (default on).
- `PlanFireAt` is read by route pricing (`ThreatPathing.cs:42`), funnel detection, breach staging, the defended
  bearing, standoff cells, scout posts and the arrival edge, so killbox avoidance at planning is unchanged.
- Risks: a colonist drafted after the raid planned turns latent fire into fire where raiders already stand. The grid
  rebuild picks that up at its normal interval. The overlay shows active fire only.
- Lab: `colony`, `homestead` with undrafted defenders (`defenderMode`): `pinnedAtHHour` and time spent holding outside
  should drop; `planMode` unchanged against 0.4.1.

## 5. Suppression

- `Suppressive.cs:94` `VanillaFor`. `raiderSuppressionScale` 1.0 (new): for pawns not of the player's faction CE's
  own suppression and decay run untouched. Any other value: the mod's model x that value (2.5 = 0.4.1). The player's
  side keeps the mod's model x `suppressionScale` 2.5.
- Risks: asymmetric by design. Raiders' prone/hunker behaviour that keyed on the mod's higher suppression values will
  trigger less often.
- Lab: `pinnedAtHHour` down; `defenderSuppressedTicks` unchanged.

## 6. Raid goals

- `RaidGoals.cs:26`: scouting only for raids of <= `scoutMaxRaid` 6, sabotage only <= `sabotageMaxRaid` 10 (was: any
  size). `scoutShare` 0.10 -> 0.05, `sabotageShare` 0.15 -> 0.08. `goalWeakFactor` 1.5 (was x2 scout, x3 sabotage),
  `goalUnknownFactor` 1.5 (was x2; not in the spec, capped for the same reason).
- Risks: none for big raids. Small early raids still scout at about half the old rate.
- Lab: a series over seeds with `raidGoalOverride` unset: share of Scout/Sabotage `planMode` by raid size.

## 7. Ammunition withdrawal

- `Withdrawal.cs:56`. Only in the assault phase; "nearly out" is under `ammoWithdrawMagFraction` 0.5 of a magazine
  (was 1); `ammoWithdrawShare` 0.5 -> 0.75; not while a third of the standing raiders are within
  `ammoWithdrawNearObjective` 15 cells of the objective; not while winning.
- Interpretation: "winning" is `Winning` (`AssaultPlanner.cs:1948`): the defenders' down share >= the raid's loss
  share. 0 >= 0 counts, so with no casualties on either side the ammunition rule does not fire.
- Lab: long `bunker` / `fortress` runs: no `withdrawStartTick` with cause Ammo before the assault phase.

## 8. Exchange test

- `AssaultPlanner.cs:1902` `RememberDefenders`, `:1931` `DefendersDownShare`. The defenders are the violence-capable
  humanlike player pawns standing on the map at planning. Down = dead, downed, kidnapped or no longer the player's.
  Those who left the map count on neither side. `Withdrawal.cs:38` uses it in place of the head count within 40 cells.
  The count so far is saved in the raid record (`FactionMemory.cs`).
- Risks: colonists who arrive after planning are not in the list (they neither help nor hurt the test).
- Lab: `colony` with `defenderMode` retreat/sally: no "losing the exchange" withdrawal while no raider is down.

## 9. Vanilla exit triggers, satisfied hold

- `SatisfiedHold.cs:121` `VanillaExitHold`, patches at `:142` (`Trigger_HighValueThingsAround.ActivateOn`) and `:148`
  (`Trigger_KidnapVictimPresent.ActivateOn`): held while the plan is in Approach or Assault and a remembered defender
  still stands. Released when none stands, so a raid that has won may steal and kidnap. `Trigger_TicksPassed` is not
  touched. Switch: `holdVanillaExits`.
- `SatisfiedHold.cs:19` `satisfiedCreditAll`: all colony damage done while the hold runs is credited to the baseline
  (was walls and doors only).
- Risks: other mods that add their own lord transitions are not covered. If the two trigger types are missing the
  patches are skipped by Harmony's own target check; this was not seen at run time.
- Lab: `lordTransitions` should no longer list a Steal/Kidnap toil before the assault ends; `outcome` not
  `raidKidnap` while defenders stand.

## 10. Withdraw cause, raid memory

- `AssaultPlanner.cs:21` `enum WithdrawCause { None, CombatLoss, BeatenAtHHour, Ammo, PlunderSatisfied, SlavingDone,
  GoalComplete, VanillaTrigger, NoWayIn }`. Every `ExitMap` / `Convert` / `Withdrawal.Begin` call passes one;
  `LogLeaving` (`:1430`) prints it.
- `FactionMemory.cs:292`: failed = not a success and (>= 40 % lost or `plan.BeatenInCombat`). `:319` `AddFail` weight
  `memoryFailWeight` 0.6 -> 0.35. The cause is saved in the raid record.
- Deviation: `NoWayIn` (standoff ran out, no safe approach) is an extra category and not a failure.
- Lab: the log line of each run carries `[cause]`; a two-raid series (same faction) should not switch approach after
  a PlunderSatisfied or GoalComplete exit.

## 11. Looting and slaving

- `Plunder.cs:128` `MayLoot`: during Approach/Assault only when winning and at least one defender is down or none
  stands (`lootOnlyWhenWinning`); over the raid at most max(1, floor(startCount x `plunderLooterLifetimeShare` 0.15))
  looters (was: a third at any one time, no lifetime limit).
- `RaidIntel.cs:139`: slavers leave after max(1, startCount / `slavingCaptiveDivisor` 8) captives (was 1), or with at
  least one after `slavingCaptiveWaitTicks` 2500 without a new one.
- Risks: the looter and captive sets are not saved; after a load the caps start again. The plunder idle clock still
  runs (`plunderIdleWithdrawTicks`, exposed in settings).
- Lab: `village`, `homestead`: raiders leaving with loot <= 15 % of the raid; no looter exit before the first
  defender is down.

## 12. AI Lab

- `AILab.cs:23` documents the JSON fields. New: `defenderSizing` ("attackRatio" default | "colony"),
  `colonyDefenders` 8, `turrets` (-1 = 4 in colony, 0 otherwise), `turretDef`, `defenderTier` (medieval | industrial |
  spacer). Turrets go on the east side of the base with a charged battery (`AILab.cs:732`), gear by tier at `:1009`.
  `attackRatio` mode is unchanged. Results gain `defenderSizing`, `defenderTier`, `turretsPlaced`, `turretsReady`,
  `turretDef`, `standoffCommits`, `standoffReassessed`.
- Risks: this is the least certain part. Turret placement and CE turret loading are written against the decompiled
  API and wrapped in try/catch with a note in the results; check `turretsReady` == `turretsPlaced` in the first run.
  "Facing the raid" is the east side, where the Lab's raids arrive.

## 13. Settings window

- `SettingsWindow.cs:160` section "Advanced: raid commitment" (`HSKTAI_Sec_Commitment`,
  `Languages/English/Keyed/HSKTacticalAI_Settings.xml:23`): all values above plus `plunderIdleWithdrawTicks`,
  `ammoWithdraw*`, `withdraw*`, `commitRatioTolerance`, `boundOdds`, `hHourHysteresis`, `raiderSuppressionScale`,
  `standoffTicks`, `funnelHoldTicks`, scout/sabotage shares. `assaultOdds`, `standoffTicks` and the two shares moved
  here from their old sections.
- Checked by script: no duplicate rows, every row has a label, a setting field and a section key; the XML parses.
  The window itself was not opened (Lab scenario `settingsui` does that).

## 14. Version

- 0.5.0 in `TacticalAIMod.Version`, `About/About.xml`, both csproj. CHANGELOG entry 1.11.0. README: a "strength
  check" bullet (there was none; the "3:1" in the README is the open-ground rush, `overwhelmOdds`, unchanged).

## Checks

- 1.7 build after every commit and at the head: 0 warnings, 0 errors.
- 1.6 build at the head: 0 warnings, 0 errors.
- Not done: any run in the game or the Lab. Suggested first runs: `killbox`, `fortress`, `colony`, `homestead`, each
  with `defenderSizing: "colony"` and with the 0.4.1 `attackRatio: 3`, same seeds as the 0.4.1 baseline, comparing
  `planMode`, `outcome`, `withdrawStartTick`, the withdraw cause in the log and raider casualties.
