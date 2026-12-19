# HSK Tactical AI 0.4.1: implementation notes

Branch `tai-0.4.1`, on top of `base` (published 0.4.0). Bug fixes only: no default value of a setting changed
(`assaultOdds`, force score weights, goal weights and all timers are as in 0.4.0).

Paths are relative to `HSK Tactical AI/Source/HSKTacticalAI/`. Line numbers are those of the branch head.

Status of the work: **compiled, not run in the game.** The 1.7 build (net10.0) and the 1.6 build (net472, same
sources) both finish with 0 errors and 0 warnings. Nothing below was tested in a running RimWorld; section 4 lists
what the in-game test should look at.

## 1. What changed, per item

### 1. Static per-game state cleared on new game and load
- `FactionMemory.cs:146` `GameComponent_RaidMemory.ResetStaticState()`: clears `AssaultPlanner.Plans`, `creating`,
  `podWaitSince`, `LastPlan`, `siegeSince`, `rebuildMaps`, the hook's `failedLords`; the breach job giver's
  `lastLauncherOrder` and `firingPos`; `BreachKit.equippedLords/meansChecked/gearOf`;
  `Grenades.equippedLords/shieldKitted/lastThrow`; `GasRaid.kitted`; `RaidIntel.pending/scaled/byLord/noDefendersSince`;
  `Operations.chosen/split`; `FactionMemory.adapted`; `Contact.seen`; `CornerFire.postsOf/postOf/hotCache`;
  `BreachWaves.went`; `CoverCarry.carrierOf`; the CSW job giver's `coverOf`; `Evasion.incoming`;
  `FireDoctrine.burstCap/pending`; `Funnels.cache`; `IndirectFire.nextLob/impacts`; `Launchers.lastOrder/swapped`;
  the medic's `smoked`; `Plunder.targets`; `Posture.lastSuppressed/prone`; the support job giver's `supportPosCache`;
  `LoadoutFix.done`; `SiegeCaravan.pending`; `SiegeGuards.posts/threatOf/spotterOf/lastMortarTarget`; the siege gun
  patch's `logged/last`; the suppression patch's `armourCache`; the advance job giver's `routes`; and
  `Adaptive.Reset()` (`Perf.cs:62`).
- Called from the component's constructor (`FactionMemory.cs:133`, before any map is loaded) and from `FinalizeInit`
  (`:138`), which the game calls for a new game and for a load, before `StartedNewGame` / `LoadedGame`.
- `Competence.ResetForNewGame` (`Competence.cs:374`) now also clears `lordCompetence` and has a caller.
- To reach the fields from one place, 47 `private static readonly` collections became `internal static readonly`
  (one word each, no other change), and two private nested classes (`Plunder.Targets`, `Contact.Seen`) became
  internal. Lab counters (`public static int ...`) are not reset.

### 2. Raids planned again after a load (N1), with a saved record
- `FactionMemory.cs:203` `LoadedGame()` calls `AssaultPlanner.RebuildAfterLoad()` (`AssaultPlanner.cs:320`), which
  marks the player home maps. The planner tick (`:1868`) then calls `RebuildAfterLoad(map)` (`:327`): for every
  hostile lord in `LordToil_AssaultColony` or `LordToil_AssaultColonyBreaching` without a plan it calls
  `UpdateAllDuties()` once, which plans the raid through the existing hook. This waits until the map's threat map
  has completed a cycle, at most 600 ticks; until then `GetOrCreate` returns null for that map (`:209`).
- Saved data: `RaidRecord` (`FactionMemory.cs:104`), one per lord id, written in `ExposeData` on saving from the
  live plans (`RecordRaids`, `:207`). Fields, all ints plus one bool: `createdTick`, `startCount`, `lost`, `goal`,
  `intent`, `hHourTick`, `standoffTick`, `withdrawTick`, `handedBack`.
- A plan made while a record exists (`AssaultPlanner.cs:237`): keeps `createdTick` and `startCount`; carries the
  losses so far (`lostBefore`); takes goal and intent from the record instead of rolling; skips
  `CheckForceRatioAtPlanning` (`:424`) and `Operations.Plan` (`:420`); marks the once-per-raid hand-outs as done.
  `Resume` (`:279`) then puts it back where it was: withdrawing, standing off on its old clock, in its walk assault
  with its old H-hour, or handed back to vanilla.

**Deviation from the brief:** the brief asked for a Scribe dictionary of ints holding `createdTick` and `startCount`.
I used one dictionary of small records instead, and added seven fields. Reason: with only the two values, "don't
re-roll the goal" has nothing to restore the goal from, a withdrawing raid would attack again after a load, a
standing-off raid would storm the base (the force check is skipped), and a raid in its assault would walk back to
its start positions. If you prefer the two plain dictionaries, the extra fields can be dropped at the cost of those
four behaviours.

### 3. Finished plans removed (N9)
- `AssaultPlanner.cs:1842` `RemoveFinishedPlans(map)`, called each planner tick (`:1874`): a plan goes when its lord
  is gone or has no pawns **and** no member still stands on the map; `FactionMemory.TryFinish` is called first. The
  second condition is there because a raid converted to an exit lord keeps walking off the map, and the raid memory
  counts who got away only then. A plan whose map no longer exists goes at once.

### 4. Plunder idle rule
- `Plunder.cs:306`: the job giver's idle branch sets `plan.plunderIdleSeenTick` and returns null. The withdrawal
  code and the `Wait_Combat` job are gone from the job giver.
- `Plunder.cs:199` `IdleWithdraw`, called from the planner tick in the Assault phase (`AssaultPlanner.cs:1908`):
  withdraws only when the last plunder job, shot (`lastShotTick`) or harm (`lastHarmTick`) of any member is older
  than `plunderIdleWithdrawTicks` (default unchanged, 1800) and some raider reported "nothing to take" within the
  last 600 ticks.
- `Plunder.cs:215` `NoteFight` sets `lastHarmTick`. Called from the existing
  `Pawn_HealthTracker.PostApplyDamage` postfix (`FactionMemory.cs:605`: a member hit, or a member hitting a pawn)
  and from the existing CE suppression prefix (`Suppressive.cs:97`: a near miss on a member). No new Harmony patch.
- Limit: damage a raider does to a **building** with a melee weapon is not seen (the damage hook for buildings has
  no instigator). Shots at turrets count through `lastShotTick`, turret hits and near misses through `NoteFight`.

### 5. Real casualties
- `AssaultPlanner.cs:1734-1771`: `Casualty` (dead, downed, prisoner or no longer of the raid's faction),
  `Detached` (not a casualty and: off the map, under another lord, or on a `Steal` / `Kidnap` job), `Losses`,
  `LostSinceHHour`, `LostShare`. Detached members count on neither side.
- Used at: H-hour reason "casualties" (`:1990`); walk re-plan after losses (`:1914`); `Withdrawal.cs:45`;
  `RaidGoals.cs:161, 174` (scout "lost a man", sabotage "losses"); `SatisfiedHold.cs:63`; loss of command
  (`Competence.cs:199`).
- Breach teams (`AssaultPlanner.cs:2110`): a breacher who is a casualty or detached still leaves his team (he
  cannot work the wall), but detached ones are counted in `plan.breachersDetached`. When every breach point is
  abandoned and that count is above 0 (`:2169`), the raid is handed back to vanilla duties instead of withdrawing
  as "all breach teams lost".
- Not changed: the H-hour **force** check still scores the raiders present in the lord. That is a strength
  measure, not a casualty count, and changing it would be tuning.
- Enemy Self Preservation is not patched.

### 6. Standoff clock
- `AssaultPlan.standoffTick` (`AssaultPlanner.cs:31`), set in `ChooseStandoff` (`:1296`), used at `:1978`.

### 7. Breach re-plans exhausted
- `AssaultPlanner.cs:1331` `HandBackToVanilla`: `phase = Converted`, then `UpdateAllDuties()` so the lord gets
  vanilla duties. Used when `breachReplans > maxBreachReplans` (`:2228`; it was a "direct assault" at an objective
  nobody could reach) and when a re-plan falls to Standoff (`:2241`).
- A re-plan that falls to **Siege** (siege-capable factions) is left as it was.
- Empty-axes guard before `.First()`: `:1613`. `fallbackToWalk` is not used.

### 8. Objective snap (N7)
- `AssaultPlanner.cs:471` `SnapObjective`: nearest standable cell within 12 cells that the raid can reach with
  `TraverseMode.PassDoors`; else the nearest standable cell. Used at planning (`:350`) and in the "defence moved"
  adaptation (`:1818`). `PassDoors`, not `NoPassClosedDoors`: with the latter a base behind closed doors would get
  an objective outside its own walls.

### 9. Siege loop guard
- `AssaultPlanner.cs:497` `MaySiege(lord)`: false for a lord whose job is `LordJob_Siege` (a siege's own assault)
  and for a faction + map that converted to siege in the last 30000 ticks (`siegeSince`, written at `:1972`).
  Replaces `faction.def.canSiege` at the three Siege-or-Standoff choices (`:393, :534, :923`) and gates the
  "remembers a failed breach -> siege" branch (`:426`).
- The `LordJob_Siege` test is an addition to the brief. A vanilla siege normally lasts longer than 30000 ticks
  before it assaults, so the time window alone would miss the loop it was meant to stop. `siegeSince` is not saved;
  the lord-job test covers the load case.
- A siege's assault that fails the force check now stands off (and leaves after `standoffTicks`). It does not skip
  the force check; that would be tuning.

### 10. Perf postfix
- `Perf.cs:92`: returns when `__state == 0` (profiling off), before any string is built.

### 11. Settings and null guard
- `TacticalAIMod.cs:481-482`: `cswMaxMass`, `cswWaitTicks` scribed. `Contact.cs:60`: null member skipped.

### 12. Logging
- `AssaultPlanner.cs:1306` `LogLeaving`: one `Log.Message` per raid,
  `[HSK Tactical AI] raid <faction> withdraws: <reason> (<mode>, <phase>, force a/b, casualties x/y, N ticks since plan)`.
  Called from `Withdrawal.Begin` (`Withdrawal.cs:82`) and from the exit conversion (`AssaultPlanner.cs:1319`); every
  caller of `ExitMap` / `Convert` now passes its reason.
- Addition: the same line with reason `vanilla trigger -> <LordToil type>` when a vanilla trigger moves a planned
  lord out of its assault toil (`:1887`). Without it the common vanilla exits (give-up timer, "satisfied", steal,
  kidnap) would still leave no line.
- Duty hook: one `Log.Warning` per lord with exception type, message and stack trace (`:2278`), replacing one
  `ErrorOnce` per session.

### 13. Combat Extended
- `FireDoctrine.cs:311`: `CompFireSelection` looked up as `CombatExtended.AI.CompFireSelection`, then the old name.
- `TacticalAIMod.cs:77`: the skipped-patches line now reads "target type or method not found, patch skipped (its
  optional mod is not loaded, or the mod renamed it)".
- `Launchers.cs:298`: `ConsumeRound` uses `Notify_ShotFired(int)` when `TryReduceAmmoCount` is missing, after
  checking the magazine is not empty (CE logs an error otherwise), then the `CurMagCount` setter.
- `FireDoctrine.cs:356` `CEBindings`, run from the mod constructor (`TacticalAIMod.cs:20`) when a `CombatExtended`
  assembly is loaded: 49 names, one line `[HSK Tactical AI] CE bindings: N/M resolved`, and a warning listing the
  missing ones.
- The self-test keeps its own list of names; it does not read the fields the features resolve. A lookup added to a
  feature later must be added to the list as well.

### 14. Version
- `TacticalAIMod.cs:9`, `About/About.xml`, both csproj files: 0.4.1. `CHANGELOG.md`: entry `1.10.1` at the top.

### Also changed
- `TacticalAIMod.cs:12`: `new` on `Content` (compiler warning CS0108, present in 0.4.0).

## 2. Skipped

Nothing in the brief was dropped. Three things were done differently, each explained above: the saved record
(item 2), the siege re-plan result kept (item 7), the `LordJob_Siege` test added (item 9).

## 3. Checks made here

- 1.7 build: `dotnet build -c Release -p:RimWorldDir=... -p:OutputPath=/home/user/build/out041/`: 0 warnings,
  0 errors.
- 1.6 build (`HSKTacticalAI.RW16.csproj`, to a throw-away folder): 0 warnings, 0 errors.
- CE names: all 49 entries of the self-test list were found in the decompiled CE 1.7 sources by text search.
  Loading the real `CombatExtended.dll` outside the game resolved 36 of 49; the other 13 are members of
  `ProjectileCE`, `Verb_ShootCE`, `Verb_LaunchProjectileCE` and `Building_TurretGunCE`, types that cannot be loaded
  without the game's engine assemblies. So the expected in-game line is `49/49`, but that is not confirmed.
- No built DLL was committed; `1.7/Assemblies` and `1.6/Assemblies` are untouched.

## 4. What the in-game test should watch

1. **Start-up log.** `CE bindings: 49/49 resolved` and no warning after it. `Patch_FireDoctrine_Optimize` must no
   longer appear in the skipped line. This patch is now active on CE 1.7 for the first time: watch that planned
   raiders still fire and change fire modes sensibly.
2. **Save and load during a raid**, once in each state: approach, assault, standoff, withdrawal. After the load the
   raiders should move within about 10 seconds, with a dev-mode `assault plan:` line showing `goal=resumed after a
   load`. Raiders must not receive a second set of grenades or breach kit. A withdrawing raid must keep leaving.
3. **Load a 0.4.0 save made during a raid.** No record exists, so the raid is planned as new (goal rolled, force
   check run). It should move; it may change its mind about attacking.
4. **New game, then a raid, without restarting RimWorld**, and loading an older save in the same session: the first
   raid must get breach kit and must not withdraw on arrival.
5. **Plunder.** Colonists behind closed doors, nothing to loot outside: raiders should advance or attack turrets
   instead of standing still, and the raid should not leave while turrets are firing at it. With the defence fully
   out of reach and nothing shooting, it should still leave after about 30 seconds of idleness, with the line
   `withdraws: nothing to take, defenders holed up`.
   Risk: raiders that used to wait now go on to `JobGiver_AIGotoNearestHostile` and may walk into a corridor they
   avoided before.
6. **Enemy Self Preservation on.** Raiders fleeing in pain should not trigger "casualties", "leader lost" or
   "all breach teams lost". The casualty numbers in the `withdraws:` line should match the bodies on the ground.
7. **Hand-back to vanilla.** A breach that stalls three times, or whose breachers run off: dev log shows
   `-> vanilla breaching`, and the raiders start breaching the vanilla way instead of standing before the wall.
   This path uses `phase = Converted` with the pawns still in the lord, which 0.4.0 never did; watch for raiders
   left without a duty.
8. **Siege.** A siege that runs out of builders or artillery should attack or stand off, not lay new blueprints.
9. **Long session.** Dev mode: `AssaultPlanner.Plans.Count` should fall back to 0 some time after each raid ends,
   and the faction's raid memory should still be written (the faction's next raid shows what it learned).
10. **The `withdraws:` line** should appear exactly once per raid that leaves, also for vanilla exits
    (`vanilla trigger -> LordToil_ExitMap` and the like).
