# Changelog

## 1.12.0 (2026-12-19): HSK Tactical AI 0.6.0

- **Nearly empty enemy groups are filled.** Pirates and wasters sometimes sent one person or nobody although they had
  the strength for a whole group. HSK marks the cheapest pirate as a leader, a group may have only one leader, and the
  price limit for the group shut out everybody else. Such a group is now picked again so that it uses its points. This
  applies to raids, bases, sites and ambushes, so some of them are now bigger than before. (Setting)
- **Quest and event sites defend themselves.** Guards placed by quests, events and other mods now fight from cover, fall
  back when they are losing, and have a camp's mines, sandbags and guard animals. (Setting)
- **Ambushes at quest and event sites** are laid out like caravan ambushes: the enemy waits in cover around you instead
  of appearing and charging. Your best scout may spot it first. Ambushes by animals or mechanoids, and groups that come
  from the map edge, are unchanged. (Setting)
- **New ambush types:**
  - **Decoy:** a few of them stand in the open ahead as bait. The others come out of cover on your flank and behind you
    when you take the bait, shoot it down, or wait too long.
  - **Night:** only in the dark. They creep up on three sides, rush you early and leave at dawn.
- **Walled medieval towns.** Medieval towns and cities now have a stone wall with firing bays and a gate (a city two), with
  spikes in front of it. Three in five of their people are archers. They stay out of sight behind the wall until you are in
  range, and stand at their posts under fire. The others wait inside by the gate and go for whoever gets in. Nobody runs out
  into your rifles any more, and a town of 12 or more has a third cannon. Arrows do not go through a flak vest: its cannons
  are what hurts. (Setting "Faction bases: walls around medieval towns"; needs Combat Extended for the firing slits)
- **New setting, off by default:** "All defenders stand at their posts". In the base game they stroll around a post. With it
  on, every faction's defenders, ambushers and checkpoint guards stand at theirs. Pirate towns get much harder.
- **Toll checkpoints on roads.** A caravan on a road can meet a manned checkpoint instead of an ambush: a barrier across the
  road, a gun or two behind sandbags, a guard hut and mines on the shoulders, with everybody in position. The game is paused
  and you choose:
  - pay the toll in silver. Your best talker brings it down.
  - pay with goods from your packs, at four fifths of their value.
  - hand over an animal. What it carries stays with you.
  - hand over a prisoner, a slave or a colonist, who is then gone as if kidnapped. Your last colonist is never asked for.
  - refuse and fight your way through. The takings are in the hut.
  - turn round, if your scout saw them in time.

  The price depends on what the caravan carries, its size, the wealth of your colony, how hostile they are, how many of them
  you killed at their places, and who they are: their number, their strength against you, outlaws or tribe. The window names
  the main reasons. Roadblock ambushes use the same rule, up to 60% of the silver you carry.

  Once paid, the caravan travels on to where it was going. Checkpoints replace some ambushes on roads and do not make
  ambushes more frequent. (Settings: on or off, chance, size of the toll)
- **Ambushers with hand weapons rush you.** They used to wait at their posts while they were shot.
- **Gas sieges (with HSK Chemical Warfare):** some sieges bring one kind of gas shell, mostly wasters. Usually it is
  barbsmoke, slumbercloud or dreadspore, rarely deathbreath. A third of their HE shells is replaced, they fire gas only
  at people and not near their own, and a letter warns you. (Settings)
- **Balance of faction bases:**
  - Towns keep at most 2 of the game's turrets (3 with 12 or more defenders) and 1 crew gun (2 with 12 or more).
  - Cities keep 4 to 8 turrets by their number of defenders, with at most 3 crew guns.
  - Spacer factions such as the Brotherhood get fewer guns than others.
  - Bases use ordinary 81 mm mortars. Brotherhood bases had 155 mm howitzers and 130 mm missile launchers, which killed
    a squad on its way in. One howitzer is left for cities with 20 or more defenders. Anti-tank launchers are gone from
    the gun posts.
- **Enemy spotters zero in.** The first mark on a target gives 40% of the spotter's aim and the full aim comes after 25
  seconds. Moving out of sight for 40 seconds starts it again.
- **Bases built by other mods:** settlements built with the layout tool of Vanilla Expanded Framework (KCSG) get the
  defences of their size without anything in the layout being moved or removed. Bases of Realistic Bases (HSK 1.7) run
  their own garrison and are left alone.
- **Performance in big fights** (measured with 50 to 60 raiders on a 225-mod list):
  - Reinforcements are created one by one instead of all at once. That froze the game for up to half a second.
  - A raid no longer searches several routes to the same wall or door when it plans its way in.
  - Raiders pick a target with fewer shot checks, and colonists pinned by heavy fire cause fewer searches for cover.
- **AI Lab:** a checkpoint scenario; timers for every hook of the mod; checks for site guards, site ambushes and Raid Extension's surprise attacks; timers for base defence,
  traps, spotting and ambushes.

## 1.11.1 (2026-12-19): HSK Chemical Warfare 0.2.1

- **HSK Chemical Warfare 0.2.1 (fix):** version 0.2.0 could stop the game from loading, after which RimWorld reset the
  mod list. Its recipes used chemicals from Vile's Materials Science (chlorine, lye, isopropyl alcohol) and New 130mm
  Rocket Missiles (white phosphorus), and it did not list those mods as required. None of these mods is
  needed any more: without them the recipes use Hardcore SK's own sulfur, chemfuel and nitre, at the same value. With
  both mods nothing changes.

## 1.11.0 (2026-12-19): HSK Tactical AI 0.5.0, rebuilds for RimWorld 1.7.5041

**HSK Tactical AI 0.5.0** (tuning release): raids commit and fight. Up to now most raids looked at your base, held
back and left. They still do not walk into a killbox, but they withdraw only when they are beaten. Every number below
is a setting (mod settings, new section "Advanced: raid commitment"). If you never changed a setting you get the new
default; a value you set yourself is kept.

- **Strength check counts who can fight.** A raid weighs its strength against your defenders. Drafted, armed
  colonists count in full, undrafted ones half, unarmed ones a fifth; turrets count only with power and (if they need
  one) a gunner, and half when they stand far from the raid's way in. Worn armour now counts on both sides (under
  Combat Extended it never did). The odds a raid wants went from 3:1 to 1.6:1, and a raid that already planned its
  attack turns back at the last moment only if the odds fell well below that.
- **Holding at range is no longer the end of the raid.** A raid too weak to attack holds out of reach for up to 15000
  ticks (was 6000) and weighs the odds again every 2500 ticks. When your defence has thinned, it attacks.
- **Funnels:** raiders who would not follow your colonists into a corridor used to stand at its mouth for good. They
  now wait a short time, the raid looks for a wall to breach instead, and if there is none they go in.
- **Colonists at work are not a firing line.** Undrafted colonists and turrets without power or gunner no longer make
  the ground around them "under fire". The raid still plans its route around them, but it does not hide from them.
- **Suppression:** the mod's stronger, longer suppression now applies to your side only. Raiders are suppressed the
  way Combat Extended does it, so the mod no longer pins raiders harder and longer than Combat Extended itself would.
  (Setting "Suppression of raiders": 2.5 gives the old behaviour.)
- **Scouting and sabotage are for small raids.** Only raids of 6 or fewer scout, only raids of 10 or fewer come for
  sabotage, and both are rarer. A big raid comes to fight.
- **Out of ammunition:** a raid leaves for that only during the assault, when three quarters of its gunners are under
  half a magazine, and not while it is winning or already at your door.
- **"Losing the exchange"** is judged over your defenders as they stood when the raid planned, wherever they are now.
  Before, colonists who walked away from the fight made the raid think it was losing.
- **The game's own "take something and go" and "grab somebody and go" are held back** while a planned raid is still
  approaching or attacking and one of your defenders still stands. What the raid burns or wrecks in that time does
  not count towards "we have done enough" either.
- **Raid memory is fairer.** Only a raid beaten in the fight counts as a failed approach for its faction, and one
  bad raid weighs less. Raids that left with their loot, their captives or their job done are no failure.
- **Looting waits for the win.** During the approach and the assault nobody carries loot away unless the raid is
  winning, and over the whole raid at most 15 % of the raiders leave with loot. Slavers no longer all leave with the
  first captive: a raid of 24 stays for three.
- **Targets of opportunity.** A raid that goes well presses on. When half of your defenders are down, when none of
  those still standing holds a weapon, when nobody has shot at the raiders for 1500 ticks while they stand at your
  base, or when the raid is far stronger than it needs to be, it no longer goes home with what it has. It takes what
  is there, in this order: your downed colonists (carried off) and those who run or stand unarmed, and your animals;
  then the defenders holed up in rooms (it goes in after them, or breaks the door); then your valuable buildings;
  loot last. A raid holding at range, a scouting party, saboteurs or a siege turn into an assault when they are
  strong enough, and slavers stay for twice as many captives. Raiders still keep out of the fire of turrets and
  positions that are intact, a killbox entrance still keeps them out, and a raid that starts losing withdraws as
  before. A raid presses on for at most 20000 ticks. A raid that pressed on to the end and was not beaten counts as a
  success for its faction. The log says when a raid starts and stops pressing on, and why. (Setting "Targets of
  opportunity: press on when it goes well", on by default; the thresholds are below it.)
- **Settings:** new section "Advanced: raid commitment" with all the values above and the withdrawal thresholds.
- **Support log.** The mod now writes what each raid did and why to the game's log: its arrival, its plan and the
  odds behind it, the start of the assault, changes of plan, the withdrawal with its cause, and the result (losses on
  both sides, damage, what the faction remembers). That is 5 to 15 lines per raid. At start-up it writes its version,
  the Combat Extended version, patches that failed, related mods and every setting you changed. "Log detail" at the
  top of the mod settings chooses Off, Summary (default), Detailed or Debug. Errors the mod used to swallow are
  logged once each.
- **Reporting a problem:** press **Write support report** at the top of the mod settings (best right after the raid
  that went wrong), then send `Player.log`. On Windows:
  `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log`. The game overwrites
  the file at the next start, so copy it first. In dev mode the debug action "Dump raid state to log" (category
  "HSK Tactical AI") prints the full plan of every raid on the map.
- **AI Lab (dev):** defenders can be sized like a colony (8 colonists, 4 turrets, gear tier) instead of a third of
  the raid, and the defence can collapse mid-raid (`defenderCollapseTick`) to measure pressing on; see the comment at
  the top of AILab.cs for the JSON fields.

**Second half (tested in the AI Lab against realistic bases).** New section in the mod settings: "Advanced: turrets,
power and roles".

- **Raids deal with your turrets.** Before the assault, raiders go after the turrets that cover their way in:
  - launchers, rockets and grenade weapons fire at them from cover;
  - frags are thrown at them;
  - crew-served guns (AGS, TOW, Javelin, heavy MGs) are turned on them;
  - two raiders follow a turret's power line back to its battery or generator and break the part they can reach
    without walking into your fire.

  The attack waits for this for a short time only, and only while it is actually going on.
- **Turrets count for more in the strength check**, and more again behind sandbags, walls or embrasures. Against a
  turret-heavy base a raid is more likely to lay siege or hold at range than to walk into the turrets' fire.
- **A raid that arrives before you have drafted anybody** no longer counts your armed colonists as half a fighter:
  for the first ~40 seconds after it plans they count in full. Raids had been attacking far stronger colonies than
  they believed.
- **Hopeless raids:** a raid with less than half the strength it needs takes what lies outside your fire (animals,
  fields, outbuildings, loot) with half its men, then leaves after 6000 ticks instead of standing in front of your
  base for 15000.
- **Standing off safely:** a raid that holds at range now walks there on a route out of your fire. It used to walk
  the straight way past your turrets and lose men before it stood anywhere.
- **No blind attack when the breach plan fails:** if all its breaches failed, a raid falls back to the game's own
  breaching only if it is not losing. Otherwise it withdraws.
- **Raiders avoid the spots where their comrades just fell**, for about 30 seconds, so they stop feeding the same
  doorway.
- **Roles:**
  - raiders with SMGs, machine pistols and shotguns are the entry team at a breach;
  - the raid leader fights from the support positions instead of in the first wave;
  - a raid has one medic per 8 raiders;
  - medics keep carrying and tending the wounded during a withdrawal.
- **HSK Chemical Warfare:** its grenades, 40x46mm rounds and mortar shells are now recognised as gas. The mod used to
  take them for smoke, so it never held them back in the open and never threw them in a gas raid. With "Extra
  equipment for raiders" on, a gas raid hands out deathbreath and barbsmoke grenades.
- **"Pressing on" while quiet at your base** now counts only once the assault has started, not while the raid is
  still lining up.
- **Fixes:**
  - the "best-armoured" spearhead and the raid memory's armour reading now see worn armour (under Combat Extended
    they saw only natural armour, the same for everybody);
  - a standoff that is never shot at no longer counts as "pressing on" unless it is strong enough to attack.
- **AI Lab (dev):**
  - castle scenario (double wall, ring corridor, outworks);
  - colonists at work with a delayed alert;
  - raid from any edge;
  - batteries in a roofed power room with conduits;
  - solar and wind generators;
  - HSK turret mixes (early, industrial, spacer, fallout) and 2x2 / 3x3 turrets;
  - `raidRecord`, for the same raid in every variant of an A/B test.

**Third part (2026-12-18, from playtest feedback).** Every item is a setting in the mod settings.

- **Against turrets, smarter:**
  - Grenade launchers fire smoke and EMP rounds at turrets from range.
  - Smoke carriers smoke the turret itself.
  - EMP carriers close in and stun it, and nearby raiders then rush a stunned turret and break it or its power cable.
  - The anti-turret kit (EMP, smoke/EMP rounds, an HE crew gun such as the AGS-30) only comes once a faction has
    learned of your turrets: survivors of an earlier raid, or its scouts, reported them.
- **Raids keep a base of power:** turret-aware strength check; raids hold out of your fire until the way in is open;
  breach teams of up to 3 launcher men, replaced from the raid if they fall; the raid goes in at once if it bleeds
  while waiting; a breach whose inside is a killing ground is held at the opening with grenade volleys.
- **Assessment before giving up:** a raid that is getting somewhere (breach open or 60 % through, a quarter of your
  defenders down, odds at 80 %) pushes on instead of falling back. One with no way in falls back to a siege (factions
  that can besiege).
- **Sieges:**
  - They dig in while they have rations and their guns stand; no more assault on the first wounded besieger.
  - After about two hours of shelling they weigh the odds again and breach once your defence is softened.
  - Mortars fire the right shell for the target: HE at walls, EMP at turrets, incendiary at wood, gas only at
    people.
  - More siege guns for bigger sieges, mortars and direct-fire guns mixed, the most modern of each kind for the
    faction's tech level (no catapults once mortars exist).
  - Mortar-only sieges camp further back.
  - Leaving sieges wreck their guns, and crew guns are packed up or wrecked by any raider within 40 cells.
- **Tech level and temperament:**
  - Every tech level has a least competence (drill and doctrine), so a Spacer raid no longer acts like a tribe under
    a dull leader.
  - Low-tech armies and factions of low intelligence in the lore are human waves: every tribal faction, plus the
    ferals, the Norbal tribe, the Horax cult and the ogre mutants. They attack whatever the odds and charge on when
    their way in fails.
- **Reinforcements and scouts:**
  - While its commander lives and sees a chance, a raid calls in up to 3 reinforcement waves: drop pods for Spacer
    factions, from the edge for Industrial ones.
  - Scouts who watch your base unhurt call in a full raid sized 3:1 (5:1 against a fortified base) with the kit for
    what they saw. Drive them off and no raid comes.
- **Fixes:** per-game state is cleared when a new game or a save is loaded in the same session; a crash placing crew
  guns at the map edge; drop-pod reinforcements joining before they landed.
- **AI Lab** (testing only): raid record/replay, batches of runs in one game launch, a minimal mod list, and new
  measures (blind / stunned turret seconds, casualty records).

### HSK Tactical AI 0.5.0 – Caravan ambushes (2026-12-18)

When enemies ambush one of your caravans, they are already in position when the map opens, and the ambush is sprung at
once. Before this they walked in from the map edge. It never happens on your home map; vanilla's frequency and points
stay, so bigger caravans are still ambushed more often.

- **Kill zone:** a route runs through the caravan; the ambushers wait in cover along it, with cut-off men at both ends.
- **Types, by the faction's tech level, style and commander:**
  - **L-shaped:** a line along the route and a line across its head.
  - **Both sides:** staggered so the two lines don't shoot each other.
  - **IED:** command charges blow on the lead element, with more IEDs on the side you would run to.
  - **Minefield:** a roadblock with mines, covered by long guns further down the route.
  - **Hit and run:** a volley, then they move on and strike again.
  - **Snipers:** they break contact when you close in.
  - **Toll roadblock:** pay a fifth of your silver to pass, or fight.
  - **Tribal stampede:** a maddened herd is driven at you first.
  - **Area ambush:** a second ambush waits further down the route.
  - **Ford:** you are caught in the water.
  - **Kidnapping ambush:** they close in to grab someone and run.
- **Scout:** your caravan's best scout may spot the ambush first, by skill against the ambush's concealment (sharp
  commanders and night are harder to spot), at most 85%. Spotted, the kill zone lies ahead, their positions are shown and
  you can deploy, go round or leave. Missed, you are in the middle of it.
- **Revenge:** raid a faction's camp, outpost, town or city and that faction may lay an ambush for your caravan on its way
  out. The chance is 35%, 50%, 65% or 80% by the kind of place, plus 5% per kill, at most 95%. It comes 3 to 36 hours
  later and is a quarter stronger than a normal ambush. The letter says who followed you, and from where.
- **Letters:** they name the kind of ambush.
- **Settings:** on/off, the scout's base chance, and how long they fire before moving in.
- **AI Lab:** a new "caravanambush" scenario.

### HSK Tactical AI 0.5.0 – NPC base defence (2026-12-18)

When you attack a faction's settlement or outpost, the defenders now fight it as a defence rather than vanilla's all-out charge.

- **Defenders hold:** they weigh the odds as raiders do (their fighters and ready turrets against your attackers) and
  counterattack only at 1.5:1 or better. Human-wave factions and dull commanders still charge.
- **Fortified settlements:** settlements are fortified by their size and tech level.
  - Crew-served gun posts behind the base's own sandbag line: ballistas and culverins for Medieval factions, MGs and AGS
    from Industrial.
  - Extra mortars matched to the faction's tech level: catapults, mortars, howitzers.
  - Traps on the approaches.
  - Crew guns and extra mortars go only into proper settlements with 8 or more defenders.
- **Fortification scale:** a setting, default 1.0. It multiplies the crew guns, extra mortars and traps; above 1 there are more of them, including a second ring of gun posts in big bases.
- **Scout-called raid cap:** a raid called in by scouts is limited to 1.5x the storyteller's current raid points (a setting) instead of a flat 10,000.
- **Defences by kind of place:**
  - camps (lumber, mining, hunting, bandit camps) have no emplacements, only a quick camp kit: mines around the camp (IEDs from Industrial, spike traps below), a few sandbag arcs, and guard animals (dogs, wolves, wargs) with the defenders;
  - outposts have at most 2 turrets, 1 crew gun, no mortar and a few traps;
  - towns (settlements under 15 defenders) have at most 4 turrets, 2 crew guns and 1 mortar;
  - only cities (15 or more defenders) get the full set.
- **Small outposts and cabins:** they are often bare, depending on their defenders, the goods stored there and their size.
- **Guns stay manned and loaded:** a fallen gunner is replaced by the nearest defender; mortars get crews first while you are still far off. Every crew gun and mortar starts loaded with its own Combat Extended ammo stacked beside it (20 shells for a mortar), and an empty manned gun reloads from it.
- **Posts behind cover:** defenders take posts behind sandbags and walls on the side facing you. Short guns and melee
  take the front posts, long guns the rear ones.
- **Sorties stay close:** a counterattack turns back 40 cells from the base instead of chasing you across the map.
- **Inner keep:** once you break into the sandbag ring, or 40% of the defenders are down, the rest hold the doors of
  their buildings.
- **Reinforcements:** Industrial and later factions call up to two groups from a nearby settlement while the base's
  leader stands. Spacer factions come by drop pod.
- **Evacuation:** a base that is clearly lost evacuates, leader first. In 60% of cases it first wrecks its guns and sets
  its rooms and stores on fire.
- **Settings:** every part has its own setting.
- **Mortars that hit:** enemy spotters mark what they can see of you, turrets first, then groups of your people. Enemy mortars fire at marked targets, so Combat Extended uses the spotter's aim and drops its huge indirect-fire scatter.
  - Lab: siege scatter went from 78 to 11 cells, base mortars from 107 to 2 cells.
  - A base mortar with nothing marked holds back hopeless long shots.
  - Spotting depends on tech level: tribes have none, Medieval spotters give half aim.
- **Hidden mines and traps:** enemy mines, IEDs and traps are not shown until one of your colonists spots one. Colonists within 5 cells have a chance by sight and skill, more likely up close. Once spotted, a trap is shown and your colonists path around it; otherwise you find it the hard way.
- **Raiders fire on the move:** while closing in, a raider with one of your people in range and in sight stops for a short burst, then moves on. Before this the approach was a silent walk.
- **Prone under fire:** prone now starts at 3x a pawn's suppression threshold (a setting) instead of waiting for Combat Extended's hunkering at 10x, which almost never happened. Base defenders go prone too.
- **Fixes:**
  - A base no longer sorties at a squad that is still far off: with no attackers near, it holds.
  - Guns and mortars are placed by their whole footprint and never overlap walls.
  - The raid planner never treats a base's own defenders as a raid.
- **AI Lab:** a new "assaultbase" scenario, in which a player squad attacks a generated faction base. It takes pictures
  of the base and wires its power as a real base map does.

### The other mods

Rebuilt against RimWorld 1.7.5041 (stable):
- **HSK Chemical Warfare 0.2.0:** the deadlier a gas, the more expensive and rarer its ingredients. Before this, the two
  deadliest gases were among the cheapest. Built against the updated Custom Gas Framework.
- **HSK 1.7 Compatibility Fixes 1.0.3:** the claymore patch is gone. HSK Watcher Fallout 3 now ships working claymores, and
  the patch was removing them from the game.
- **HSK Weapon Blueprints 0.1.2** and **Relation Based Trading 2.1.2:** rebuilds, no changes in play.

## 1.10.1 (2026-12-17): HSK Tactical AI 0.4.1

**HSK Tactical AI 0.4.1** (bug-fix release): raids that left too early or stood still. No balance values changed.

- **Raids no longer freeze after loading a save.** A raid that was on the map when you saved is planned again right
  after the load and carries on: its timers, its losses so far and what it was doing (attacking, holding at range,
  withdrawing) are kept. Before, walk-in raids stood where they were until they gave up hours later.
- **New game or another save in the same session:** nothing of the previous game's raids is left over. Before, a fresh
  raid could inherit an old raid's plan (and turn round on arrival) or arrive without its breaching kit until you
  restarted RimWorld.
- **Plunder no longer sends a fighting raid home.** One raider with nothing to loot used to start a 30-second clock
  for the whole raid, firefight or not. Now the clock belongs to the raid and starts again whenever any raider loots,
  shoots, is hit or hits something (your turrets count). A raider with nothing to take moves on and attacks instead
  of standing and waiting.
- **Casualties are counted properly.** Only raiders who are dead, downed or captured count as losses. Looters who
  carried their loot off the map, the siege group of a hammer-and-anvil raid and raiders who run from pain (Enemy
  Self Preservation) are no longer read as casualties. That stops false "too many casualties", "too weak to attack",
  "leader lost" and "breach team lost" decisions.
- **Holding at range** now lasts its full time from the moment the raid decides on it. A raid that decided late used
  to leave at once.
- **A breach that keeps failing** hands the raid back to the game's own breaching instead of holding back and leaving.
  The same when the breachers walked off without being hit.
- **Target inside a wall:** the point a raid aims for is moved to the nearest spot it can stand on and reach. Before,
  it could land in a wall or a sealed room, and the raid thought it had no way in on foot.
- **Sieges can end in an attack.** A siege that turned into an assault could be turned into a new siege again and
  again. It now attacks or holds at range.
- **Combat Extended 1.7:** the fire-mode choice for raiders works again (CE moved the part it hooks), rounds lobbed
  over walls are taken from the magazine through CE's own call, and the log says at start-up how many of the CE
  features the mod relies on were found ("CE bindings: N/M resolved") and names any that are missing.
- **Why did the raid leave?** The log gets one line per raid that turns for home, with the reason and the numbers
  behind it (mode, phase, force ratio, casualties, time since the plan). If the planner fails for a raid and the game
  takes over, the log says so once for that raid.
- Finished raids are forgotten instead of being kept until you quit (memory, and a little speed in long sessions).
- A small cost on every AI decision of every pawn is gone while the built-in profiler is off.
- The two crew-served weapon settings (heaviest gun, how long H-hour waits for the guns) are saved now; they reset on
  every start.
- The start-up message for skipped patches says what it means: the part of another mod it hooks was not found.

## 1.10.0 (2026-10-31): HSK Tactical AI 0.4.0

**HSK Tactical AI 0.4.0** (test release): feedback from the HSK dev team on dependencies, performance and the settings.

- **Bases nobody can reach:** a raid facing deep water (or other ground it can't cross) no longer plans a breach or a
  tunnel that ends at the water's edge. With no way in it besieges you (factions that can) or holds at range, shoots
  what it can see and leaves. Before, the raiders stood around issuing move orders the pathfinder couldn't serve, which
  cost game speed. Breaching kit is only handed out when there is a wall to break.
- **Only HSK, CE and vanilla items** (new setting, on by default): everything the AI hands to raiders or picks for them
  (breaching kit, crew-served guns, swapped weapons, digging tools) comes from RimWorld and its DLC, Combat Extended or
  the HSK pack. Tactical AI's own breach and mining charges are not used then; industrial raids breach with grenades
  and tools.
- **Safe after updates:** every patch is applied on its own. If an HSK, CE or RimWorld update renames something a
  feature hooks, only that feature switches off; the log gets one line saying which and why, and the settings window
  lists it. Optional mods that aren't loaded are listed in one log line.
- **Master switch:** "Tactical AI on" at the top of the settings. Off removes every patch of the mod at once, also in a
  running game; raids go back to vanilla duties.
- **Tactical competence off** now gives every raid the same ordinary command (50 %). Before, off meant every raid used
  every tactic.
- Switching the assault planner off mid-raid hands running raids back to vanilla at once. The No One Left Behind rescue
  filter has its own switch.
- **New settings window:** sections with headers and dividing lines, one row per setting (label left, control right),
  options that depend on another stay in place greyed out with the reason on hover, number fields next to the sliders,
  a marker on changed values, a reset per section (with confirmation) and a search box. Six options that had no
  checkbox get one (planned withdrawal, tunnelling, door breaching, grenade kit, hand grenades over walls, arson).
  Four unused settings removed.
- **Translations:** all settings, the raid letter lines and the messages are in Languages/English/Keyed, ready for other
  languages.
- **Fixes found in testing:**
  - a breacher whose breach axe went back into his pack (his bow back in hand, e.g. by a sidearm mod) no longer makes
    the raid give up;
  - a breach team that only looks out of means for a moment (reloading) no longer calls the raid off;
  - grenades that don't break a door (after twice the planned frags), or a breach team out of rounds with little wall
    left, give way to bashing the rest down;
  - a breach raid whose stack points are all under fire no longer waits forever for H-hour;
  - a crew-served gun is packed up by its own gunner instead of a second raider ("could not reserve" error).
- AI Lab: island scenarios, game speed and AI cost per phase of a raid (RimWorld's forced normal speed during
  fights switched off for measuring), a settings-window test, showcase mode for recording.
- **Tested** in the AI Lab on RimWorld 1.7.4985, about 60 runs in 7 rounds: island and island with a door, fortress
  with HSK grenades and with breach charges, crew-served guns, competence off, master switch off, killbox, tribal
  village, the settings window and a 219-mod HSK list. In the last round every breach raid got in, with no errors from
  the mod.
  - Island, tribal raid: with Tactical AI the raid holds at range and leaves (about 560 to 940 ticks/s on ultrafast).
    Without it, Smarter Raid AI's sapper keeps searching for a path (about 3,800 errors in 9,000 ticks, 350 to 530
    ticks/s) and the raid never leaves.
  - Average AI cost 0.02 to 0.09 ms per tick.
  - The 1.6 build compiles but wasn't tested in game.
## 1.9.0 (2026-10-27): HSK Chemical Warfare 0.1.0

**HSK Chemical Warfare 0.1.0** (new, test release, RimWorld 1.7): chemical warfare on PalverZ's Custom Gas Framework.
It started as a rework of PalverZ's Gas Pack and now replaces it.

- **Nine weapons:** deathbreath fog (down in under 2 s, dead in about 5), hexvein mist (nerve agent, about 11 s,
  insects included), slumbercloud (asleep for hours; a coma kills if left in thick gas), barbsmoke (barbs in the skin:
  pain shock and burns), dreadspore vapor (berserk or flee after about 6 s), gear-rot fume (rots worn gear within a
  minute), scourge fog (acid: kills plants, dissolves loot, eats walls; raiders path around it), aegis swarm
  (friend-or-foe drones that cut only hostiles; some cuts reach the organs), cypherphage cloud (stuns, blinds, melts
  down, scrambles or hijacks mechanoids).
- **Two farm chemicals:** Agent Orange (herbicide: grass, crops and bushes die within about 4 s; trees go bare and die
  after minutes; special trees are spared) and Verminbane (pesticide: dose scales with body size; rats die in about
  2 s, megascarabs in about 5, people only sicken; kills insect hives; its blood thinner makes wounds bleed harder and
  starts internal bleeding a few hours after a heavy dose).
- **Protection by route:** a gas mask stops anything breathed completely; only a chemical protection suit stops skin
  agents; hexvein and scourge's acid need both. Acid ignores ordinary clothes and armor. Nerve agents ignore general
  toxin resistance (HSK gives rats 99 %).
- **Delayed and lasting harm:** deathbreath poisoning (about 6 h), scourge's pulmonary edema (about 7 h) and
  verminbane's internal bleeding (about 17 h) kill unless a doctor treats them; a good tend reverses them. Survivors
  can keep brain or heart scarring (deathbreath, slumbercloud coma), permanent nerve damage (hexvein) or a scarred
  lung (scourge).
- **Research:** agrochemical aerosols, weaponized gas, sedative aerosols, nerve agents (also needs agrochemicals),
  terminal asphyxiants, corrosive agents, IFF nanite swarms, cypherphage nanites; with HSK also Chemistry II/III,
  Drugs and Robotics nodes. Prices follow HSK material values (canister 24 silver for Agent Orange up to 470 for
  cypherphage).
- **Delivery:** canister, gas trap, vent and mortar shell for every gas, trap implants for three; with Combat Extended
  also hand grenades, 40x46mm grenades and 81mm shells. Every gas draws its own coloured cloud with release puffs; every
  item has its own sprite.
- **Switching from PalverZ's Gas Pack:** uses the Gas Pack's def names, so a colony can remove the Gas Pack, add this
  mod and keep its items. Marked incompatible with the Gas Pack.
- Tested on RimWorld 1.7.4990 with HSK and Combat Extended (223 mods): 288 of 288 checks of its in-game test pass, with
  no errors from the mod. Not yet tested without HSK or without Combat Extended.

## 1.8.0 (2026-10-26): HSK Tactical AI 0.3.1, HSK 1.7 Compatibility Fixes 1.0.2

**HSK Tactical AI 0.3.1**

- **HSK primitive tools** (Hardcore-SK ee8bc72, on HSK `alpha` and coming to 1.7 with its next merge): the new
  stone-age pickaxe and hammer count as breach tools. At about 3 wall damage per second they get a tenth of the breach
  axe's budget. On their own they don't count as the raid's means of breaching, so a tribal raid with only those still
  brings its breach kit, and the tools help on the wall. The primitive pickaxe digs no faster than a steel one, so it
  doesn't make a raid tunnel.
- **HSK renamed its tools** in the same commit (`TFJ_Tool_Mining_Pickaxe` -> `Tool_Mining_Pickaxe`, `TFJ_Tool_Paxe` ->
  `Tool_Paxe`). Both names are recognised, so pickaxes and paxes keep working as breach tools on either HSK version.
- AI Lab on 1.7 (the tools aren't in HSK 1.7 yet): tribal and medieval fortress raids still bring their kit and breach,
  no errors.

**HSK 1.7 Compatibility Fixes 1.0.2**

- **HSK meal textures moved:** HSK moved its meal and canned-food textures from `Things/Item/...` to `Things/Food/...`
  ("Meals textures path update"). Addons that still used the old paths got "Collection cannot init: No textures found"
  and an invisible item. Seen with HSK Watcher Fallout3 (mashed potatoes). Any def that still points at one of the ten
  removed paths now gets the new one; nothing changes if no mod uses them. Tested with a full 1.7 HSK modlist
  (219 mods, Fallout3 included): 0 new errors.
- About: load after New 130 mm Rocket Missiles and HSK Watcher Fallout3; the description lists the 130 mm smoke fix too.

## 1.7.0 (2026-10-26): HSK Tactical AI 0.3.0 (ideas from Raid Tactics)

Raid Tactics (Funstab) does most of its work before a raid arrives. Tactical AI is marked incompatible with it, so its
best ideas now live here, built on our raid memory and tactical competence:
- **The raid letter says why:** a line on how the faction's last raid here went and what it does about it ("The last
  group they sent here, all 12 of them, never came back." / "This group is not using your entrance; it is coming
  through a wall." / "They are after people, not goods.").
- **Escalation:** a faction you beat here is angry for a while and sends a bigger raid (up to 30 % more points at full
  anger). A raid that goes its way calms it down; the anger fades with the memory. The raid now knows its own last
  result even when nobody came back (how many went, how many didn't return).
- **Slaving and punitive raids:** an assault now comes for goods (as before), for people or for revenge.
  - Slavers burn and loot nothing and aren't satisfied by damage done (the game's "leave after enough colony damage"
    goes; heavy losses still send them home). They grab a downed colonist within 25 cells (into your fire only when
    two riflemen can cover it, or when he lies right next to a slaver) and leave once one of them carries a captive.
  - A punitive raid only comes after a bad beating its faction knows the reason for. It takes nothing, does not
    withdraw and has its own break-off triggers removed; it leaves only when nobody of yours has stood for 40 s, or
    after a day.
- **Choosing the arrival:** a faction that knows your layout and failed to walk in comes from the map edge whose way to
  your base crosses the least of your fire. A spacer faction that failed both walking in and breaching drops in by pod
  at the edge, when its raid type allows pods.
- **Coordinated operations** (sharp commands, 20 % of raids, twice as likely after a failed raid here):
  - hammer and anvil: a third of the raid (factions that lay sieges) digs in at the siege spot and shells you; the rest
    waits out of range and goes in once the guns have been firing about 25 s (counted from the first gun standing; at
    most 50 s after the assault is otherwise ready);
  - armoured spearhead: the best-armoured quarter (2-6) goes in first; the rest fight from where they stand and follow
    once the spearhead is inside, down, or after 20 s.
- **Released prisoners report back:** a prisoner you release, or one who escapes over the map edge, tells his faction
  about your defences like a raider who got away (+30 % intel). Not tested in the AI Lab yet.
- **Drop-pod raids are planned:** the planner waits until the pods have opened (at most 10 s) instead of planning with
  raiders still inside, which made it fall back to vanilla.
- Tested in the AI Lab on RimWorld 1.7.4985: slavers took a captive and left with nothing looted; a punitive raid had
  12 break-off triggers removed and left only when nobody of ours stood; a quiet side was chosen in the village (no fire
  on the way vs 0.24 on the worst edge); spacers dropped in by pod and were planned once the pods opened; hammer and
  anvil split 5 into a siege camp with 2 mortars and the assault went in after the shelling; the spearhead went in first
  and the rest followed once it was inside; the raid letter and escalation (16 instead of 13 raiders) showed; one raid
  with the full 219-mod list (Fallout 3 included). No errors from the mod.
- Each has a switch (and weights) in the mod settings. AI Lab: `raidIntentOverride`, `arrivalOverride`,
  `operationOverride`; memory is seeded before the raid is sent; slaving and punitive runs go on 60 s after the defence
  is down; new counters.

## 1.6.0 (2026-10-26): HSK Tactical AI 0.2.2

- **The 1.7 builds catch up:** Tactical AI and Weapon Blueprints for 1.7 are rebuilt against RimWorld 1.7.4985, so the
  gun-team fix from 0.2.1 (bearers stay with the gunner, the gunner waits 15 s at most) is in the 1.7 build too. AI Lab
  on 1.7: both gun teams set up their guns in the patrol and hold raids that used to stall on 1.6.
- **Crew-served guns aren't left behind** (playtest): when the raid leaves - a planned withdrawal, the game's own "leave"
  after enough damage or losses, or our switch to a plain exit - the nearest able crew member packs the set-up gun up
  (4 s) and carries it out. If it stands in heavy fire he wrecks it instead (1.5 s, within 15 cells). Only when nobody
  can reach it, or the raid flees in panic, does it stay behind as loot. A gun still packed leaves with its gunner.
- **Covering fire for the wounded** (playtest): a raider carrying a downed comrade in the defenders' fire or sight gets up
  to two unhurt raiders with guns from within 25 cells, at once (they drop what they were doing). They take cover 3-8
  cells off him on the side toward the defence and fire at whoever threatens him until he is out of fire. No One Left Behind rescues into fire, blocked since 0.2.0,
  now go ahead when two such riflemen are there and the fire isn't extreme. Part of the overwatch doctrine (dull raids
  don't); switch "Cover the wounded".
- **Reacting to contact** (playtest: raiders kept walking, or went to pick up a wounded man, while a defender stepped into
  sight and opened fire): every second, a raider with a gun who gets a defender newly in sight within his range while
  walking, waiting or going for a downed comrade breaks it off, takes cover close by and fires back. Sharp commands react
  at once, dull ones up to 2 s late. A rescue into a defender's sight only goes ahead when two riflemen can cover it;
  the No One Left Behind block now also counts a defender's sight, not only the threat map (which lags behind a defender
  who just stepped out). Carriers keep carrying; breachers at their charges, gun crews, shield bearers and raiders
  already fighting keep at their task. Switch "React to contact".
- **Siege supplies by pack animal** (playtest): vanilla drops every siege's building material, shells and meals by drop
  pod, medieval kingdoms and tribes included. Tribal and medieval sieges now get them on pack animals (the faction's
  caravan carriers, else muffalo) from the map edge nearest the camp; the animals unload at the camp and leave.
  Industrial and later factions keep their drop pods. Switch "Siege supplies by pack animal".
- **Full range for guns** (playtest):
  - crew-served guns set up at up to 95 % of their range (was 55-80 %, at most 55 cells), the longest post out of fire
    preferred;
  - siege camps go as far out as their guns reach: 90 % of the shortest reach among the siege guns the faction can get,
    plus the 10 cells the guns may stand forward in the camp (35-110 cells; was a fixed 75), and need sight of a wall
    within that reach.
- The 1.6 build projects compile against the Krafs.Rimworld.Ref 1.6 reference package, so 1.6 builds work whichever
  game version is installed.
- AI Lab: `labDownRaiderTick` downs the most exposed raider at a set time (rescue and covering-fire tests); new counters
  for packed/wrecked guns, covering fire, covered rescues, siege caravans, siege reach and camp distance.

## 1.5.0 (2026-10-26): RimWorld 1.6 support

All seven mods now also run on **RimWorld 1.6 with HSK `alpha`** (the HSK 1.6 branch). Tested with HSK alpha's full
163-mod list: every mod loads with no errors from our mods. Tactical AI ran through the AI Lab raids (fortress, village,
sally, sabotage, scouting, stripped breach gear, gun teams). Weapon Blueprints and Relation Based Trading ran through
their test harnesses.
- **HSK Tactical AI 0.2.1:** a 1.6 build next to the 1.7 one (`LoadFolders.xml` picks it).
  - Gun teams: when a bearer found no covered spot he stood still, and the gunner waited for him forever, so the gun was
    never set up (seen on 1.6). The bearer now stays close behind the gunner, and the gunner waits at most 15 s.
  - The 1.7 build still has the 0.2.0 code (it can only be rebuilt and tested with the game on 1.7).
- **HSK Weapon Blueprints 0.1.1:** a 1.6 build next to the 1.7 one. No gameplay change.
- **Relation Based Trading 2.1.1:**
  - The tech limit steps at goodwill -50, 0 and 50 are now exact. Before, float rounding at exactly 50 could differ
    between builds and between the limit shown and the limit applied.
  - Pricing a book at the quality limit no longer rebuilds the book. Rebuilding generated a random author pawn for
    every book in a trader's stock, which was slow and in a big modlist could throw errors.
  - Rebuilt for 1.5, 1.6 and 1.7.
- **HSK Fortifications Rebalance 1.0.1:** the removed Aoba research projects are now also taken out of other projects'
  prerequisites. On HSK 1.6 (without XML Extensions) Aoba's patches still added FT_Chemistry as a prerequisite of
  Medicine Production, which left a broken research link.
- **HSK Outposts, HSK Zero Research Start, HSK 1.7 Compatibility Fixes:** 1.6 added to the supported versions; no other
  change.
- README: game version table and test status for 1.6.

## 1.4.0 (2026-10-25)

- **HSK Tactical AI 0.2.0** (test release, details below). Highlights:
  - tactical competence: the leader's intelligence and the faction's tech level decide how smart a raid acts;
  - every weapon at its own range;
  - breach gear by tech level;
  - scouting and sabotage raids;
  - plans that adapt when defenders come out;
  - grenade launchers firing over walls and staying out of the breach;
  - crew-served guns;
  - clearing the breach by fire and entering in waves;
  - siege guards and spotters;
  - cover wherever there is some.

  Tested in the AI Lab with defenders that patrol, sally, hold the door and work alone outside; no errors from the mod.
- **HSK 1.7 Compatibility Fixes 1.0.1:** New 130 mm Rocket Missiles' white phosphorus smoke no longer breaks Combat
  Extended turrets and mortars.
- README: Tactical AI 0.2.

## HSK 1.7 Compatibility Fixes 1.0.1 (2026-10-25)

- **New 130 mm Rocket Missiles:** its white phosphorus smoke inherits the gas category but is a different kind of
  thing, so Combat Extended errored every time a turret or mortar checked a line of fire through it. That was up to
  2,000 errors per siege, and the turret stopped working. The smoke is moved out of the gas category; it still burns,
  heats and fades as before.

## HSK Tactical AI 0.2.0 (2026-10-25)

**Tactical competence:** how smart a raid acts now depends on its leader and its faction's tech level, instead of every
raid using every tactic.
- **Competence (0-100 %)** = tech ceiling x (30 % + 70 % x the leader's intelligence). The 70/30 split is a setting.
  - **Tech ceiling** (the most a raid of that tech level can reach): tribal 55 %, medieval 70 %, industrial 85 %,
    spacer, ultra and archotech 100 %. Mechanoids think as a hive (fixed intelligence 75 %).
  - **Leader:** the raid's faction leader, else its leader kind, royal title or the pawn with the highest combat
    power. HSK has no intelligence stat, so intelligence comes from the Intellectual skill plus the learning factor,
    times consciousness. The learning factor carries the intelligence traits (too smart, slow learner, HSK's dumb,
    dunce and volatile genius), learning genes and brain implants; consciousness covers head wounds and drugs.
  - **Loss of command:** when the leader goes down, dies or leaves, the next in rank takes over. The raid is then at
    most as sharp as him, minus a fifth, and confused for about 20 s.
- **What it scales:**
  - how far ahead and how well the raid reads your fire for its routes (dull raids see only nearby, heavy fire and walk
    nearly straight in);
  - killbox and funnel avoidance (a new entrance instead of your gate, holding funnel mouths). A sharp raid that can't
    get round your killbox and can't breach besieges you (factions that can) or stands off; a dull one walks in and
    chases your defenders into the funnel;
  - **traps and IEDs:** vanilla 1.7 lets an assault know a share of your traps (0.3 for "smart" raids, else none). That
    share now follows competence, from none to 95 %, plus up to 45 % more when survivors of earlier raids told of traps.
    Known traps are walked around (also on the planned routes); unknown ones are walked into;
  - breach planning: dull raids pick breach points nearly at random and ignore which side your defence faces; several
    simultaneous breaches and door breaches take a sharp command;
  - envelopment from 2 or 3 sides, synchronised arrival and fire and movement, base of fire, overwatch, smoke, flanking
    and flank groups, focus fire, covered advances;
  - the 3:1 strength check (dull raids skip it, middling ones are overconfident), the open-ground crossing logic, the
    breach fallback;
  - withdrawal: sharp raids cut their losses in time; dull ones fight on and then run the vanilla way;
  - raid memory: only a command that listens uses what survivors told, and sharper ones adapt more of the raid;
  - **each weapon at its own distance** (playtest): every raider fights at a distance set by his weapon's range,
    from 45 % of it for short guns to 70 % for long ones. Bowmen and other pre-industrial shooters step back when you
    come within 8-10 cells, riflemen within about 13, snipers within about 22. Pistols and SMGs close in before they
    shoot, from cover to cover (never across your open fire), and only step back from melee. Melee raiders go for anyone near them in the open and don't turn to run
    when an enemy is close. Inside a breach, and for the assault role, only melee makes them step back. Dull raids
    fight from wherever they stand. Setting: "Keep the weapon's range".
  Each tactic has a competence band, and one roll per raid decides within the band. A raid that masters a harder
  tactic always masters the easier ones.
- **Settings:** master switch, intelligence vs tech weight, loss of command, and a readout. The readout shows a message
  per raid with its competence and why, a log line, and the raids on the map in the threat-map button's tooltip.
  Switched off, every raid uses all tactics (the 0.1 behaviour).

**Area weapons where they work** (playtest):
- Raiders (sieges included) no longer put gas down in the open, where it drifts off: no tox, tear gas, healing gas,
  insecticide or firefoam grenades, and no gas shells from launchers (the waster heavies' M79s load 40 mm tox
  grenades). Gas is used only in a gas raid against an enclosed, roofed room. Smoke, EMP and flashbangs are unchanged.
- **Explosive rounds instead of gas** (playtest): a raider whose launcher carries only gas rounds (the waster heavies'
  40 mm tox grenades) swaps three quarters of them one for one for the explosive round of the same calibre, so he can
  breach and shell. A quarter stays gas for an enclosed room. Setting: "Explosive rounds instead of gas".
- **Shields that block the gun** (playtest): an energy shield belt blocks every ranged shot while it is up, and CE flags a
  ballistic shield with a two-handed gun. At planning, from the raider's own gear: a shield bearer with a one-handed gun
  in the pack switches to it and stays a shield bearer; otherwise the shield goes into the pack so the rifle works.
- **Reserve:** a raider with no usable weapon no longer waits where he arrived. He keeps up with the raid 8 cells behind
  its armed fighters, out of fire, and takes up a fallen comrade's gun (searched within 30 cells).
- **The right round for the job:** a launcher counts for breaching only with a round that breaks walls, loaded or
  carried; fire (molotovs, incendiary rounds) does not count against stone or steel (wooden walls are set alight by
  hand instead). At the wall the breacher reloads a carried HE round if gas, smoke or EMP is loaded (the contact beam and
  M79 take 40 mm tox grenades too). A raider loaded with gas who carries another round reloads it. One whose only
  weapon fires gas counts as unarmed: he picks up a gun, plunders or holds back.
- **Grenadiers soften the defence first:** grenadiers with an explosive launcher (loaded or in the pack) join the base of
  fire. Before the assault moves they shell the defenders' positions and cover from a covered spot in range, together
  with the machine guns and marksmen, instead of waiting with the assault group. Launcher shots never go through their
  own men.
- **Doors broken down by hand:** a raid with nothing on your walls takes a door as its way in, with grenades, a charge,
  a launcher, or, as a last resort, 2 to 4 raiders with melee weapons breaking it down (vanilla raiders do; tribal and
  medieval raids without explosives stood off before).
- Building-destroying launchers (the M79 and the like) now also take your doors as breach points. In a funnel, a
  launcher shoots the door when the defender behind it can't be seen.
- **A raid out to break in brings the means** (playtest: "units would not engage a settlement without any means of
  breaching it"). If none of its raiders carries anything that opens a wall (a charge, a wall-breaking launcher round,
  grenades, a breach or digging tool), one raider in eight (1 to 3) brings the kit of the faction's tech level:
  - tribes: a breach axe;
  - medieval factions: stick bombs, or a breach axe for a bowman;
  - industrial factions: breach charges;
  - spacer factions: more charges and a mining charge.
  This comes on top of the loadout and doesn't depend on "extra equipment". Raids that can walk in, scout or
  sabotage bring none. Setting: "Raids bring breaching gear".

**Raids with other goals** (playtest: "other attacks where it is about sieging or scouting or sabotage etc where
breaching is not needed"):
- **Scouting raids:** a small party walks a covered route to posts 32-48 cells out, in cover and in sight of your
  base, and watches without firing. It leaves once it has seen enough, as soon as it is shot at or loses a man, or
  when its time runs out. Survivors give their faction up to 30 % more intel than other raids (raid memory).
- **Sabotage raids:** they set fires (one site per three raiders), shoot your livestock where your fire doesn't reach,
  and go for a colonist who is alone outside, with no one else within 15 cells and no roof over him. They leave when
  there is nothing left to wreck, when your defence turns out, after a quarter of them are down, or when their time
  runs out.
- Each raid rolls its goal. Assault weighs 1; scouting 0.10 and sabotage 0.15 by default. A raid well under even odds
  harasses about three times as often. A strong raid mostly attacks. A faction that knows little of you scouts twice
  as often, and a raid of more than 12 rarely scouts. Mechanoids, insects and animals always attack.
  Sieges stay as before.
- Neither goal teaches the faction anything about its approach (raid memory).
  Setting: "Scouting and sabotage raids", with the two weights.

**The plan adapts when the situation changes** (playtest: "when the defenders leave the base the attackers do not
adjust their attack accordingly"; "once the situation changes the plan needs to adapt, that is very important"):
- **Defenders who come out get fought where they are.** Colonists more than 15 cells from their base and within 40 of
  the raid turn it into a field fight. Everyone not busy at a wall turns on them:
  - shooters fire from where they stand if they have a shot at a sensible range, else take a covered spot at their
    weapon's distance;
  - melee raiders charge;
  - a sharp command sends every third rifleman round their side.

  Five seconds after the last one is back inside, the raid returns to its plan. Before this, the raid kept waiting at
  its breach and assault spots and only fired back when hit.
- **A defence beaten in the field is stormed at once.** If half the defenders are down after coming out, a walk-in
  raid stops waiting for its timetable and goes.
- **The objective follows the defence.** If the defenders still at home move 12 or more cells from where the plan
  expected them, the objective moves with them, and a walk-in re-plans its axes. A breach keeps its walls (its charges
  are on them).
- A doctrine (field fight): a dull raid sticks to the plan it made. Setting: "Fight defenders who come out".

**Grenade launchers fire over walls** (playtest: "M79 and alike weapons are great as indirect fire weapons to fire into
the base at different places"). CE fires 40 mm rounds on a flat line, so a wall stops them. A grenadier in the base of
fire or a siege camp, with an explosive round loaded and no direct shot, now lobs it high over the wall:
- targets: your colonists, then turrets, then workshops and power, all under open sky, between 8 cells and 95 % of the
  launcher's range;
- shots spread over the base, never land near his own men, and each shot uses one real round from the magazine, with
  the round's own damage and blast;
- scatter is 5-15 % of the distance, depending on his Shooting skill;
- he needs open sky himself, and a thin roof over the target takes the round.

A doctrine (indirect fire). Setting: "Grenade launchers fire over walls".
- **Launchers stay out of the breach** (playtest: "the M79 etc after they breach should stay and engage targets of
  opportunity, also try to engage the walls from a larger distance and if possible from cover"):
  - once his wall is open (walk-in: from H-hour), a raider with an explosive launcher doesn't follow the assault
    through the hole; he stays outside as base of fire and shells whatever shows itself, over the walls too;
  - he shoots at the wall from 55-100 % of his range, from cover from the defence where there is some, out of fire
    (was: at most 30 cells, from the spot nearest the stack point).

  Setting: "Grenade launchers stay out of the breach".
- **Cover wherever there is some** (playtest: "in general units should always seek cover if possible and available"):
  - waiting spots before a walk-in and beside a breach are picked in cover from the defence where the area has any;
  - in a field fight, a raider with a shot but in the open first steps to cover within 5 cells that keeps the shot;
  - stepping back from enemies who come too close prefers covered cells.

**Crew-served weapons** (playtest: "smaller static weapons like HMGs can be carried by raiders and placed closer as part
of a normal raid ... one of the raiders carries the gun and 1-2 the ammo, they stay together and deploy, the team
attacks when everything is ready"):
- Industrial and later assault raids of 8 or more bring one light crew-served gun (16 or more: two). It is a manned
  turret of up to 40 kg at or below the faction's tech level, from whatever the modlist has (HSK: M240B, AGS-17, ...).
- The gunner carries it packed; one or two bearers carry three magazines of its ammo.
- The team walks a covered route together, the gunner waiting for his bearers, to a post at 60-75 % of the gun's
  range: out of your fire, in cover, with a line of fire on your base. They set it up in 4 seconds and the gunner mans
  it. Only he stays at the gun: the bearers spread out into cover 4 to 8 cells beside and behind it, cover it, reload
  it from their packs, and take it over if the gunner falls. The gun is set up facing your base with
  the gunner behind it, and an idle gun turns toward the nearest colonist in range, or toward your base.
- The assault waits until every team still alive is firing, for at most 50 seconds.
- If the crew falls or the raid withdraws, the gun stays where it stands, unowned: loot.
- Part of the base of fire (a doctrine). Setting: "Crew-served weapons".

**Clear the breach by fire, then go in** (playtest: "better to be outside, cover the breach from cover and shoot inside
until there is no more enemy to shoot at, then slowly approach"): once a wall is open, nobody goes through while a
defender who isn't pinned (hunkering) still covers the gap. Gunners at the corner posts and on overwatch fire in;
whoever else waits within 8 cells fires too if he has a shot, or steps out of the line of fire through the gap. Shield
bearers still lead. At most 30 s, then in. From middling competence on.

**Snipers and machine guns hold overwatch before the breach** (playtest): from middling competence on (riflemen still
need a sharper command), they take covered positions facing where the breach will open, snipers at about 75 % of their
range (up to 49 cells), and cover the entrance while the wall comes down.

**Breach entry in waves** (playtest: "deadly funnel, all try to enter through the same breach at the same time"): every
raid, however dull, goes through an opening at most 3 at a time, about 4 s apart; the rest hold 6 cells back instead of
crowding the gap. While they wait for the wall to come down they stand 2+ cells apart (one blast took six
stackers waiting shoulder to shoulder). Inside they fan out left and right as before.

**Corner fire at the breach** (playtest): when a wall opens, gunners about to go in take the posts beside the hole on
their side of the wall (two per side) and lean out past the wall end to fire through the gap - RimWorld's and CE's
lean-out shot lines, with the wall covering them - before they go in (at most 10 s, at once when nobody inside is in
sight). Nobody stands in the hole itself. Setting: "Corner fire at the breach".

**Siege camp** (playtest):
- Raiders who besiege you and aren't building or manning a gun take posts in cover around the camp, facing your
  defenders, by role:
  - riflemen in the front arc;
  - machine guns on the flanks;
  - marksmen behind the camp centre;
  - melee close in front of the builders;
  - with 6 or more guards, one watching the rear.
  The posts turn with the threat when you try to flank. A guard moves to another covered spot when his cover stops
  working or he gets hit there, and fires from his post instead of chasing. Every siege does this; from middling
  competence the guards spread by role, and sharp ones turn with flanking defenders and keep a rear guard.
- Once the camp's own sandbags and barricades are finished, guards take post behind those on their side first.
- Our raids that turn to a siege set up camp on their side of your base, where it sees your nearest wall from within 80
  cells if there is such a spot, else about 75 cells out (vanilla: anywhere within 60 cells of where the raid stood,
  often far out of range and behind hills).
- **Direct-fire siege guns** (cannons, ordnance rifles, flak) stay inside the camp, at most 14 cells from its
  centre, so the camp's guards cover them: at a spot in range with a line of fire on your nearest wall, out of your
  fire if possible, else at the camp's front edge. Vanilla put them anywhere in the camp. Mortars and other guns that fire overhead are unchanged.
  With no one of yours in sight, explosive guns fire at your structures: turrets first, then the walls and doors
  nearest your defenders (vanilla and CE turrets only ever picked pawns unless they fire overhead). Machine guns, whose
  rounds do nothing to walls, take your animals in sight instead.
- **Forward observer:** CE scatters mortar fire beyond 75 cells or without sight of the target, unless a spotter has
  marked it. Vanilla sieges never spot, so their mortars fired almost at random. One guard with the best eye (a
  marksman first) now goes to a covered spot that sees what the siege's mortars are firing at, and marks it the way CE
  spotting does. The mark lasts 30 s and is renewed.
- Setting: "Siege camp: guards in cover, guns at range".

**Fixes**
- A raid that was winning inside (6 raiders against the last defender) let vanilla's "satisfied" exit go after 3,000
  ticks of assault and turned to kidnapping and looting under fire. The time and loss limits now release a raid only
  while it is not winning (it outnumbers the standing defenders 3:1 and took one down within the stall time); hard cap 3x.
- No One Left Behind compatibility: on the colony map, while a defender stands, raiders don't go for a downed comrade
  lying in the defenders' open fire (same rule as our medics and withdrawal carriers).
- A raid holding back from defenders holed up behind a funnel, with nothing to plunder, waited out the whole raid. It now
  leaves after the plunder idle time (planned withdrawal, or the vanilla way for dull raids).
- The siege mortar spotter never marked a target. It didn't see CE mortars at all, and once fixed it walked out to its
  post and back each time the mortar dropped its target between reloads. Now it keeps watching the last target for 15 s.

## 1.3.0 (2026-10-25)

- **Relation Based Trading 2.1.0** joins the release (`thelonetec.relationbasedtrading`, original mod by TheLoneTec,
  updated by Sonsalt; not covered by this repo's MIT license). Trader stock follows goodwill gradually instead of in
  fixed tech tiers: the most valuable item a faction sells grows from 150 silver at -75 to no limit at Ally (75);
  weapons, ammo and explosives only from 25 and counted 4x their price; quality from Normal up to Legendary; tech
  relative to the faction's own level. Settlement stock is trimmed when goodwill drops and regenerated after a rise of
  15. All limits are sliders in the mod settings. Also includes the 2.0.1 fixes (about 150 never-filtered items, mostly
  CE ammo; reliable stock updates after trades and with Dynamic Trade Interface). Tested in game with the full HSK list
  (214 mods): 88 automated checks pass and the mod logs no errors. Details in `Relation Based Trading/CHANGELOG.md`.
- README: Relation Based Trading section and credits.

## 1.2.0 (2026-10-25)

- **HSK Weapon Blueprints 0.1.0** joins the release (`sonsalt.hsk.weaponblueprints`, test release): Industrial and
  higher weapons have to be learned from a blueprint or by reverse engineering before they can be crafted. Blueprints
  come from traders, quest rewards, item stashes and ancient complexes; pawns study them while reading or as Research
  work. Workbench menus only list known weapons. New colony only. Tested in game with the full HSK list (219 mods): 97
  automated checks pass (gating, blueprint generation and distribution, reading and study work, reverse engineering
  odds, trading incl. Dynamic Trade Interface, save/load) and the mod logs no errors. Preview image and mod icon in the
  style of the other five. Source in `HSK Weapon Blueprints/Source/`.
- README: game version per mod (all six are for RimWorld 1.7 only).

## 1.1.0 (2026-10-25)

- **HSK Tactical AI 0.1.0** joins the release (test release, see below).
- New preview images and mod icons for all five mods (`About/Preview.png`, `About/ModIcon.png`): in-game scenes with a
  shared title frame. RimWorld shows the icon in the loading screen's mod summary and in Options > Mod settings.

## HSK Tactical AI 0.1.0 (2026-10-24)

First test release of **HSK Tactical AI** (`sonsalt.hsk.tacticalai`), a custom raid AI for HSK on RimWorld 1.7 with
Combat Extended. For the dev team to test; expect tuning changes. Every behaviour below has its own switch in the mod
settings. Tested on RimWorld 1.7 with HSK `1.7-super-unstable` and the full HSK modlist (208 mods).

**Planning the raid**
- **Threat map:** raiders know where your colonists and turrets can shoot (time-sliced line-of-sight map; overlay via
  the crosshair button in the bottom-right bar).
- **Assault planner:** gather out of sight, approach on two or more axes along covered routes, then attack together
  from several sides (start times staggered by route length, so the groups arrive at once).
- **Strength check:** an assault on a prepared position needs about 3:1 (force score: weapon, skill, armour, health).
  Weaker raids besiege, snipe from out of range, plunder or leave.
- **Killboxes and funnels:** raiders avoid killbox entrances and make their own way in. Inside the fight they don't
  follow defenders into narrow funnels; they throw a grenade in, hold the mouth and shoot whoever comes out.
- **Open ground:**
  - take a covered route if there is one;
  - otherwise rush only with 3:1 odds or behind a smoke screen, or send a flank group;
  - otherwise stay out of range and let marksmen and machine guns work;
  - after that, try another angle or a breach, then bound in by fire and movement at fair odds (1.5:1);
  - withdraw only when the attack is bound to fail.

**Breaching**
- **Raiders keep their loadout.** They breach with what they spawned with: launchers, thrown explosives, breach tools
  and grenades, fire against wooden walls (anyone can set it alight), tunnels through rock with their own tools. A raid
  with nothing that can open the wall besieges (if its faction can) or stands off, snipes and plunders.
- Several breach points at once, opened together; the method per wall is the best the raid's tech level and loadout
  allow.
- Optional **extra equipment** (setting, off by default) gives raiders breach gear for their tech level:
  - breach charges (industrial and up);
  - stick bombs (medieval);
  - breach axes (tribal, the bow goes in the pack);
  - mining charges and tools for tunnels;
  - some frag and smoke grenades;
  - masks and tox grenades for gas raids.
- Breach teams stack beside the wall under overwatch; shield bearers escort the breacher; carried smoke grenades go
  onto the opening.
- **Gas and burn-out:** defenders in a small enclosed room or bunker get the raid's tox grenades and fire through the
  breach (industrial and up).
- Grenades are lobbed over a single wall when there is no line of sight. Gas and fire grenades never count as
  breaching tools.
- A breach whose team has nothing left to open it with (a one-shot launcher spent) is given up at once, and the team
  joins an open breach. Raiders left without a weapon pick up a gun lying out of the defenders' fire, or plunder or
  hold back; they never assault with their fists.

**Combined arms**
- **Roles:** base of fire (machine guns, snipers) pins the defenders while the assault moves. The rest have roles too:
  - marksmen take exposed and dangerous targets;
  - overwatch covers the breach;
  - combat medics smoke, carry the wounded out of fire and tend them;
  - a raiding party plunders on large raids.
- **Shield wall:** ballistic-shield bearers lead, crouch between bounds and throw the grenades they carry once in range; gunners
  follow in their shadow. Shields last in a withdrawal.
- **Shield through the breach:** at an open breach the shield bearer throws first, if he carries a grenade. He throws
  from a covered spot beside the gap, as close to the defenders as he can reach. He waits beside the gap for the blast,
  then goes straight in and never stops in the gap. Nobody going in through that breach overtakes him (up to 900
  ticks). His followers stay in his shadow, and the rest fan out wide left and right of the opening.
- **Fire discipline** (CE aim and fire modes) by range and situation:
  - aimed single shots at long range;
  - aimed short bursts at medium range;
  - snap bursts or full auto up close;
  - machine guns fire short bursts at range;
  - one step down when ammo runs low.
- **Targets:** exposed (flanked) defenders first, then wounded, dangerous ones (MG, launcher, sniper) and focus fire.
  Flank positions and flank axes are preferred.
- **Combat micro:**
  - retreat to cover when outgunned;
  - evade incoming grenades, gas and fire;
  - duck into cover when aimed at;
  - melee raiders intercept defenders who attack their gunners, and come in from the side;
  - gunners step back from melee.

**Suppression and posture**
- **Realistic suppression** replaces CE's formula:
  - normal armour no longer stops the flinch (only armour that stops the round outright reduces it);
  - machine guns and automatic fire suppress more than single rifle shots, arrows less;
  - hand grenades suppress a lot, grenade and rocket launchers more;
  - suppression lingers a little longer than in CE (held 60 ticks after a near miss, then fading at half CE's rate).
- **Prone:** a fully suppressed raider without cover goes prone: a much smaller CE target, crawling at a quarter
  speed. He is drawn lying down (vanilla's crawl pose, weapon shown) with a "prone" label above him, so prone and
  downed raiders are easy to tell apart. Up again once the suppression ends.

**Raid goals**
- **Plunder instead of chasing:** raiders kill livestock, loot valuables, burn crops and wooden buildings and wreck
  valuable buildings (turrets, research benches, comms consoles, generators first), out of your fire, while the breach
  is prepared. They regroup for the go signal. They don't chase defenders into their corridors.
- **Finish the assault before leaving satisfied:** vanilla's "satisfied, leaving" waits while a planned assault is
  making progress. It fires once the assault stalls, has run a while, or the defenders are down. Damage from the
  raiders' own breach never counts.
- **Planned withdrawal** when the attack fails or ammunition runs low: shields form the rearguard and the wounded are
  carried out - except those lying in the defenders' fire without smoke over them (medics too: no rescues into the
  gun line).

**Raid memory**
- **Factions remember earlier raids**, saved with the game:
  - which approach failed (walk-in, breach, siege);
  - what downed their raiders (turrets, traps, explosions, melee, long-range fire);
  - how well armoured the colonists were.
  The memory fades by half in about two seasons.
- **Intel only through survivors:** a faction learns only from raiders who got off the map alive. Wipe a raid out
  and it learns nothing.
- **The next raid adapts its approach:** a walk-in that failed becomes a breach; a failed breach becomes a siege
  (factions that can).
- **The next raid adapts its loadout, within budget:** up to 30 % of its gunners swap gear against what hurt them.
  They take only weapons a pawn kind of the same raid carries, within their own weapon budget. Ammo is swapped, not
  added; medics and breachers keep their kit.

  | What hurt them | What they bring |
  |---|---|
  | turrets or a killbox | launchers; their carried frags become EMP grenades |
  | snipers | long rifles; half their grenades become smoke |
  | melee fighters | shotguns and SMGs |
  | heavily armoured colonists | armour-piercing ammo |
- **A message** tells the player when an adapted raid arrives ("... remember your turrets: this raid brings
  launchers"). Memory and loadout adaptation each have a switch.

**Performance:** the AI's own code costs about 0.02-0.09 ms per game tick (under 1 % of the tick time), measured up to a
10,000-point raid with 44 raiders. Under heavy load, its periodic checks run half as often.

**Compatibility:** works with Combat Extended, Smarter Raid AI (`pogo.ai`) and Enemy Self Preservation.
- **RunAndGun:** works too. Its "enable for AI" option makes every move order shoot on the move. For raiders under a
  plan, only riflemen and assault troops in the assault may do that; medics, breachers, shields, support fire,
  carriers and withdrawing raiders walk. Their shots on the move count for the AI.
- **Not with CAI 5000 or Raid Tactics:** they change the same raid AI, and this mod has its own raid memory.

Saves: raid plans are not saved (after a reload a raid plans anew); raid memory is.

**For testers:** `Source/HSKTacticalAI/AILab.cs` is a scripted test bench (scenarios, metrics). It is off unless a Lab
config file is present in the RimWorld config folder.

## 1.0.0 (2026-10-22)

First public release for RimWorld 1.7 / HSK `1.7-super-unstable`: Fortifications Rebalance, Outposts, Zero Research Start (with research gates), 1.7 Compatibility Fixes.
