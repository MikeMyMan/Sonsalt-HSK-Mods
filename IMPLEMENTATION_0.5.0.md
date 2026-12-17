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
