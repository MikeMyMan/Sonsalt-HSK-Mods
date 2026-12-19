# Sonsalt's HSK mods

Eight mods for [Hardcore SK](https://github.com/HardcoreSK/Hardcore-SK) on RimWorld 1.6 (HSK `alpha` branch) and
RimWorld 1.7 (`1.7-super-unstable` branch). Each mod is one folder; copy the folders you want into your
`RimWorld\Mods` folder. The game loads the right build by itself.

| Mod | packageId | Game version | Needs |
|---|---|---|---|
| [HSK Tactical AI](#hsk-tactical-ai) (0.6, test release) | `sonsalt.hsk.tacticalai` | 1.6, 1.7 | HSK, Harmony (Combat Extended recommended) |
| [HSK Weapon Blueprints](#hsk-weapon-blueprints) (0.1, test release) | `sonsalt.hsk.weaponblueprints` | 1.6, 1.7 | Harmony; built for HSK and Combat Extended. New colony only |
| [HSK Chemical Warfare](#hsk-chemical-warfare) (0.2, test release) | `sonsalt.hsk.chemicalwarfare` | 1.7 | Harmony, PalverZ's Custom Gas Framework; built for HSK and Combat Extended. Replaces PalverZ's Gas Pack (not with it) |
| [Relation Based Trading](#relation-based-trading) (2.1, by TheLoneTec) | `thelonetec.relationbasedtrading` | 1.6, 1.7 (also contains 1.4-1.5 builds, untested) | Harmony |
| [HSK Fortifications Rebalance](#hsk-fortifications-rebalance) | `sonsalt.hsk.fortifications` | 1.6, 1.7 | HSK + Aoba's Fortifications - Medieval and/or - Industrial |
| [HSK Outposts](#hsk-outposts) | `sonsalt.hsk.outposts` | 1.6, 1.7 | HSK, Vanilla Expanded Framework, Vanilla Outposts Expanded (VOE: Additional Outposts optional) |
| [HSK Zero Research Start](#hsk-zero-research-start) | `sonsalt.hsk.zeroresearch` | 1.6, 1.7 | HSK |
| [HSK 1.7 Compatibility Fixes](#hsk-17-compatibility-fixes) | `sonsalt.hsk.compatfixes` | 1.6, 1.7 | HSK (each fix only acts if its target mod is active) |

**Status:**
- RimWorld 1.7.5041 (stable) with HSK `1.7-super-unstable` and 225 mods: every mod loads with zero errors from our mods.
- RimWorld 1.6.4871 with HSK `alpha` (1.6) and its full 163-mod list: every mod loads with zero errors from our mods.
  Tactical AI was run through the AI Lab scenarios, and Weapon Blueprints and Relation Based Trading through their test
  harnesses. That was in October; the 1.6 build of Tactical AI 0.4.1 and later compiles but has not been started in game.

- HSK Chemical Warfare: its in-game test (every gas on protected and unprotected pawns, animals, insects, mechs,
  buildings, plants and loot, every delivery method, pawns watched 24 hours after rescue) passes 288 of 288 checks on
  RimWorld 1.7.4990 with HSK and Combat Extended (223 mods). Not yet tested without HSK or without CE.

Gameplay testing is still light, and HSK 1.7 itself is a dev sandbox, so expect changes.

**Game version:** Tactical AI and Weapon Blueprints have one build per game version (`1.6/Assemblies` and
`1.7/Assemblies`); `LoadFolders.xml` picks the right one. The XML mods work on both HSK versions.
HSK Chemical Warfare is 1.7 only; its `LoadFolders.xml` picks the Combat Extended or the vanilla mortar shells.
Relation Based Trading also contains builds for 1.4 and 1.5: the 1.5 build compiles from the same source but has not
been tested in game, and the 1.4 build is the old 1.x version.

**Load order:** after HSK and after the mods each one patches (the `loadAfter` lists in About.xml handle this if you use
the game's auto-sort). Put the compatibility fixes near the end.

---

## HSK Tactical AI

A custom raid AI for HSK (0.6 is a test release for the dev team; see the [changelog](CHANGELOG.md) for the full list).
Raiders plan their attack instead of walking into your guns:
- they read where your guns can shoot (threat map) and avoid killboxes and funnels;
- they breach several walls at once with what they carry (launchers, explosives, tools, fire, tunnels), and a raid
  out to break in always brings the means of its tech level (breach axe, stick bombs, charges);
- they adapt when the situation changes: defenders who come out are fought where they are (from cover at each weapon's
  range, with flankers), a defence beaten in the field is stormed at once, the objective follows the defence;
- grenadiers lob explosive rounds over your walls, and bigger raids bring a crew-served gun (M240B, AGS ...) that a
  team carries, sets up near its full range and mans before the assault, and packs up (or wrecks) when the raid leaves;
- sieges camp as far out as their guns reach; tribal and medieval sieges get their supplies by pack animal, not drop pod;
- strength check: before the assault a raid weighs its strength against your defenders who can fight (drafted and
  armed colonists in full, undrafted and unarmed ones and far-off turrets in part) and attacks at about 1.6:1. A raid
  too weak for that holds out of reach, weighs the odds again every hour of game time and attacks when they turn. It
  withdraws when it is beaten in the fight or when that wait (15000 ticks) runs out;
- not every raid comes to take the colony: small raids scout from cover and leave, small saboteur raids set fires,
  kill livestock, pick off a colonist alone outside and leave before your defence turns out; big raids come to fight;
- they cross open ground only in cover, behind smoke, with 3:1 odds or by fire and movement;
- they fight as combined arms: base of fire, overwatch, shield bearers, medics, flanking, fire discipline by range;
  riflemen cover comrades who carry the wounded out of your fire, and raiders react when you step into sight;
- under realistic suppression they go prone (drawn lying down, labelled "prone");
- they plunder instead of chasing you through your corridors, and withdraw when the attack fails;
- targets of opportunity: a raid that meets little or no resistance presses on instead of leaving. It carries off or
  attacks colonists who are down, running or unarmed, kills your animals, goes after defenders holed up in rooms,
  wrecks your valuable buildings and loots last; a raid that came to hold at range, scout, sabotage or besiege attacks
  when it is strong enough. It still stays out of the fire of intact turrets and positions;
- factions remember earlier raids (through survivors and prisoners who got away) and adapt their approach, loadout and
  arrival (the quiet side, drop pods for spacers); beaten factions come back bigger, sometimes for revenge, and the raid
  letter says why;
- some assaults come for people (slavers grab a downed colonist and leave) and sharp commands run operations: hammer
  and anvil (a siege group shells while the rest waits) or an armoured spearhead;
- how smart a raid acts depends on its leader's intelligence and its faction's tech level (tactical competence): a
  sharp spacer commander uses every tactic and walks around your traps, a dull tribal chief walks into your killbox;
  losing the leader costs the raid its edge.

New in 0.5 and 0.6 (see the [changelog](CHANGELOG.md) for details):
- **Scouts:** scout parties can call in the main raid. They size it to what they saw (3:1, or 5:1 against a fortified
  base) and cap it at 1.5x the storyteller's raid points. Driven-off scouts call nobody.
- **Sieges:**
  - they dig in while they have rations and guns;
  - their guns are matched to tech level and counted by siege size: overhead and direct-fire guns, catapults only
    before mortars exist;
  - they assault once the defence is softened;
  - they wreck their guns when they leave.
- **Human waves:** low-tech and dull factions charge as human waves.
- **Reinforcements:** spacer raids are reinforced by drop pod while their commander lives.
- **Firing:** raiders fire on the move while closing in, and go prone when heavily suppressed.
- **Enemy mortars:** spotters mark what they see, and mortars fire at the marked targets. Under Combat Extended that is
  the difference between a 100-cell scatter and a few cells.
- **Faction bases defend themselves** when you attack them:
  - Defenders hold instead of charging out, and counterattack only when they are clearly stronger. They don't chase you
    across the map.
  - Defences depend on the kind of place: camps have no emplacements but a quick kit (mines, sandbags, guard animals), outposts a few guns, towns a reduced set, and only
    cities with 15+ defenders the full set.
  - Settlements are fortified by their size and tech level: crew-served guns behind their sandbags (ballistas and
    culverins for Medieval bases, MGs and AGS from Industrial), extra mortars, traps on the approaches. Medieval towns and cities
    have a stone wall with firing bays, a gate and archers behind it. Small outposts are
    often bare. Guns start loaded, with ammo beside them, and keep their crews.
  - Defenders take posts behind cover facing you, and fall back to hold their doors once you break in.
  - Industrial and later factions call reinforcements while the base's leader stands.
  - A lost base evacuates, and may burn itself and wreck its guns first.
  - The defence state is saved with the game.
- **Hidden traps:** enemy mines, IEDs and traps are not shown until one of your colonists spots one.
- **Quest and event sites:** their guards fight from cover behind mines and sandbags, and a hidden ambush there is laid out
  around you.
- **Caravan ambushes:** the enemy is in position before you arrive, in thirteen types from L-shaped to decoys, night
  ambushes and roadblocks with a toll. On a road it can be a manned checkpoint: pay silver, goods, an animal or a person, or
  fight your way through.
  A good scout can spot the ambush first. Raid a faction's place and it may come after your caravan on the way out.

Every behaviour has a switch in the mod settings (grouped in sections, with search, per-section reset and a master
switch that removes every patch); by default raiders only get HSK, Combat Extended or vanilla items. If an HSK or CE
update renames something the mod hooks, only that feature switches off, with one log line saying which. The threat map
overlay is the crosshair button in the bottom-right bar. Works with Combat Extended, Smarter Raid AI, Enemy Self Preservation and RunAndGun; not with CAI 5000 or Raid Tactics. Load after HSK and
Combat Extended.

**Reporting a problem.** Open the mod settings of HSK Tactical AI and press **Write support report** (best right after
the raid that went wrong, before you quit the game), then send the file `Player.log`. On Windows it is at
`%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log`; the game overwrites it at
the next start, so copy it first. The report holds the mod's version and settings, your related mods and what the last
20 raids did and why. The mod writes a few lines per raid to that log by default ("Log detail" in the settings: Off,
Summary, Detailed, Debug); leave it on Summary unless you are asked for more.

## HSK Weapon Blueprints

Weapons have to be learned before they can be crafted (0.1 is a test release; balance will change). Research no longer
unlocks every gun at once: each Industrial or higher weapon (guns, melee weapons, grenades) needs a **blueprint** or a
successful **reverse engineering** before its crafting bill appears. Unlocks are permanent and colony-wide. Workbench
menus only list the weapons you know, which keeps big weapon packs tidy.

- **Blueprints:** one per weapon, sold by traders (not by tribal traders) and found in quest rewards, item stashes and
  ancient complexes. Rarer and pricier for valuable and high-tech weapons. Pawns study them while reading for recreation
  or as Research work; Intellectual speeds this up. Study progress is shared by the colony; once a weapon is learned the
  blueprint can be sold.
- **Reverse engineering:** a "Reverse engineer weapon" bill at the benches that craft weapons. The chance comes from
  Crafting and Intellectual and is lower for high-tech weapons. Success teaches the weapon and uses it up; failure
  damages or destroys it.
- Works with weapon mods automatically, by tech level (116 weapons gated with the HSK list). Non-combat items such as
  fire extinguishers, flare guns and smoke grenades stay free.

**Start a new colony.** Adding it to an existing save locks every gated weapon in that save. Load after HSK and Combat
Extended.

## HSK Chemical Warfare

Chemical warfare on PalverZ's [Custom Gas Framework](https://steamcommunity.com/sharedfiles/filedetails/?id=3784051935)
(0.2 is a test release; balance will change). Nine weaponized gases plus a herbicide and a pesticide. Each does one
clear job, needs the right protective gear, has its own coloured cloud, and sits on a research tier that matches how
deadly and how advanced it is. RimWorld 1.7 only.

- **Gases:** deathbreath (down in under 2 s, dead in about 5), hexvein nerve agent (about 11 s, insects included),
  slumbercloud (asleep for hours, deadly only if left lying in it), barbsmoke (pain and burns through the skin),
  dreadspore (the violent go berserk, the rest flee), gear-rot (rots worn gear), scourge (acid: plants, loot and
  buildings; raiders path around it), aegis (friend-or-foe drones that cut only hostiles, some cuts reach the organs),
  cypherphage (stuns, blinds, melts down and sometimes hijacks mechanoids). Farm chemicals: **Agent Orange** clears
  grass, crops and brush in seconds; **Verminbane** kills rats and small insects in seconds, only sickens people, and
  its blood thinner bleeds a heavily dosed pawn out hours later unless treated.
- **Protection by route:** anything breathed is stopped completely by a gas mask; skin agents (barbsmoke) only by a
  chemical protection suit; hexvein and scourge's acid need both. Acid ignores ordinary clothes and armor.
- **Delayed and lasting harm:** deathbreath poisoning, scourge's pulmonary edema and verminbane's internal bleeding get
  worse for hours and kill unless a doctor treats them. Survivors can keep brain or heart scarring, nerve damage or a
  scarred lung.
- **Delivery:** every gas as canister, gas trap, vent and mortar shell (three also as trap implants); with Combat
  Extended also hand grenades, 40x46mm grenades and 81mm shells, made at HSK's heavy ammunition bench. Six research
  tiers, hung off HSK's chemistry, drugs and robotics research when HSK is loaded.
- **Switching from PalverZ's Gas Pack:** this mod uses the Gas Pack's item names. Remove the Gas Pack, add this mod,
  and the canisters, traps, vents, shells, implants and gas clouds in your colony carry over. The two are marked
  incompatible; don't run both.

Load after Custom Gas Framework, HSK and Combat Extended. Vile's Materials Science and New 130mm Rocket Missiles are
optional: with them the gases use chlorine, lye, isopropyl alcohol and white phosphorus, without them sulfur, chemfuel and
nitre from HSK. Tested: see Status above.

## Relation Based Trading

Faction trader stock follows your goodwill with that faction. Better relations unlock better goods: more expensive,
higher quality, more dangerous and more advanced. Original mod by **TheLoneTec**, updated by Sonsalt (2.0 for RimWorld
1.5-1.7, 2.1 with gradual limits). The packageId is unchanged, so existing saves keep working.

There are no fixed steps; every point of goodwill opens a little more (default settings):

| Goodwill | Most expensive item | Weapons, ammo, explosives | Best quality | Tech (relative to the faction) |
|---|---|---|---|---|
| below -75 | nothing for sale | | | |
| -75 | 150 silver | none | Normal | two levels below |
| -25 | ~530 | none | Good | one below |
| 0 | ~1,000 | none | Excellent | its own level |
| 25 | ~1,900 | up to ~470 silver | Masterwork | its own level |
| 50 | ~3,550 | up to ~890 silver | Masterwork (Legendary from 56) | one above |
| 75+ (Ally) | any | all | Legendary | one above, archotech from spacer factions |

- Weapons, ammo, explosives and weapon blueprints count four times their price against the value limit, so cheap
  weapons come first and the best ones only near Ally. Survival tools are work gear, not weapons.
- Better-quality items are lowered to the quality limit instead of being removed.
- Food, raw materials, animals and plants are always available. Orbital traders and traders without a faction are not
  filtered.
- When goodwill drops, settlement stock above the new limits is removed; when it rises by 15 or more, the stock is
  regenerated. Changes during an open trade window wait until it closes.
- Every limit is a slider in the mod settings, with a preview table. Safe to add to or remove from a running save.

See [its changelog](Relation%20Based%20Trading/CHANGELOG.md).

## HSK Fortifications Rebalance

Rebuilds Aoba's *Fortifications - Medieval* and *Fortifications - Industrial* to fit HSK's materials, research and
Combat Extended ammunition. The `Industrial` and `Medieval` parts each load only if that mod is active. AOBA.Framework is
not needed (its visual-only comps are stripped).

Design rules:
1. **No duplicates.** Anything HSK or Vile's already has is removed, and recipes point at the HSK item.
2. **HSK economy.** Turrets are built from a crate made at the heavy arms lathe (weapon parts, heavy/cannon components,
   bars, rubber) plus rugged metal, like HSK's own turrets. Cover uses HSK concrete, reinforced concrete and sand.
3. **HSK research.** The mods' own research tree is removed; every piece sits on an existing HSK project.
4. **HSK scale.** Turret HP 160-520 instead of 1,000-2,000. Cover HP close to HSK's barricades and embrasures.
5. **HSK/CE ammo only.** Guns use calibers HSK has (7.62x51, 20x102, 90 mm).

| Kept (rebalanced) | Research |
|---|---|
| Sandbag wall, tetrapod, tank trap, concrete barriers | Fortification III / Concrete I (+ Fortification IV) |
| Quad-mounted MG (7.62x51, suppression) | Heavy turrets II |
| Quad 20 mm flak emplacement (shielded) | Heavy turrets III |
| 90 mm anti-tank gun (was 76 mm, shielded) | Artillery II |
| Sandbag MG nest, concrete MG bunker (automated, 900 W) | Autoturrets I (+ Concrete I) |
| Castle wall, castle embrasure (cover 0.7), reinforced ditch, rock box | Fortification II / III, Siege engines |

Removed because HSK already has them: Industrial's concrete economy and concrete mixer, lathe, chemistry table,
generator, radio, antenna, hydrant, ENIAC, concrete floors, its own research tree, military sandbags, autocannons and AA
guns (use HSK Oerlikon/Vulcan), 37/128 mm guns, recoilless rifle, Nebelwerfer, howitzers and 60 mm mortar, artillery
spotter, leather/steel bunkers, Medieval's swivel gun (use Vile's). It also restores the HSK research links and floor
costs that Fortifications - Industrial overrides.

## HSK Outposts

Balances [Vanilla Outposts Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=2688941031) and, if active,
[VOE: Additional Outposts](https://steamcommunity.com/sharedfiles/filedetails/?id=2873841790) for HSK. Based on the HSK
patch in TheLoneTec's *Tec's Assorted Patches* (1.3-1.5), ported to 1.7 and extended.

- **Building outposts** costs *outpost construction materials* (crafting spot / fabrication bench: 100 planks, 100 stone
  blocks, 200 metal, 10 fasteners → 50 materials), plus kits for the artillery and science outposts, and needs minimum
  construction/cooking/other skills.
- **Food:** HSK and Vile's fine meals (HSK removes the Ideology meals VOE uses).
- **Mining** yields HSK ores by total mining skill (iron, coal, salt from 10 up to wolframite 40 and compacted machinery
  45) plus stone blocks, never finished steel or plasteel. **Logging** yields Vile's wood species.
- **Removed:** the production outpost (free components). **Reduced:** drilling (20 chemfuel per skill), trading
  (15 silver per skill), scavenging (every 40-80 days by team size).
- **Artillery outpost** shells: 120 Bomb, radius 2.5 (close to HSK's 81 mm HE instead of the weak vanilla mortar shell).
- **Additional Outposts:** build costs added; silver, drug, medicine and meal output roughly halved; mercenary pay and
  bank interest halved; their 12 outpost maps rebuilt with HSK/Vile's materials (cabin walls, cloth beds, plank furniture).
- `Settings/Mod_2023507013_OutpostsMod.xml` (optional): HSK values for the VEF outposts slider settings: pack-animal
  delivery instead of teleport, smaller border-post fines, lower church/prison/embassy/bank income. Copy it to
  `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Config\` if you have no outposts settings yet.

Outpost pawns with Combat Extended can be a weak spot in outpost battles; set them to auto-resolve in the VOE settings
if fights misbehave.

## HSK Zero Research Start

Start an HSK colony with **no research finished**.

- Scenarios **Lost Tribe (no research)** and **Crashlanded (no research)**.
- Player factions **new tribe (no research)** and **new arrivals (no research)** for your own scenarios
  (scenario editor → Player faction). They inherit from HSK's originals, so HSK updates carry over.
- First steps: build a primitive research table, then research *Basic knowledge of craft* and *Food Prep*.

**Research gates.** These buildings had no research at all and were buildable on day one. Each now needs the research
of its closest HSK peer (also in normal starts, where you usually have it already):

| Building | Now needs | Why |
|---|---|---|
| Spike trap (HSK deadfall) | Fortification II | medieval parts, mechanism and wire; same tier as sandbags |
| Bullets autoloader | Heavy turrets I | first turrets that use its calibers (M240B, M2 Browning) |
| Shells autoloader | Artillery I | first turrets that use its shells (81 mm mortar, 90 mm flak) |
| Illumination turret (Watcher 2.5) | Turrets I + Pistols II | first turret research; Pistols II unlocks flare ammo |
| Hand assembling workbench | Basic knowledge of craft | unlocks its core recipes (components, wires) |
| Active gas cleaning (Watcher 2.5) | Temperature control III + Drugs IV | same research as the vent; its fuel (activated carbon) needs Drugs IV |
| Rimatomics PPC, PPHC | Rimatomics | safety net: Rimatomics' own research (Energy Weapons, Hypercapacitors) still unlocks them |
| Rooftop rotary turbine vent | Temperature control III | it's a vent |
| Salt mine | Mining I | mining; other salt sources need research too |
| Silage pile | Animal husbandry II | silage at the butcher table/kitchen needs it |
| Leatherworker table | Apparel production I | nearly all its recipes need it |

Left open on purpose: the **plant processing bench**. Potatoes need no research, and with SeedsPlease it's the only
source of potato seeds.

## HSK 1.7 Compatibility Fixes

Small fixes for addons that throw errors on HSK 1.7. Each does nothing unless its mod is active, and each can go once
the upstream mod is fixed.

| Fix | Problem |
|---|---|
| ModularWeapons 2 + CE patch | hunting rifle's .338 Lapua magazine uses an ammo set HSK's CE doesn't have → 7.62x51 mm NATO |
| Elldar's Patches + Vile's Biomes | smoother terraforming adds 5 terraform options Vile's Biomes removes (570 errors) → dropped with Vile's Biomes |

---

## For modders: tools

Some XML is generated. Edit the generator, not the XML:

| Script | Generates |
|---|---|
| `tools/Build-FortifPatch.ps1` | everything in `HSK Fortifications Rebalance` (uses `tools/data/fortifications_deflist.tsv`) |
| `tools/Build-AOLayouts.ps1` | `HSK Outposts/AdditionalOutposts/Patches/AO_Layouts_HSK.xml` (reads the installed Additional Outposts; `-AdditionalOutposts <folder>`) |
| `tools/Build-ResearchGates.ps1` | `HSK Zero Research Start/Patches/HSK_ResearchGates.xml` (one line per building) |
| `tools/ChemicalWarfare/gen_defs.py` | the item, implant and shell XML in `HSK Chemical Warfare` (from `tools/ChemicalWarfare/gas_data.py`) |
| `tools/ChemicalWarfare/gen_sprites.py` | the item textures in `HSK Chemical Warfare/Common/Textures` (Python with Pillow and numpy) |
| `tools/Sync-ToGame.ps1` | mirrors the mod folders into your RimWorld `Mods` folder (`-ModsFolder <path>`) |

## Credits

- [Hardcore SK team](https://github.com/HardcoreSK/Hardcore-SK) for HSK.
- **TheLoneTec**: *Relation Based Trading* (original author) and the original HSK outposts design in *Tec's Assorted
  Patches*. **Lightwave** helped with the Relation Based Trading update.
- **Aoba**: *Fortifications - Medieval / Industrial*.
- **Oskar Potocki and the Vanilla Expanded team**: Vanilla Outposts Expanded and the framework.
- **MrHydralisk**: VOE: Additional Outposts.
- **Watcher**, **Elldar**, **kaitorisenkou**, **Vile**: the mods the compatibility fixes and gates touch.
- **PalverZ**: *Custom Gas Framework*, which HSK Chemical Warfare is built on (a separate download, not included), and
  *PalverZ's Gas Pack*, which HSK Chemical Warfare started as a rework of and now replaces.

No textures or assets from other mods are included in the mod files; the outpost items use HSK's own weapon-crate texture,
and HSK Chemical Warfare's item sprites are drawn by its own generator.
The preview images (`About/Preview.png`) are in-game screenshots of RimWorld with HSK; the icons (`About/ModIcon.png`) are
original artwork over those screenshots.

## License

[MIT](LICENSE). This covers the files in this repo except the `Relation Based Trading` folder: that is TheLoneTec's
mod with Sonsalt's update and is not covered by this license. The mods these patches change keep their own licenses
and are not included.
