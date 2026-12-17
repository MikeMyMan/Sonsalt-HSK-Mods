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

---

# Targets of opportunity / pressing on (added on top of the above)

Requirement (the author): "we should always allow for targets of opportunity. If the raid goes very well and there's
little to no resistance, the raiders should try to press on."

Status: **compiled, not run in the game.** 1.7 build (net10.0) and 1.6 build (net472, throw-away folder): 0 warnings,
0 errors, after the last source commit. Every "should show" is a prediction. Line numbers in this part are those of
the branch head; the line numbers in sections 1-14 above are those of commit `fde88a3` and have moved in
`AssaultPlanner.cs`, `Plunder.cs`, `RaidGoals.cs`, `RaidIntel.cs`, `FactionMemory.cs`, `AILab.cs`,
`SettingsWindow.cs` and `TacticalAIMod.cs`.

What was already there and is built on, not duplicated: `AssaultPlanner.Winning` and the remembered defenders
(`DefenderLosses`) are the gate and condition (a); `StandoffCommit` is the escalation (its second half is now shared);
`Plunder.TryPlunder` / `KillJob` / `WreckJob` / `Exposed`, `Funnels.FunnelTo` / `HoldRunning`, the vanilla Kidnap job
and `TrashUtility.TrashJob` are the jobs; the plunder idle clock's `NoteFight` hook feeds "last fired on".
`SatisfiedHold.satWinning` and `overwhelmOdds` (the open-ground rush) are narrower tests of their own and were left
alone. No new Harmony patch, no new duty, no new job giver class.

## 15. Momentum: one assessment per plan

- `Momentum.cs:83` `Tick`, called from the planner tick (`AssaultPlanner.cs:2119`) for every plan in Approach or
  Assault, before the reasons to leave. Every `pressOnCheckTicks` 250 it calls `Assess` (`Momentum.cs:109`).
- Gate: `AssaultPlanner.Winning(lord, plan)` (the defenders' share down >= the raid's own). Then one of:
  - (a) down share of the remembered defenders >= `pressOnDefendersDown` 0.5, or none of those still standing holds a
    weapon (`NoArmedDefender`, `:157`) and no member was hit within the last check interval (turrets count);
  - (b) no member hit or suppressed for `pressOnQuietTicks` 1500 since a third of the raid stood within
    `pressOnBaseCells` 25 of the objective or had gone in (`AtBase`, `:146`). For Standoff / Scout / Sabotage, which keep
    away by design: for that long since the plan was made;
  - (c) force ratio now >= `pressOnForceFactor` 1.5 x required (`ForceRatio` x `Competence.OddsFactor`), own losses
    <= half of `withdrawLossFraction`. Only in the Assault phase, or for Standoff / Scout / Sabotage left alone for
    `pressOnQuietTicks`.
- "Hit or suppressed": `plan.lastTakenFireTick`, set in `Plunder.NoteFight` (`Plunder.cs:257`) when the victim is a
  member and the instigator is not of his faction. That hook already runs for damage and for CE near misses.
- Hysteresis: thresholds x0.8 while momentum is on; lost after the conditions failed for `pressOnLoseTicks` 750, at
  once when `Winning` turns false. At most `pressOnMaxTicks` 20000 per raid (`plan.pressOnTicks`, saved).
- Plan fields at `AssaultPlanner.cs:171`. Master switch `pressOn` (default on), `TacticalAIMod.cs:330`.
- Deviation: (c) is not asked during the approach of a Walk / Breach raid. A raid at 2.4:1 would otherwise "press on"
  from its first tick, before it met anybody, and the looting rule of item 11 would be lifted for every strong raid.
- Risks: (b) cannot tell "the defenders are gone" from "the defenders hold their fire behind a wall"; the fire test of
  item 17 and the combat-loss withdrawal are what protect the raid then. `lastTakenFireTick` is not saved: after a load
  the quiet clock starts from the plan's creation tick, so (b) can fire early once.
- Lab: `momentumGained`, `momentumLost`, `pressOnTicks`, `pressOnWhy`, `pressOnLostWhy`. Scenario: `colony` /
  `village` / `homestead` with `"defenderCollapseTick": 1500` (item 20): expect `momentumGained` >= 1 shortly after
  the collapse with `pressOnWhy` "defenders N of M down".

## 16. No going home while momentum is high

- Plunder idle clock: `Plunder.cs:242` -> `Momentum.HoldsIdleExit` (`Momentum.cs:69`), only while a colonist still
  stands (with nobody left and nothing to take there is nothing to press on to).
- Vanilla "satisfied": `SatisfiedHold.cs:59`, also after the hold has released once.
- Ammunition rule: `Withdrawal.cs:72`.
- Standoff clock: `AssaultPlanner.cs:2225` -> `HoldsStandoff` (`Momentum.cs:73`), unless the planner has already
  answered "no way in" (`plan.escalateNoWay`).
- Slaving: `RaidIntel.cs:148`: the number of captives wanted x `pressOnCaptiveFactor` 2, and no "settle for what we
  have".
- Scout / sabotage errand done: `RaidGoals.cs:173`, `:191`: the raid tries to become an assault first (item 17).
- Not touched: the combat-loss withdrawal, the H-hour strength check, scouts who were seen or lost a man, saboteurs
  whose defence turned out, the punitive raid's own rule, vanilla `Trigger_TicksPassed`.
- Deviations: a scouting or sabotage raid whose errand is done and which cannot escalate (too weak, or no way in)
  leaves as before; staying would only mean standing there. The looters' lifetime cap (15 %) is kept and also covers
  the raiders who carry a captive off, so the main body stays; only "loot when winning" is lifted (`Plunder.cs:137`).
- Risks: a raid that would have left satisfied now stays up to 20000 ticks longer; that is the feature, but watch
  colony damage in long runs. Once nobody stands, vanilla's steal / kidnap triggers are free as before (item 9) and
  usually end the raid.
- Lab: `pressOnHeldExits` (planner ticks in which a raid would have left and did not) > 0; no `withdrawStartTick`
  while `pressOnTicks` grows; compare `outcome` with `"settings": {"pressOn": "false"}`.

## 17. Escalation

- `AssaultPlanner.cs:1397` `CommitToAssault`: the second half of `StandoffCommit`, now for Standoff, Scout and
  Sabotage. It runs `PlanWayIn`, so killbox avoidance and the breach planning are the normal ones; if no way in is
  found the raid is restored as it was. For scouts and saboteurs `plan.goal` becomes Assault (a load plans it as one).
- `Momentum.cs:205` `TryEscalate`: momentum high and force >= required x `pressOnEscalateRatio` 1.0 (commands that do
  not weigh odds just go). Called every planner tick (`AssaultPlanner.cs:2137`); a try that found no way in waits
  `standoffReassessTicks` before the next.
- Sieges: `Momentum.cs:239` `TickSieges` (`AssaultPlanner.cs:2101`). `Convert` notes the siege lord
  (`AssaultPlanner.cs:1488`). When condition (a) holds and the besiegers have the odds, the siege lord gets the
  vanilla memo "NoArtillery", which is the siege's own transition into its assault; the existing hook then plans that
  assault. Once per siege. If the lord has no such transition (a modded siege graph), nothing happens and nothing is
  logged.
- Deviations: scouts and saboteurs get no breach kit or grenades handed out when they escalate; they attack with what
  they carry, and `PlanWayIn` decides whether that is enough. Sieges use (a) only: a siege chosen because the only way
  in is a killbox would otherwise be sent straight back at it by its own strength.
- Risks: an unharmed scouting party that is strong enough now attacks after 1500 ticks instead of watching for 2500
  and leaving. With 0.5.0's "scouting is for raids of 6 or fewer" that is rare against a real colony. The siege memo
  was not seen at run time.
- Lab: `escalations` >= 1 and `planMode` Walk or Breach with `"settings": {"raidGoalOverride": "scout"}` (or
  `"sabotage"`) and a weak defence (`"defenders": 1, "attackRatio": 0`, or `defenderCollapseTick`); a Standoff raid
  with `defenderCollapseTick` should show `standoffCommits` or `escalations`; `siegeAssaults` for sieges.

## 18. Targets of opportunity in the assault

- `Plunder.cs:324` (the plunder node of the assault duty). A raider with no shot and nobody near to chase, while
  momentum is high:
  1. `MomentumTargets.cs:25` `PeopleJob`: a downed colonist is carried off (`CaptureJob`, `:55`: vanilla Kidnap job,
     people of factions of people, not punitive, counted against the looters' cap; slavers keep their own node);
     colonists who are unarmed, not drafted or fleeing are attacked (`Soft`, `:41`, through `Plunder.KillJob` with a
     filter, `Plunder.cs:85`); livestock is killed.
  2. Defenders holed up: one he can reach is chased at any distance (the node returns null, the duty's own fight,
     grenade, advance and nearest-hostile nodes take him there); one he cannot reach: `DoorJob` (`:92`) breaks the
     nearest reachable door of that room (`TrashUtility.TrashJob`, at most three raiders per door).
  3. / 4. `Plunder.TryPlunder` in the order kill, wreck / burn, loot (`Plunder.cs:212`).
- Fire: every target passes `Plunder.Exposed` (threat map `FireAt` above `safeFire`, active fire only). `HotWay`
  (`:77`) refuses the long chase when the way runs through a funnel that is held or whose mouth or inside is under
  active fire; the raider then goes for buildings instead.
- Deviations: downed colonists are finished off only by punitive raids; everybody else puts people down and leaves
  them (`killIncappedTarget` off). "Reachable rooms" for the unreachable case means doors only; walls are not opened
  in the assault phase (the breach planner does that before H-hour).
- Risks: `HotWay` only stops the extra chase that pressing on adds. A raider with nothing else to do still reaches
  the duty's last nodes as before 0.5.0's funnel change intended. Carrying a colonist off is new for plunder raids
  and will be felt by players; it is capped at 15 % of the raid, at least one. Door breaking is melee on a door under
  no fire; a defender behind it who opens fire makes the cell exposed at the next threat map cycle.
- Lab: `opportunityJobs`, `captureJobs`, `doorJobs`, `pressOnChases`, `pressOnHotWays`. `colony` or `homestead` with
  `defenderCollapseTick` for captures and door jobs; `killbox` with a collapse: `pressOnHotWays` > 0 and no rise in
  raider casualties against `pressOn` off.

## 19. Raid memory

- `FactionMemory.cs:297`: success also when the raid pressed on, momentum was not ended by the defence coming back
  (`pressOnBroken`), it was not beaten in combat and lost under 40 %. `memoryOutcome` names the pressed-on ticks.
- Saved in the raid record (`pressOnTicks`, `pressOnBroken`, `FactionMemory.cs:109`), restored at
  `AssaultPlanner.cs:276`.
- Risk: a faction relaxes its escalation (-0.3) after such a raid, as after any success.
- Lab: `memoryOutcome` starts with "success" and ends with "pressed on N ticks" in the collapse runs.

## 20. Logging, settings, Lab, texts

- Log, in every game: "[HSK Tactical AI] raid <faction> presses on: <reason> (...)" when momentum is gained
  (`Momentum.cs:169`) and when a raid escalates (`:205`, `:239`); "... stops pressing on: <reason>" when it is lost
  (`:185`).
- Settings: `pressOn`, `pressOnDefendersDown`, `pressOnQuietTicks`, `pressOnBaseCells`, `pressOnForceFactor`,
  `pressOnEscalateRatio`, `pressOnCheckTicks`, `pressOnLoseTicks`, `pressOnMaxTicks`, `pressOnCaptiveFactor`,
  `pressOnReach` (`TacticalAIMod.cs:330`, scribed at `:565`), rows at `SettingsWindow.cs:200` in "Advanced: raid
  commitment", keyed labels and tooltips at `HSKTacticalAI_Settings.xml:250`.
- AI Lab (`AILab.cs:42` header, `:95` fields, `:1519` code): `defenderCollapseTick` (-1 = never) downs all defenders
  but `defenderCollapseKeep` (1), nearest the raid first, that many ticks into the raid. The run goes on for 60 s
  after the last defender is down while the raid presses on. Results: the metrics named above and
  `defendersCollapsed`.
- CHANGELOG 1.11.0: paragraph "Targets of opportunity". README: one bullet.
- Not done: any run. First runs to make: `colony` and `homestead` with `defenderCollapseTick` 1500, each with
  `pressOn` on and off, same seeds; then `killbox` with the collapse, and a scout override against one defender.

---

# Support logging / reading a player's log (added on top of the above)

Requirement (the author): when a player sends his `Player.log`, it must be possible to reconstruct what every raid did
and why.

Status: **compiled, not run in the game.** 1.7 build (net10.0) and 1.6 build (net472, throw-away folder): 0 warnings,
0 errors. The line formats below are read off the code; no line was seen in a real `Player.log`. Things that can only
be confirmed in the game are listed under "Not verified" at the end.

## 21. The logger

- `TaiLog.cs` (new) is the only place that writes to the log. No other file calls `Verse.Log` with the mod's prefix
  any more (the AI Lab's seven lines go through `TaiLog.Lab` / `TaiLog.Error` with unchanged text).
- Every line starts with `[HSK Tactical AI]`. A line about one raid continues with
  `[raid #<lord id> <faction name, 28 characters at most>] t=<game tick> (<date at the map>, <hour>h)`.
  The date is the game's own `GenDate.DateFullStringWithHourAt`, e.g. `9th of Jugust, 5503, 16h`.
- Setting `logLevel` (`TacticalAIMod.cs`, scribed, default 1), chosen in the settings window in the row under the
  title ("Log detail (Player.log)"):
  - 0 **Off**: warnings and errors only, plus one "loaded" line.
  - 1 **Summary** (default): the start-up block and the raid lifecycle lines of section 23. A raid gets at most 13
    such lines plus its `withdraws:` and `raid ends:` lines; what goes beyond is dropped after one note
    ("further events of this raid are not written at log level Summary"). Nothing is written per tick or per pawn.
  - 2 **Detailed**: every change of a plan (`plan (<phase>, <reason>): <Describe()>`), standoff re-assessments,
    field fights, planned-withdrawal routes, scout / sabotage exits, siege gun and caravan lines, breach planner
    decisions. These were the `Prefs.DevMode` lines up to now. **Dev mode alone no longer prints them**: the level does.
  - 3 **Debug**: also one line per raider whose duty changed (`debug duty:`) and per job a planned raider starts
    (`debug job:`, when the job's kind changes or every 250 ticks). At most 40 Debug lines per 60 ticks; the number
    dropped is reported. The job lines come from a postfix on `Pawn_JobTracker.StartJob` that is applied only while
    the level is Debug (`DebugJobHook`) and removed when it is lowered. RimWorld stops logging after 1000 messages;
    at Debug the logger resets that counter every 400 of its lines.
- An AI Lab run is at least Detailed (`TaiLog.ApplyLevel`). The Lab's JSON and its own log lines are unchanged.
- Cost: callers test `TaiLog.Summary` / `Detailed` / `Debug` (a field read) before they build a string. The one
  exception is the `raid ends:` line, built once per raid at any level so the support report has it. The only patch
  that is always on is a prefix on `Transition.Execute`, which runs when a lord transition fires, not per tick.
  `ForceRatio` stores its two scores on the plan (two float writes).

## 22. Start-up block

Written once when the mod is loaded and again when a game is loaded or a new game starts (`TaiLog.Startup`), as one
log message of seven lines:

```
[HSK Tactical AI] === start-up: game loaded ===
[HSK Tactical AI] mod: HSK Tactical AI 0.5.0, assembly 0.5.0.0 (0.5.0+72d1338301524a39497044ab04f4b638f3cc1c2d), built 2026-12-17 13:41 UTC
[HSK Tactical AI] game: RimWorld 1.7.4633 rev1021; Combat Extended: 1.7.2.1 [CETeam.CombatExtended]; CE bindings: 49/49 resolved
[HSK Tactical AI] Harmony: 61 patch classes applied; skipped 2 (target type or method not found: its optional mod is not loaded, or the mod renamed it): RunAndGunCompat.Patch_X, Patch_Y; failed 0
[HSK Tactical AI] state: log level Summary; AI Lab inactive; dev mode off; planned raids on the table 0
[HSK Tactical AI] load order: Tactical AI is #311 of 318; related mods: Hardcore SK core [skyarkhangel.HSK] #4 (before), Combat Extended [CETeam.CombatExtended 1.7.2.1] #9 (before), Enemy Self Preservation [Mlie.EnemySelfPreservation] #290 (before); mods marked incompatible: none
[HSK Tactical AI] settings changed from default: 2: assaultOdds=2 (default 1.6), pressOn=off (default on)
```

(The numbers and patch names in this sample are made up; the wording is the code's.)

- Version: `TacticalAIMod.Version`, the assembly version, the informational version (the SDK appends the git commit
  when the DLL is built inside the repo) and the build date. The build date is an `AssemblyMetadata("BuildDate")`
  item added to both csproj files; a DLL built before this change shows `built ?`.
- Combat Extended's version is the `modVersion` of its `About.xml`; the bindings result is the self-test of 0.4.1
  (`CEBindings.SelfTest`), now stored in `TaiLog.CEBindingsResult`. Missing names are still a warning of their own.
- Patches: applied count; skipped ones by name (their `Prepare()` said no); failed ones by name with the exception
  type and message. A failed patch is also still a warning when it happens.
- Related mods: looked up by fragments of package id or name (`TaiLog.Related`): Combat Extended, Hardcore SK core,
  Enemy Self Preservation, Smarter Raid AI / pogo.ai, Raid Extension, Run and Gun, Yayo's Combat, CAI 5000, Raid
  Tactics. Each with its position in the load order and "before" / "after" Tactical AI. "mods marked incompatible"
  checks the `incompatibleWith` list of the mod's own `About.xml` against the running mods.
- Settings: every public bool / int / float / string field of `TacticalAISettings` that differs from a fresh
  instance, as `name=value (default x)`. A new setting needs no entry anywhere.

## 23. Raid lifecycle lines (Summary)

| Line | Written at | Carries |
|---|---|---|
| `raid arrives:` | `AssaultPlanner.Create`, when the raid is first planned (up to 600 ticks after it appears, for drop pods) | strategy, arrival mode and points of the raid incident (kept per faction by the existing `ResolveRaidStrategy` postfix, used if under 5000 ticks old; a raid made without an incident shows `?`), combat power, pawn count, tech level, lord job, goal / intent, competence in % and band (dull < 35 %, middling < 70 %, sharp), leader |
| `raid resumed after a load:` | same place, for a plan made again from a saved record | raiders standing, losses before the load, first planning tick, goal, intent |
| `plan made:` | `AssaultPlanner.GetOrCreate`, after `Build` (and `Resume`) | mode, crossing, force `attackers/defenders = ratio vs required`, defenders (colonists who can fight, drafted, turrets ready of all), breach points or axes, operation, objective, `why:` the planner's notes (`plan.capability`, 400 characters), `goal:` the goal roll |
| `H-hour:` | where the phase becomes Assault | reason, mode, crossing, force, losses, defenders down, ticks since arrival |
| `leader lost:` | `Competence.CheckCommand` | who, successor, competence before and after |
| re-plans and conversions | `TaiLog.Change`: `re-plan after losses / at a funnel: new entrance ...`, `funnel hold over, no way round it: going in`, `breach re-plan #n of 3 ...`, `the raid becomes a siege: ...`, `handed back to vanilla duties: ...`, `standoff ends, the raid attacks: force ...` | the planner's last note as the reason, mode, phase, force, losses |
| `presses on (momentum gained):`, `stops pressing on (momentum lost...):`, `presses on (escalation #n): ...` | `Momentum.cs` (the lines of section 20, now through the logger) | reason, mode, phase, losses, ticks pressed on |
| `vanilla transition: <toil> -> <toil>, trigger <types>` | prefix on `Transition.Execute`, for a lord that has a plan or is the siege a plan became; not for the mod's own "NoArtillery" memo | the trigger types of the transition that fired; with more than one, "(one of these)" - which of them fired is not known at that point |
| `withdraws: <reason> [<cause>]` | `AssaultPlanner.LogLeaving` (every exit: planned withdrawal, exit lord, vanilla trigger) | `WithdrawCause`, mode, phase the raid left from, losses x/y, defenders down x/y, force, ticks since arrival and since H-hour |
| `raid ends: <outcome> [<cause>]` | `RemoveFinishedPlans`: lord gone or empty and no member standing on the map; also `map gone` and `plan dropped (planner or mod switched off)` | outcome, duration, H-hour, raiders dead / downed / captured / fled (with loot) / captives taken, defenders killed / downed, colony damage (`map.damageWatcher.DamageTakenEver` since planning), pressing on, and `memory:` the raid memory's own outcome string and the faction's last lesson |

Outcome words, first match wins: `wiped` (nobody got away and nobody stands), `beaten` (cause CombatLoss or
BeatenAtHHour), `pressed on` (momentum, not ended by the defence), `left satisfied` (PlunderSatisfied, SlavingDone,
GoalComplete), `withdrew` (any other cause), `siege over`, `ended`.

### One raid at Summary level (sample)

Made-up numbers and names; the wording and field order are the code's.

```
[HSK Tactical AI] [raid #37 Brigade of the Rusted Hand] t=1482060 (9th of Jugust, 5503, 16h) raid arrives: strategy ImmediateAttack, arrival EdgeWalkIn, points 2840 (combat power 2710), 22 raiders, tech Industrial, lord job LordJob_AssaultColony, goal Assault/Plunder, competence 62% (middling), leader Vasquez
[HSK Tactical AI] [raid #37 Brigade of the Rusted Hand] t=1482060 (9th of Jugust, 5503, 16h) plan made: mode Breach, force 31.4/17.9 = 1.75 vs required 1.33, defenders 9 (colonists who can fight 9, drafted 2, turrets 4 ready of 5), breaches 2, objective (131, 0, 118), why: funnel cells 7, walk 18840 vs new entrance 9120; charges 6, launchers 1, tools 3, brought charges; candidates 5 (too close 2, no method 0) -> breach x2
[HSK Tactical AI] [raid #37 Brigade of the Rusted Hand] t=1485180 (9th of Jugust, 5503, 17h) H-hour: breaches open (2/2), 60% pinned after 240 ticks (Breach, force 29.8/17.9 = 1.66 vs required 1.33, losses 1/22, defenders down 0/9, 3120 ticks since arrival)
[HSK Tactical AI] [raid #37 Brigade of the Rusted Hand] t=1486020 (9th of Jugust, 5503, 18h) leader lost: Vasquez down, Okoro takes over, competence 62% -> 38% (middling)
[HSK Tactical AI] [raid #37 Brigade of the Rusted Hand] t=1489500 (9th of Jugust, 5503, 19h) presses on (momentum gained): defenders 5 of 9 down (Breach, Assault, losses 4/22, defenders down 5/9, pressed on 0 ticks so far)
[HSK Tactical AI] [raid #37 Brigade of the Rusted Hand] t=1508900 (10th of Jugust, 5503, 3h) vanilla transition: LordToil_AssaultColony -> LordToil_ExitMap, trigger Trigger_TicksPassed (lord job LordJob_AssaultColony, plan Breach, Assault)
[HSK Tactical AI] [raid #37 Brigade of the Rusted Hand] t=1508940 (10th of Jugust, 5503, 3h) withdraws: vanilla trigger -> LordToil_ExitMap [VanillaTrigger] (Breach, Assault, losses 6/22, defenders down 6/9, force 29.8/17.9 = 1.66 vs required 1.33, 26880 ticks since arrival, 23760 since H-hour)
[HSK Tactical AI] [raid #37 Brigade of the Rusted Hand] t=1510380 (10th of Jugust, 5503, 4h) raid ends: pressed on [VanillaTrigger], Breach, lasted 28320 ticks (11.3 h), H-hour at +3120; raiders 22: dead 4, downed 2, captured 0, fled 16 (3 with loot), captives taken 1; defenders 9: killed 2, downed 3; colony damage 14250; pressed on 19400 ticks, escalations 0; memory: success, Breach, left: VanillaTrigger, lost 6/22, escaped 16, defenders down 67%, pressed on 19400 ticks | raid 3 (success, Breach, left: VanillaTrigger, lost 6/22, escaped 16, defenders down 67%, pressed on 19400 ticks)
```

## 24. Errors

- `TaiLog.Caught(site, exception, lord)`: one line per site and raid (per site alone where no raid is known), with
  the exception's type, message and first stack frame:
  `[HSK Tactical AI] [raid #37 ...] t=... exception in Launchers.ConsumeRound (CE magazine): NullReferenceException: ... at CombatExtended.CompAmmoUser... [logged once per raid; the mod carried on]`.
  It never throws. The "seen" set is cleared on a new game or a load.
- Every `catch` outside the AI Lab now calls it: the 28 that were bare (`catch { }`, `catch { return ...; }`; mostly reflection
  into Combat Extended and gas-grid reads) as warnings, the 17 that used `Log.ErrorOnce` / `WarningOnce` as errors or warnings as
  before. Each kept its fallback. Difference to before: the `ErrorOnce` sites were once per session, they are now once
  per game load (and per raid where the raid is known).
- The duty hook's failure line (0.4.1) keeps its full stack trace and is still once per raid.
- Not changed: the 18 `catch` blocks in `AILab.cs` and `LabJson.cs` (brief: Lab logging untouched).

## 25. Dev action and support report

- Dev mode, debug actions menu, category "HSK Tactical AI": **Dump raid state to log** (`TaiLog.DumpRaidState`).
  For every planned raid on the current map: one state line (mode, phase, lord job and toil, clocks, cause, force,
  losses, competence, momentum, gather / objective / exit), `plan.Describe()`, and one line per member with state,
  role, axis or breach point, duty and focus, current job, weapon and position. Between
  `=== raid state dump begin` and `=== raid state dump end`.
- Settings window, top right: **Write support report** (`TaiLog.SupportReport`). Writes, at any log level, between
  `=== HSK Tactical AI support report begin ===` and `=== HSK Tactical AI support report end ===`: the start-up block,
  the raids running now (state line, `Describe()`, their Summary lines so far) and the last 20 finished raids of the
  session with all their Summary lines. The same text goes to the clipboard. The finished raids are kept as text
  only; they survive a load within the session but not a restart of the game (the log file of that session has them).
- With the log level Off during a raid, its story in the report is the `raid ends:` line alone.

## 26. Reading a player's log

1. Ask for `Player.log` after the player pressed "Write support report" (RimWorld 1.7 on Windows:
   `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log`; the file is
   overwritten when the game starts again, so it has to be copied before the next start).
2. `grep "HSK Tactical AI"` gives everything of the mod. Start with the last `=== start-up` block: version and build,
   Combat Extended version and bindings, failed or skipped patches, incompatible mods, changed settings. Most "the AI
   does nothing" reports are answered there (mod switched off, `assaultPlanner=off`, a failed patch, CAI 5000 present).
3. Warnings and errors: `grep "HSK Tactical AI" | grep -i "exception in\|disabled\|not found\|failed"`.
   `exception in the assault planner (duty hook)` means that raid ran on vanilla duties.
4. One raid: find its tag in a `raid arrives:` line, then `grep "\[raid #37 "`. Read in order: `plan made` (which
   mode and why, the odds), `H-hour` (why it went, or its absence: the raid never attacked), changes of plan,
   `withdraws` (cause and numbers), `raid ends` (what it cost both sides, what the faction remembers).
5. A raid without `raid arrives:` was never planned: not hostile to the player, not on a home map, the planner off,
   or a lord job the hook does not cover (the hook is on `LordToil_AssaultColony` and `..._AssaultColonyBreaching`).
6. "The raid just left": the `withdraws:` line names the cause. `[VanillaTrigger]` with a `vanilla transition:` line
   just above it is the game's own timer or exit condition, not the planner.
7. If Summary is not enough, ask the player to set "Log detail" to Detailed for the next raid; for one misbehaving
   raider, Debug for a few minutes, or the dev action "Dump raid state to log".

## Not verified (needs the game)

- The start-up block at mod load: the mod list and versions are read in the mod's constructor; that the list is
  complete at that point was not seen. The block written at game load does not depend on it.
- The two new hooks were checked against the metadata of the 1.7 `Assembly-CSharp.dll` and the 1.6 reference
  assembly (`Transition.Execute(lord)`, public `triggers` and `target`; `Pawn_JobTracker.StartJob(newJob, ..,
  jobGiver, ..)`, field `pawn`), not in a running game. Should the first fail, it shows as failed in the start-up
  block; should the second fail, setting Debug logs one exception line and the job lines stay off.
- The debug action's appearance in the menu, the settings row's layout and the clipboard copy.
- The 13-line budget against real raids: a raid with many re-plans or momentum swings will hit the cap.

---

# Second half (2026-12-17 evening): tested in the AI Lab, fixes and new behaviour

Branch `feature/tai-0.5.0` (worktree `D:\HSK-Build\release\wt-tai-050`). Unlike sections 1-26, everything below was
run in the AI Lab. Reports: `D:\HSK-Build\ailab\t050_comparison.md`, `base_archetypes.md`,
`verification_and_plan_draft.md` and `plan_tai_0.6.md` (sections 3-7 and the final one).

## 27. Fixes found in the Lab

| Commit | Fix | Evidence |
|---|---|---|
| `8102cec` | Spearhead pick and memory armour use `ForceEstimate.SharpArmour` | Human `ArmorRating_Sharp` is 0 in the merged defs |
| `a8e9418` | Standoff cells need a route out of fire; Standoff follows waypoints | c050 -> c051: 20 -> 4 of 55 raiders lost |
| `58c2cef` | Momentum (b) for a Standoff only when it could escalate | c050: 5/5 false gains -> 0/5 |
| `e27a383` | `forceUndraftedGraceTicks` 2500: undrafted armed colonists count in full right after planning | colony, colonists at work: planned at 4.59 instead of ~2.5, 7/11 lost -> 2.93, 1/11 lost |
| `8fc0dd3` | `handBackGuard`: no vanilla breaching hand-back while losing | castle s3: 16/30 -> withdrew at 30 % |
| `90da232` | Momentum (b) for Walk/Breach only in the Assault phase | 8 of 18 gains came with no defender down |
| `cf3864c` | Gas = a projectile that spawns a gas releaser (HSK Chemical Warfare); gas raids hand out its grenades; no gas at turrets | the mod's gas weapons were taken for smoke |

## 28. Anti-turret (`AntiTurret.cs`, `Outworks.cs`)

**Which turrets.** Threats are player turrets that can fire and lie within their range + 4 of the plan's cells: stack
points, breach routes, axes and waypoints (`Outworks.PlanCells`).

**During the approach:**

- **Explosive weapons** (not gas, not overhead) shoot them. Only a round that harms health counts, judged by
  `Launchers.CurrentProjectile`.
- **Frags:** one covered throw order per 300 ticks.
- **Crew guns** are given `OrderAttack`.
- **Breach launchers:** `antiTurretBreacherShots`, default **0**. In A/B ab050 the breach came too late with them.
- **Power:** up to 2 cutters follow the line from the turret's `connectParent`, breadth-first over the net's
  transmitter cells, to a battery or generator. They break the reachable piece that is out of fire.

**The wait.** The go signal / H-hour waits at most `antiTurretHoldTicks` (2000), and only while this work is under
way (`Outworks.Holding`).

**Outworks first** (rifles on outside turrets) is off (`outworksFirst` false): o050 showed rifle rounds hit the
sandbags.

**Results:**

- Round 1 (explosives, cuts): castle seeds 1-2 lost 11/25 and 3/23, against 17/25 and 11/23 before. Not a clean A/B.
- Round 2 (frags, crew guns, breach launchers): no clear gain over 3 seeds. Frags and crew guns never triggered.
- The A/B with identical raids (`raidRecord`) is in `plan_tai_0.6.md`.

## 29. Strength check: turrets

`TurretScore` is multiplied by `forceTurretWeight` (1.5), then by 1 + `forceTurretCoverBonus` (0.5) x cover.
Cover = number of the eight neighbouring cells with fillPercent >= 0.4, divided by 3, capped at 1.

Reason: in every mini-turret castle run the four turrets downed 16-20 raiders and no defender fell, while the raids
had attacked at 1.3-1.6.

## 30. Roles (`Roles.cs`, `Medics.cs`, `AssaultPlanner.AssignDuties`)

- **Assault role for close guns:** `CE_AI_AssaultWeapon` / `ShortShots` / range <= 20 means Assault (SMG, machine
  pistol, shotgun), and Assault is out of overwatch (`IsRangedFighter`).
- **Medics:** one per `medicsPer` (8). They also work in the withdraw duty (`medicsInWithdrawal`).
- **Leader:** gets the Support duty in approach and assault (`leaderStaysBack`).

## 31. Danger map (`ThreatMap.NoteDeath`, `ThreatCustomizer`)

`FactionMemory.RecordCasualty` marks the spot where a raider goes down. Route pricing adds `deathRouteCost` (600),
fading over 3 cells and `deathMemoryTicks` (1800).

## 32. Hopeless raid (`Periphery.cs`)

`plan.hopeless` = Standoff with force < `hopelessRatio` (0.5) x required. It is set at planning and at each standoff
reassessment.

- Up to half the raid plunders with `Plunder.TryPlunder` around the objective (70 cells; every target passes
  `Exposed`).
- The standoff ends after `hopelessStandoffTicks` (6000).

## 33. Settings window

Section "Advanced: turrets, power and roles", 19 rows. A script checked field, scribe, label and tooltip for each
row.

## 34. AI Lab

All of these are JSON fields; see the header of AILab.cs.

| Field | What it does |
|---|---|
| `scenario: castle` | castle scenario |
| `defenderStart: work`, `alertDelayTicks` | colonists start at work, drafted after a delay |
| `raidEdge` | the raid's entry edge |
| `power: room` (default) | power room with conduits |
| `generator: solar / wind / solarwind` | real generators |
| `batteryTopUp` | battery refill stand-in (off when a generator is set) |
| `turretDef` | a list or a preset: early / industrial / spacer / fallout |
| `raidRecord` | record and replay raiders and colonists: traits, skills, kit, CE magazine |

**New result fields:** turretStates, outworks*, powerCut*, explosiveTurretJobs, turretGrenadeOrders,
turretCrewOrders, turretBreacherShots, generators, generatorOutputW, gasKit, gasHeld, periphery*, hopeless.

**Not replayed by `raidRecord`:** health (old injuries, implants).

**Untouched:** HSK's fueled power plants need SK's fuel container and an operating temperature; the Lab does not set
them up.
