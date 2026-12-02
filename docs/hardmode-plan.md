# Early Hardmode plan: from the Wall of Flesh to the mechanical bosses and Plantera

What the real playthrough (instance 0) does right after the Wall of Flesh ([bosses/wall-of-flesh.md](bosses/wall-of-flesh.md)).
Facts from terraria.wiki.gg (Classic, desktop 1.4.4); every recipe below was read from the game itself
(`list_recipes {name, craftable_only: false}` in test instance 2). Boss fights are measured in the engine
([bosses/destroyer.md](bosses/destroyer.md)). Nothing here says where anything is in the real world: every location is
found with fair vision in instance 0.

Character going in (see [gear-plan.md](gear-plan.md)): ranged (Musket, Platinum Bow, Unholy/Jester's/Wooden arrows),
200-400 life, Molten armour if the Hellstone plan is done, Nightmare Pickaxe (65) or Molten Pickaxe, a Corruption world.

Everything after the mechanical bosses, in order, with the missing capabilities: [bosses/roadmap.md](bosses/roadmap.md).

## TL;DR, in order

| # | What | Why / how |
|---|---|---|
| 1 | Loot the Wall: **Pwnhammer**, an emblem, its weapon | the Pwnhammer breaks altars; a **Ranger Emblem** is +15% ranged; **Clockwork Assault Rifle** (3-round bursts, uses bullets) is the WoF drop worth using |
| 2 | **Molten Pickaxe** (20 Hellstone Bars, Anvil) if not done | Cobalt/Palladium need pick power 100: the Nightmare Pickaxe (65) can't mine them |
| 3 | **Smash 3 altars**: `find {category: "valuable", name: "altar"}`, then `collect {x, y, allow_altar: true}` (Pwnhammer), one at a time, kill the **Wraiths** each may spawn | each altar adds one tier of ore to the world (round 1 Cobalt/Palladium, 2 Mythril/Orichalcum, 3 Adamantite/Titanium); later rounds repeat with less ore; report.reason names the ore |
| 4 | **Cobalt or Palladium** ore → bars (3 ore, Furnace) → **pickaxe/drill** + **Repeater** (Cobalt 10 bars / Palladium 12, Anvil) | the tier-1 pick mines Mythril/Orichalcum; the repeater is a big step over the Platinum Bow |
| 5 | **Mythril or Orichalcum** → bars (4 ore, Furnace) → **Mythril Anvil** (10 Mythril Bars) / **Orichalcum Anvil** (12) | every hardmode recipe below needs it ("Mythril Anvil" in the game's recipe = either) |
| 6 | **Adamantite or Titanium**: needs the tier-2 pick (Mythril Pickaxe 150 / Orichalcum); **Adamantite/Titanium Forge** = **a Hellforge item** + 30 ore (Mythril Anvil); bars 4 ore | the best pre-mech armour: Titanium ranged set 49 defense, Adamantite 36 (engine). The Hellforge comes from an Underworld ruin: `mine {x, y, allow_station: true}` then `pick_up_items` (pick power 65 down there) |
| 7 | **Armour**: ranged helmet (Mask/Hat) + breastplate + leggings of the best tier | Cobalt 23, Mythril 27, Palladium 32, Adamantite 36, Titanium 49 defense (engine, set bonus included) |
| 8 | **Souls of Night** (and Light) from underground Corruption (Hallow) enemies, hardmode | the summons; Soul of Night also Demon Wings |
| 9 | **Daedalus Stormbow** (Hallowed Mimic, 1 in 5) if one shows up | the fastest Destroyer weapon; not required: the real kit's plan is a Titanium Repeater + Unholy Arrows (Arms Dealer, 40 copper in Hardmode) + potion buffs on sky rows 50+ tiles above the ground ([bosses/destroyer.md](bosses/destroyer.md)) |
| 10 | **Wings**: **Fairy Wings** (20 Soul of Flight + 99 Pixie Dust; Angel/Demon = 10 Feather + 20 Soul of Flight + 15 Soul of Light/Night), Mythril Anvil; Souls of Flight from Wyverns on a sky floor at night | mobility: the Twins lost every fight on foot; [the route below](#wings-boots-hallowed-and-chlorophyte-gear-the-route) (sky staircase, Wyvern farm, Goblin Army for Rocket Boots) |
| 11 | **Greater Healing Potions** (3 Bottled Water + 3 Pixie Dust + 1 Crystal Shard → 3, at a Bottle; Hallow) | 150 instead of 100 per potion, the same one-a-minute sickness |
| 12 | **The Destroyer** (Mechanical Worm), then **the Twins** (Mechanical Eye), then **Skeletron Prime** (Mechanical Skull) | below |
| 13 | **Plantera** (break a Plantera's Bulb in the Underground Jungle, after all three) | dig a 160x22+ room beside the bulb, no platform rows, kite 28: [bosses/plantera.md](bosses/plantera.md) |

## What changes after the Wall of Flesh

- **Hardmode starts**: the game generates two diagonal stripes (Hallow and Corruption, a V from the surface to the
  Underworld). Corruption and Hallow spread faster from now on (slower again after Plantera). Pre-Hardmode materials stay
  useful: Rotten Chunks (Mechanical Worm), Lenses (Mechanical Eye), Bones (Mechanical Skull).
- **Altars**: only the Pwnhammer (hammer power 80) breaks Demon/Crimson Altars. Each smashed altar adds ore veins of
  one tier and spawns 1-2 **Wraiths** (any time of day); don't smash the next one while Wraiths are around. Desktop
  1.4.4 no longer converts a stone block to Corruption/Hallow when an altar breaks. Smashing an altar also makes the
  mechanical bosses possible as natural night events (~10% a night until each was killed once).
- **Ores** (pick power): Cobalt/Palladium 100 (Molten Pickaxe), Mythril/Orichalcum 110 (Cobalt/Palladium pick),
  Adamantite/Titanium 150 (Mythril/Orichalcum pick). Hallowed Bars only drop from the mechanical bosses.
- **Enemies**: much more life, defense and damage everywhere except the Underworld and the Dungeon (until a mechanical
  boss / Plantera). New: Wraiths, Possessed Armor, Werewolves (night), Pixies/Unicorns/Gastropods (Hallow surface),
  Clingers/Cursed Hammers/World Feeders (Corruption), Wyverns/Harpies (sky), Mimics (and biome Mimics) in caves.
  Auto-defend still decides by sight and distance; expect longer fights and more potions while mining.
- **NPCs**: the Wizard (found bound in caverns), the Steampunker after the first mechanical boss, the Pirate later.
- **Life Fruit** (+5 max life, in the Underground Jungle) only after the first mechanical boss: 400 is the cap until then.

## Gear route for this ranged character

1. **Weapons** (each step roughly doubles the damage on a boss):
   - WoF drop: **Clockwork Assault Rifle** (bullets, bursts) if it dropped; the Musket's Musket Balls work in it.
   - **Cobalt/Palladium Repeater** (10/12 bars, Anvil) → **Mythril/Orichalcum Repeater** (10/12, Mythril Anvil) →
     **Adamantite/Titanium Repeater** (12/13, Mythril Anvil). Repeaters fire arrows: Unholy (pierce, Worm Tooth),
     Jester's (pierce, Fallen Star), Cursed (150 + 1 Cursed Flame, Mythril Anvil), Ichor (Crimson only), Holy (200 +
     3 Pixie Dust + 1 Unicorn Horn, Mythril Anvil).
   - **Daedalus Stormbow**: arrows rain from the sky above the cursor (2-4 per shot for one arrow). Only from Hallowed
     Mimics: a 1/5 drop. The fastest Destroyer weapon (~3 min kills, works from a stone box), but not needed: the
     **Adamantite/Titanium Repeater** with piercing (Unholy) or exploding (Hellfire) arrows and all potion buffs
     won 3 of 3 in the open ([bosses/destroyer.md](bosses/destroyer.md)). Wooden Arrows don't pierce: half the boss.
   - **Hellfire Arrows** (100 Wooden Arrows + 1 Hellstone Bar, Anvil): the cheap bulk ammo for it (a kill takes
     600-900 arrows; Unholy costs a Worm Tooth per 5).
   - **Megashark** = Minishark + Illegal Gun Parts + 5 Shark Fin + 20 Soul of Might (Mythril Anvil): needs the
     Destroyer's souls; the best gun until Plantera. Minishark and Illegal Gun Parts from the Arms Dealer.
   - Later: Hallowed Repeater (12 Hallowed Bars).
2. **Armour**: the ranged headpiece of the best tier (Cobalt Mask 10 bars, Palladium Mask 12, Mythril Hat 10,
   Orichalcum Mask 12, Adamantite Mask 12, Titanium Mask 13; breastplate/leggings e.g. Cobalt 20/15, Palladium 24/18,
   Titanium 26/20). Engine defense with the set bonus: Cobalt 23, Mythril 27, Palladium 32, Adamantite 36,
   **Titanium 49** (vs ~25 for Molten). Frost Breastplate (20 Titanium/Adamantite Bars + Frost Core) is a ranged option later.
3. **Accessories**: Ranger Emblem (WoF), Magic Quiver (Skeleton Archers, arrows +10%), Cross Necklace and Philosopher's
   Stone (Mimics), Hermes/Lightning Boots, wings as soon as Soul of Flight is farmed.
4. **Potions**: Greater Healing (above), Ironskin, Regeneration, Endurance (Armored Cavefish + Blinkroot), Archery (Lens
   + Daybloom), Swiftness, Lifeforce (Prismite fish). All at a Bottle/Alchemy Table, all `craft` + `use_item`.

## Mechanical bosses

All three are night bosses: summon after dusk (7:30 PM), they leave at dawn (4:30 AM) or when every player dies.
Summons are crafted at a **Mythril/Orichalcum Anvil** (game recipes):

| Boss | Summon | Recipe | Classic life | Drops |
|---|---|---|---|---|
| **The Destroyer** | Mechanical Worm | 6 Rotten Chunk (or 6 Vertebra) + 5 Iron/Lead Bar + 6 Soul of Night | 80000 over 82 segments | 25-40 Soul of Might, 15-30 Hallowed Bar, 5-15 Greater Healing |
| **The Twins** | Mechanical Eye | 3 Lens + 5 Iron/Lead Bar + 6 Soul of Light | Retinazer 20000 + Spazmatism 23000 | 25-40 Soul of Sight, 15-30 Hallowed Bar |
| **Skeletron Prime** | Mechanical Skull | 30 Bone + 5 Iron/Lead Bar + 3 Soul of Light + 3 Soul of Night | 28000 + 4 arms | 25-40 Soul of Fright, 15-30 Hallowed Bar |

**Order: the Destroyer first.** It is the usual first mechanical boss for ranged players: one big slow-to-turn target
that piercing arrows shred (no wings needed: the Twins lost every fight on foot), and its Souls of Might make the Megashark. Then the Twins (two fast eyes,
two phases: needs mobility), then Skeletron Prime (a spinning head plus four arms; dangerous at close range). The
Hallowed Bars from the first kill give Hallowed armour/Repeater, which makes the next two easier.

Readiness from the engine benchmarks:

- **The Destroyer** ([bosses/destroyer.md](bosses/destroyer.md), real kit at the real window, 2026-12): the arena must
  hang **50+ tiles above the ground** (rows ~13 above it lost every fight); a **Titanium Repeater** (13 Titanium Bars)
  with **Unholy Arrows bought from the Arms Dealer** (~1100 a fight) and **Ironskin + Regeneration + Endurance +
  Archery** won 5 of 5 summoned at 7:30 PM (~7.4 min); the Cobalt Repeater survives the night but leaves it at 10-25%.
  Without Regeneration every fight died; Musket, Laser Rifle, Hel-Fire, Platinum Bow too weak. With a Daedalus Stormbow: the stone sky box (`shelter {mode:
  "box"}`).
- **The Twins** ([bosses/twins.md](bosses/twins.md)): on foot they lost every fight (their dashes are 4x the run
  speed); with **wings** + Lightning Boots, Hallowed armour, 500 life and `kite keep_distance 28,
  target_part spazmatism_first` they won 7 of 9 (the dodges fly, [flight.md](flight.md)). So: wings before the Twins.
- **Skeletron Prime** ([bosses/skeletron-prime.md](bosses/skeletron-prime.md)): with the Twins' kit and
  `kite keep_distance 28, target_part hands_first` no deaths in the benchmarks (~7 min a fight: summon at dusk).

## After the mechanical bosses: Plantera

Once all three are dead, Plantera's Bulbs grow on Jungle Grass in the Underground Jungle (one about every half day).
Breaking one (`collect {x, y, allow_boss_summon: true}`) summons Plantera; she enrages outside the Underground Jungle.
**Plantera** ([bosses/plantera.md](bosses/plantera.md)): with the Twins' kit (Hallowed armour, wings + Lightning
Boots, 500 life, Megashark + Crystal Bullets, Greater Healing Potions, buffs) in a room dug **160 wide and 22-30 tall
with no platform rows**, `strategy "kite", keep_distance 28` won 9 of 9 (2.5-3.5 min); the usual 14-tall tunnel lost 20
of 21. Ranger Emblem + Cross Necklace + Philosopher's Stone and a Heart Lantern + Campfire halve the damage taken.
Her drops open the Jungle Temple (Temple Key → Golem) and Chlorophyte gear.

## Wings, boots, Hallowed and Chlorophyte gear: the route

What the Twins, Skeletron Prime and Plantera benchmarks assumed (wings + Lightning Boots, Hallowed armour, Megashark +
Crystal Bullets, 500 life) and how the character gets it fairly. Recipes read from the game (`list_recipes {name,
craftable_only: false}`, test instance 1); drop facts from terraria.wiki.gg (Classic, 1.4.4); fights and farms measured
in test instance 1 with scenarios 77-82 (terrain built from scratch in the sky or in a cleared box; nothing of the copy's
terrain was used). Every number below is engine-measured unless marked "wiki".

### Recipes (read from the game)

| Item | Recipe | Station |
|---|---|---|
| **Angel Wings** / **Demon Wings** | 10 Feather + 20 Soul of Flight + 15 Soul of Light / Night | Mythril Anvil |
| **Fairy Wings** | 20 Soul of Flight + 99 Pixie Dust | Mythril Anvil |
| Harpy Wings | 20 Soul of Flight + 1 Giant Harpy Feather (Harpies in hardmode, 0.67%, wiki) | Mythril Anvil |
| Spectre Boots | Hermes Boots (or Flurry / Sailfish / Dunerider Boots) + Rocket Boots | Tinkerer's Workshop |
| Lightning Boots | Spectre Boots + Anklet of the Wind + Aglet | Tinkerer's Workshop |
| Frostspark Boots | Lightning Boots + Ice Skates | Tinkerer's Workshop |
| Goblin Battle Standard | 10 Tattered Cloth + 5 wood (starts a Goblin Army) | Loom |
| Hallowed Repeater | 12 Hallowed Bar | Mythril Anvil |
| Hallowed Helmet (ranged; the Mask is melee), Plate Mail, Greaves | 12, 24, 18 Hallowed Bar (54 for the set) | Mythril Anvil |
| **Pickaxe Axe** / **Drax** | 18 Hallowed Bar + 1 Soul of Fright + 1 Soul of Might + 1 Soul of Sight | Mythril Anvil |
| Chlorophyte Bar | 5 Chlorophyte Ore | Adamantite Forge |
| Chlorophyte Bullet | 60 Musket Ball + 1 Chlorophyte Bar → 60 | Mythril Anvil |
| Chlorophyte Arrow | 1 Chlorophyte Bar → 150 | Mythril Anvil |
| Chlorophyte Shotbow / Pickaxe / Helmet | 12 / 18 / 12 Chlorophyte Bar | Mythril Anvil |
| **Megashark** | Minishark + Illegal Gun Parts + 5 Shark Fin + 20 Soul of Might | Mythril Anvil |
| Crystal Bullet | 100 Musket Ball + 1 Crystal Shard → 100 | Mythril Anvil |
| Greater Healing Potion | 3 Bottled Water + 3 Pixie Dust + 1 Crystal Shard → 3 | Bottle |
| Avenger Emblem | Ranger (any) Emblem + 5 Soul of Might + 5 Sight + 5 Fright | Tinkerer's Workshop |

No recipe (found or bought): Hermes Boots (Gold Chests underground/cavern ~13-17%, wiki), Aglet (surface chests 9%),
Anklet of the Wind (Ivy Chests in the Underground Jungle 22%), **Rocket Boots** (Goblin Tinkerer, 5 gold),
Tinkerer's Workshop (Goblin Tinkerer), Minishark (Arms Dealer 35 gold), Illegal Gun Parts (Arms Dealer, night,
20 gold), Shark Fin (Sharks in the Ocean, 95%), Hallowed Bar (only the mechanical bosses, 15-30 each).

Wing stats (wiki; the mod reads the real values from the game, [flight.md](flight.md)): Angel/Demon 1.67 s of flight,
32 mph; **Fairy and Harpy 2.17 s, 35 mph** (better than Angel/Demon); Fledgling 0.42 s (Skyware chests, pre-hardmode).

**Which wings first: Fairy Wings.** They need no Feathers and no Souls of Light/Night, only 99 Pixie Dust (Pixies on
the surface Hallow by day, wiki: common) plus the 20 Souls of Flight every wing needs, and they fly longer than Angel
Wings. Pixie Dust is needed anyway for Greater Healing Potions. Angel/Demon Wings are the fallback when the Hallow is
hard to reach (Feathers came at ~5-8 per 5 minutes in the sky farm, Souls of Light/Night from the cavern farm below).

### Souls of Flight: Wyverns in the sky

Wyverns spawn only in hardmode at sky height (above 0.35 x worldSurface; ~227 on the large world) and away from town
NPCs; 4000 life over 15 segments (head contact 80, body 40), they fly through blocks at ~2x the Hermes Boots' speed and
always drop 5-10 Souls of Flight **at the head** (wiki).

What the mod does (new in this round):

- `attack` (any non-boss target) now dodges every other visible hostile within 16 tiles and the hostile shots coming in,
  not only its target (before, a Wyvern's other 14 segments, a Harpy flock or a Goblin crowd were invisible to the
  plain attack's evasion; auto-defend already saw them).
- **Worm enemies** (segments sharing the head's life: Wyverns, Bone Serpents, Diggers ...): picking any segment targets
  the head; each shot goes at the segment worth most (defense, distance, neighbours for piercing arrows) and is led by
  the segment's motion seen from its positions (body segments report no velocity; also used by auto-defend's forecast).
- `attack`'s result has `dropsAt: [{name, x, y}]`: where kills were seen dying. A Wyvern's souls fell 30-50 tiles from
  the segment shot and ~20 tiles up; `pick_up_items` from the player's spot (radius ≤ 40) missed them until the
  player walked under the spot.

Benchmark 77 (one spawned Wyvern on a 320-wide stone floor at y 215, natural Harpy spawns, 400 life, Hermes Boots,
Adamantite Repeater, `attack {target: "all", radius: 40, heal_below: 0.5, retreat_below: 0}`, 3 runs each; every
surviving run killed the Wyvern):

| Variant | Deaths | Fight s | Damage | Hits | Potions |
|---|---|---|---|---|---|
| Adamantite, auto, Unholy Arrows, Healing Potions | 0 | 14-21 | 378 | 9 | 0.3 |
| Adamantite, kite 15, Unholy | 0 | 21-24 | 319 | 8 | 0.7 |
| Adamantite, auto, Jester's Arrows | **2** | 16-23 | 389 | 10 | 0.3 |
| Adamantite, auto, Wooden Arrows | **3** | (died) | 531 | 14 | 1.0 |
| Titanium, auto, Unholy | 0 | | 321 | 8 | 0.3 |
| Adamantite + Ironskin/Regeneration/Endurance, Greater Healing, heal 0.6, auto, Unholy | 0 | 13-17 | 262 | 8 | 0.3 |
| Titanium + the same buffs, auto, Unholy | 0 | 18-33 | 296 | 12 | 0.7 |
| Adamantite + buffs, **hold**, Unholy | 0 | 13-178 | 302 | 31 | 0.3 (one run stood 3 min in a Harpy flock: 55 Harpy hits) |

- **Kill it fast, don't try to outrun it**: it is twice as fast as the player; dodges started 1-2 times a fight and the
  hits (60-75 from the head) come anyway. Unholy Arrows (piercing: one arrow hits several segments) killed it in ~12 s
  (~30 arrows); Wooden Arrows lost every fight, Jester's 2 of 3.
- With the buffs and Greater Healing Potions a Wyvern costs ~250 life: fine at 400 life with heal_below 0.6.
- `kite` and `hold` are not better than auto (hold stands still in Harpy flocks).

Benchmark 78 (the farm: idle 5 game minutes on that floor, natural spawns, auto-defend with the Adamantite Repeater and
Unholy Arrows only, Ironskin + Regeneration + Endurance, Greater Healing at 0.6, then `pick_up_items {radius: 40}`):

| Time | Deaths | Damage | Hits | Potions | Kills | Feathers | Souls of Flight |
|---|---|---|---|---|---|---|---|
| noon | 0 | 483 | 20 | 1.3 | 15 | 5.0 | 3.0 |
| night (22:00) | 0 | 706 | 29 | 2.0 | 22 | 8.3 | 13.3 |

- **Farm at night**: more Harpies (the cap is 10 at night vs 7 by day, wiki) and Wyverns: ~13 Souls of Flight and ~8
  Feathers per 5 minutes. 20 souls ≈ 8-10 minutes of night; 10 Feathers ≈ 6 minutes. Some souls were left 40+ tiles
  away (`pick_up_items` radius) in a few runs: walk under each `dropsAt` spot.
- Harpy feathers (projectiles) were most hits by number, Wyverns most damage.

### Getting up there without wings (benchmark 81)

The floor must be at sky height (y below 0.35 x worldSurface; with y ≥ ~210 on the large world gravity is still normal:
the low-gravity band starts higher). From a surface-height floor `build_platforms` with `rows` and `spacing 45` gives
each upper row a support column from the row below (max 50), so two calls climb ~360 tiles (~400 Wood Platforms):
a staircase of short rows works where one tall column doesn't (a support column is only built as high as the player
can reach from the row below: a single 45-tall column stalled after 7 tiles). Engine (scenario 81, pass, ~210 game s,
~850 Wood Platforms): from the floor at y F (surface), X = a clear column:

```json
build_platforms {"x1": X, "x2": X+5, "y": F, "rows": 20, "spacing": 5}
build_platforms {"x1": X, "x2": X+5, "y": F-95, "rows": 20, "spacing": 5}
build_platforms {"x1": X, "x2": X+5, "y": F-190, "rows": 20, "spacing": 5}
build_platforms {"x1": X, "x2": X+5, "y": F-285, "rows": 16, "spacing": 5}
build_platforms {"x1": X+6, "x2": X+105, "y": F-360}
```

(each call starts on the previous call's top row; the last is the 100-wide arena floor; repeat it for a wider one.)
`get_state` biome reads `space` once the player is at sky height. Fair: the player builds it with real placement and
sees what it builds. Do it far from town (town NPCs within ~240x150 tiles block Wyvern spawns, wiki).

### Souls of Light / Night (only for Angel/Demon Wings and the mechanical summons)

1 in 5 from most enemies killed in the cavern layer (or the Underworld) while the player is in the Hallow (Light) or
Corruption (Night), hardmode (wiki; not from statue spawns, bosses' minions or the small slimes). Benchmark 80: idle
5 game minutes with auto-defend in a lit 140x14 tunnel inside a 260x120 box of Ebonstone / Pearlstone 400 tiles below
the surface layer (cavern layer), Adamantite kit, 400 life, Ironskin/Regeneration/Endurance, Greater Healing at 0.6:

| Biome | Runs | Deaths | Damage | Hits | Kills | Souls | Other drops |
|---|---|---|---|---|---|---|---|
| Corruption | 3 | **2** | 977 | 27 | 79 | Soul of Night 3.0 (0, 3, 6) | Cursed Flame 3 |
| Hallow | 2 (1 setup timeout) | **2** | 453 | 10 | 31 | 0 | (the biome probably didn't register: no Hallow enemy in the hit list; Skeleton Archers' Flaming Arrows killed the player) |

- Slow and deadly with the early-hardmode kit: World Feeders' Vile Spit (spit counts as a kill but drops nothing),
  Cursed Flames, Corrupt Mimics; ~1 soul a minute at best. Another reason for **Fairy Wings** (no Souls of
  Light/Night). The Mechanical Worm needs 6 Souls of Night, the Eye 6 Light, the Skull 3 + 3: farm those in short
  trips with the Titanium kit, picking up after every fight (`pick_up_items`; one run left 48 items in reach of a 20 s
  pick-up).
- A first version (220 below the surface layer: not yet the cavern layer) got 97 kills and no soul; one with Pearlstone
  Brick background walls got no spawns at all (player-placed walls stop natural spawns).

### Lightning Boots and the Goblin Army

Lightning Boots = Spectre Boots (Hermes Boots + **Rocket Boots**) + Anklet of the Wind + Aglet at a **Tinkerer's
Workshop**. Rocket Boots and the Workshop are sold only by the **Goblin Tinkerer**, who appears bound in the cavern
layer once a Goblin Army has been beaten (`find {category: "npc", name: "Goblin"}` while exploring caves, then
`talk_to_npc` frees him; he moves into a free house: `check_housing` / `build_house`). He also reforges and sells the
Toolbelt; his Workshop combines most accessories. Hermes Boots: Gold Chests (underground/cavern), Aglet: surface chests,
Anklet of the Wind: Ivy Chests in the Underground Jungle (`loot_chest`); Spectre Boots alone already give the sprint +
rocket flight, Lightning Boots add speed. Until then: Hermes Boots (the benchmarks above used them).

The Goblin Army (wiki for the rules; the pages of the Goblin Army and the Tinkerer couldn't be fetched this round, so
these are the commonly known Classic facts): it comes by day after a Shadow Orb / Crimson Heart was broken (or from a
Goblin Battle Standard), marches to the world spawn and spawns its goblins on the surface around players near it until
its points are killed (120 points on this world: get_state's worldEvents shows `goblin army (N% left)`, the progress
bar). It doesn't time out. Classic pre-hardmode: Peons, Thieves, Warriors (melee), Archers (arrows), Sorcerers (teleport
next to the player, Chaos Balls); in hardmode also Goblin Summoners / Warlocks (Shadowflame Apparitions that fly
through blocks). Drops: Tattered Cloth, Spiky Balls, Harpoon (rare).

Benchmark 79 (`attack` rounds; `dev_setup invasion: "goblin army"`: an army that has already reached the world spawn; a 600-wide stone
floor in the sky above it; 6 rounds of `attack {target: "all", radius: 40, heal_below: 0.5, retreat_below: 0}` (60 s)
with 8 s waits in between (auto-defend on), ~6.5 game minutes; 3 runs each; "left %" = the army's points left at the
end, 0 = beaten; perch = a 31-wide platform row 10 tiles above the floor):

| Variant | Deaths | Beaten | Left % | Hits | Main hitters |
|---|---|---|---|---|---|
| real pre-HM kit (Wood Helmet, Ancient Shadow, 300 life, Lesser Healing, Ironskin): Platinum Bow + Unholy, floor, auto | 1 | 0 | 47 | 38 | Archer arrows, Thieves, Chaos Balls |
| the same, kite 15 | **3** | 0 | 53 | 59 | |
| the same, Musket, auto | 1 | 0 | 51 | 85 | melee goblins (the Musket kills too slowly) |
| the same, bow on the perch, hold | 2 | 0 | 56 | 57 | arrows and Chaos Balls (they reach the perch) |
| the same, bow, floor, auto, **5 town NPCs** next to the player | **0** | 1 | 16 | 32 | arrows only |
| Molten armour + Molten Fury + Hellfire Arrows, 400 life, Healing Potions, Ironskin/Regeneration/Endurance, auto | **0** | **2** | 16 | 52 | |
| post-WoF: Adamantite + Repeater + Unholy, 400 life, Greater Healing, hardmode (Summoners), floor, auto | 1 | 0 | 35 | 77 | Thieves, Shadowflame Apparitions |
| post-WoF, perch, hold | **3** | 0 | 68 | 65 | |
| post-WoF Titanium + buffs, Greater Healing, heal 0.6, floor, auto | **0** | **2** | 11 | 67 | |

Benchmark 79-defend (the same army and arena, but the character only **stands its ground with auto-defend**: `wait
{"seconds": 60}` x 6, auto-defend on with the chosen weapon, quick heal 0.5; 3 runs each):

| Variant | Deaths | Beaten | Left % | Hits | Kills |
|---|---|---|---|---|---|
| real pre-HM kit, Platinum Bow + Unholy | **3** | 0 | 51 | 48 | 66 |
| real pre-HM kit, Musket | **3** | 0 | 75 | 36 | 32 |
| real pre-HM kit, bow + Unholy, **5 town NPCs** beside it | **0** | **3** | 0 | 24 | 62 |
| Molten armour + Molten Fury + Hellfire, 400 life, Ironskin/Regeneration/Endurance | **0** | **3** | 0 | 22 | 87 |
| post-WoF Adamantite + Repeater + Unholy, 400 life (hardmode: Summoners) | **0** | **3** | 0 | 31 | 97 |

**The strategy** (what won):

1. **Stand your ground and let auto-defend fight** (`set_reflexes {"auto_defend": true, "weapon": ..., "ammo":
   "Unholy Arrow", "quick_heal_threshold": 0.5}`, then `wait {"seconds": 60}` again and again while `get_state`'s
   worldEvents lists `goblin army (N% left)`): auto-defend shoots the threat that will be nearest soonest and only
   steps out of predicted contact; `attack {target: "all"}` walks toward each next goblin, into the crowd (with the
   same kits: 3 of 18 such runs beat the army, 11 died; standing: 9 of 9 with the gear below). An army took ~6 game
   minutes.
2. **Gear for it**: Molten armour + Molten Fury (Hellfire Arrows) at 400 life with Ironskin, Regeneration and
   Endurance (pre-hardmode), or the Adamantite/Titanium kit in hardmode: no deaths, ~100 damage taken.
3. **With the real pre-hardmode kit** (300 life, ~15 defense): only **in town** (5 town NPCs fighting beside the
   player: 3 of 3 beaten, no deaths; alone: 0 of 3, every run died, mostly to Goblin Archers' arrows). Stand on flat
   ground among the houses, not in one (NPC houses are protected).
4. **Not**: kite (runs into the next group: 3 of 3 deaths), a platform perch (Archers' arrows and Chaos Balls reach it
   and Sorcerers teleport onto it: 5 of 6 deaths), the Musket (too slow for a crowd).
5. Seen in the copy: the army spawned around the player wherever it stood on the surface (also at a bed ~1000 tiles
   from the world spawn) and killed it again on every respawn there (the instance-0 death loop). Before a fight, put
   the coins in a chest or Piggy Bank (a death drops half of them); if the bed is outside town, sleep in a bed in town
   first (`use_bed`) so a respawn lands among the NPCs.
6. Afterwards `pick_up_items` (Tattered Cloth: 10 + 5 wood at a Loom make a Goblin Battle Standard for another army),
   and find the **Goblin Tinkerer** bound in the cavern layer (`explore_caves`, `find {"category": "npc", "name":
   "Goblin"}`, `talk_to_npc` to free him).

### Spawn-camped at a bed in a town house (benchmark 79-goblin-army-spawn-house)

The scene: a valid house in the sky over the world spawn (bed spawn set with `use_bed`; everything within 20 tiles of
the bed is protected: no building), the army already there, 6 Thieves + 2 Peons + a Warrior at the door, 4 Archers + a
Sorcerer on the other side (two inside), the real kit (Platinum Bow + Jester's Arrows, Light's Bane, 4 Healing Potions,
18 defense, Hermes Boots), starting as a respawn (Classic respawns with half life: 150/300 measured). ~3-4 game
minutes per run; kills = invasion kills (120 beat it).

| Strategy | Runs | Deaths | Damage | Kills |
|---|---|---|---|---|
| walk out 24 tiles east past the door (`move_to defend:false`, auto-defend off), then auto-defend bow + Jester's | 1 (+1 bridge error) | 0 | 43 | **91** |
| the same walk with auto-defend on (bow + Jester's) | 2 | 0 | 0-41 | **75-78** |
| stay at the bed, auto-defend bow + Jester's (casters first) | 2 | 0 | 23-35 | 23-32 |
| stay at the bed, old build (no caster priority) | 2 | 0 | 17-52 | 14-105 |
| walk out + `shelter box` + Light's Bane through the walls | 2 + 2 | **2 of 4** | 130-614 | 12-20: Chaos Balls (42-56 hits) go through blocks |
| pre-built box with 1-tile shooting slits, bow | 1 | 1 | 413 | 0 (no line of sight out of the slit) |
| on a 22-high 1-wide pillar, auto-defend (wait) | 3 | 0 | **0** | 1-2 (out of reach, no Sorcerer landing spots) |
| on a 16/22 pillar, `attack all` hold | 4 | 1 | 0-281 | 0-3: the dodge stepped off (a 22-row fall counts as safe) |

Takeaways: Chaos Balls pass blocks, so a box or hole is a death trap once Sorcerers come; open ground with piercing
arrows kills fastest (the crowd lines up); only Sorcerers and Archers really hurt (auto-defend now shoots them first).
`set_reflexes on_respawn` runs the escape the instant you respawn (tested: respawn, walk to the spot, bow on).
This copy never reproduced the instance-0 death loop at the bed itself; there the walk-out is still the move.

### Hallowed Bars, Megashark, Chlorophyte (scenario 82: the chain with the real tools)

1. **Megashark before the Twins** (needs the Destroyer's Souls of Might): `talk_to_npc {"name": "Arms Dealer"}` →
   `buy {"item": "Minishark"}` (35 gold, any time) and, **at night**, `buy {"item": "Illegal Gun Parts"}` (20 gold).
   5 Shark Fins: Sharks in Ocean water (95% a fin each, wiki): stand on a platform row over the ocean
   (`build_platforms`), `attack {"target": <shark id from get_entities>}` with the Repeater, `pick_up_items`. Then at a
   Mythril Anvil: `craft {"item": "Megashark"}`. Crystal Bullets: `craft {"item": "Crystal Bullet", "count": N}`
   (100 Musket Balls + 1 Crystal Shard each; Crystal Shards grow in the Hallow: `find {category: "valuable"}` /
   `collect`).
2. **Hallowed Bars**: 15-30 from each mechanical boss (`pick_up_items` after the kill; the attack result's `dropsAt`
   says where it died). The Destroyer's ~20 bars + the Twins' make the set (12 + 24 + 18 = 54) and the Hallowed
   Repeater (12): `craft {"item": "Hallowed Helmet"}` / `"Hallowed Plate Mail"` / `"Hallowed Greaves"`, `equip`.
3. **Pickaxe Axe** (or Drax) after all three mechanical bosses: 18 Hallowed Bars + 1 Soul of Fright + 1 Might + 1
   Sight (`craft {"item": "Pickaxe Axe"}`): pick power 200, the only way to mine **Chlorophyte** (`mine_vein` with a
   weaker pick is refused: "needs pick power 200").
4. **Chlorophyte Ore** grows in the Underground Jungle's mud (the lower half of the underground layer and below, next
   to jungle grass, wiki): `explore_caves` there, `find {"category": "ore", "name": "Chlorophyte"}`, `mine_vein {x, y}`.
   5 ore → 1 bar at the Adamantite/Titanium Forge (`craft {"item": "Chlorophyte Bar", "count": N}`); at the Mythril
   Anvil 1 bar → 60 **Chlorophyte Bullets** (+60 Musket Balls; homing) or 150 Chlorophyte Arrows; 12 bars Chlorophyte
   Shotbow; 18 Chlorophyte Pickaxe; 12 the Chlorophyte Helmet (the ranged headpiece). Chlorophyte spreads by itself
   (wiki): a vein mined out slowly comes back.
5. Plantera ([bosses/plantera.md](bosses/plantera.md)) was benchmarked with the Megashark + Crystal Bullets or the
   Hallowed Repeater + Chlorophyte Arrows (the same); Chlorophyte Bullets measured no better than Crystal Bullets in the
   14-tall tunnel (round 1 there).

Scenario 82 (pass/fail): with a Molten Pickaxe `mine_vein` on Chlorophyte is refused; `craft` Pickaxe Axe; `mine_vein`
the 15-ore vein; `craft` 3 Chlorophyte Bars at the Adamantite Forge, 180 Chlorophyte Bullets and the Megashark at the
Mythril Anvil.

### The whole route, in order

| # | Step | Tool calls (fair: everything found with fair vision) |
|---|---|---|
| 1 | Goblin Army (whenever it comes; it blocks the Tinkerer): stand in town (or with Molten/hardmode gear anywhere flat) and let auto-defend fight | `set_reflexes {"auto_defend": true, "weapon": "Platinum Bow", "ammo": "Unholy Arrow", "quick_heal_threshold": 0.5}`, `wait {"seconds": 60}` until worldEvents no longer lists the army; then find the bound **Goblin Tinkerer** in the caverns: `talk_to_npc {"name": "Goblin Tinkerer"}`, give him a house |
| 2 | Rocket Boots + Tinkerer's Workshop | `talk_to_npc {"name": "Goblin Tinkerer"}`, `buy {"item": "Rocket Boots"}`, `buy {"item": "Tinkerer's Workshop"}`, `place` it; `craft {"item": "Spectre Boots"}` (with Hermes Boots), later Lightning Boots (+ Anklet of the Wind + Aglet) |
| 3 | Hardmode: altars, Cobalt → Mythril → Adamantite/Titanium kit (above) | as in the TL;DR |
| 4 | 99 Pixie Dust (surface Hallow, day; also for Greater Healing) | `attack {"target": "all"}` on Pixies, `pick_up_items {"name": "Pixie Dust"}` |
| 5 | Sky floor at the bottom of the space layer, far from town | the `build_platforms` staircase above (~850 platforms) |
| 6 | 20 Souls of Flight at **night** on the sky floor (~8-10 min), Feathers too | `set_reflexes {"auto_defend": true, "weapon": "Adamantite Repeater", "ammo": "Unholy Arrow", "quick_heal_threshold": 0.6}`, buffs (Ironskin, Regeneration, Endurance), `wait {"seconds": 60}` × N, or `attack {"target": "all", "radius": 40, "weapon": "Adamantite Repeater", "ammo": "Unholy Arrow", "heal_below": 0.6, "retreat_below": 0}` on a Wyvern; then walk under each `dropsAt` and `pick_up_items {"radius": 30, "name": "Soul"}` |
| 7 | **Fairy Wings** (20 Soul of Flight + 99 Pixie Dust, Mythril Anvil) | `craft {"item": "Fairy Wings"}`, `equip`; or Angel/Demon (+10 Feather + 15 Soul of Light/Night) |
| 8 | Destroyer → Soul of Might → Megashark (+ Minishark, Illegal Gun Parts, Shark Fins) | [bosses/destroyer.md](bosses/destroyer.md); step 1 above |
| 9 | Hallowed armour (54 bars over the Destroyer and the Twins), Life Fruit to 500 | |
| 10 | Twins, Skeletron Prime with wings + boots | [bosses/twins.md](bosses/twins.md), [bosses/skeletron-prime.md](bosses/skeletron-prime.md) |
| 11 | Pickaxe Axe → Chlorophyte → Chlorophyte Bullets/Arrows | above |
| 12 | Plantera | [bosses/plantera.md](bosses/plantera.md) |

## After Plantera: Golem

The Temple Key opens the Jungle Temple's Lihzahrd Door (`door {x, y, action: "open"}` unlocks it and uses the key).
Walks never step on the temple's pressure plates, which are wired to dart, flame, spear and spiky-ball traps
(engine-tested in lit and dark corridors). A Dangersense Potion shows the plates in the dark. Lihzahrd Power Cells
come from temple enemies and chests. `collect {x, y, allow_boss_summon: true}` on the Lihzahrd Altar uses one cell and
summons **Golem** ([bosses/golem.md](bosses/golem.md)). `attack target "boss"` shoots the head first (the body can't
be hurt until then), then the body, and `hands_first` shoots the fists first.

**On the altar room's floor every fight was lost (0 of 33).** The fists punch across the room. What worked was a
full-width platform row ~28 above the floor (Golem can't jump that high) plus a platform ladder beside the altar. With
Venus Magnum + Chlorophyte Bullets, strategy auto, hands_first and the full kit (Chlorophyte armour, wings + Lightning
Boots, 500 life, Ranger Emblem, Cross Necklace, Philosopher's Stone, buffs incl. Lifeforce/Rage, Heart Lantern +
Campfire) it won 6 of 7 (~110 s), and 2 of 3 end to end with the ladder climb.

## After Golem: the Lunatic Cultist

After Golem (and Skeletron) Lunatic Devotees and Cultist Archers gather around a Mysterious Tablet at the Dungeon
entrance. Killing the devotees (`attack target "all"`) raises the **Lunatic Cultist**
([bosses/lunatic-cultist.md](bosses/lunatic-cultist.md)). `attack target "boss"` shoots only the real Cultist (never a
decoy), out to 50 tiles, breaks its ritual by shooting the real one from the far side of the ring, and flies up to
look when it teleported out of sight. On an open floor with **Venus Magnum + Crystal Bullets, strategy auto** and the
full kit (Shroomite armour, wings + Lightning Boots, 500 life, Ranger Emblem, Cross Necklace, Philosopher's Stone,
Wrath/Lifeforce/Rage, Heart Lantern + Campfire) it won 3 of 3 in ~115 s; the Megashark + Crystal Bullets 6 of 6 in
~210 s; without the accessories and extra buffs 0 of 5. **Its death starts the Lunar Events at once.**

## The Lunar Events: four Celestial Pillars

The Cultist's death raises four pillars ([bosses/lunar-pillars.md](bosses/lunar-pillars.md)); `get_state.lunar` lists
them (map icons) with each shield's kills left. `attack target "pillar"` takes the nearest: it kites around it, shoots
its enemies (shooters first) until 100 have died in its zone, then the pillar. In god mode it destroys each pillar in
8-10 min. **Mortal, no pillar fell in one life** (0 of 100+ lives); a life is worth ~5-100 shield kills. The shield
count survives a death (the pillar stays): the **Solar Pillar** fell over two lives. Fight it grounded (no wings),
with Venus Magnum + Crystal Bullets, never through a Selenian. That broke the shield in 2 of 12 lives (median ~64
kills). With the shield down, the next life destroyed it in 2 of 3 (~50 s). Order: Solar, Nebula, Vortex, Stardust.

## The end: Moon Lord

Moon Lord comes 60 s after the fourth pillar ([bosses/moon-lord.md](bosses/moon-lord.md)). `attack target "boss"`
(its core) shoots the open eyes (hands first with `hands_first`), then the core, never the True Eyes, and dodges the
Phantasmal Deathray as a sweeping beam. **Defense won it:** Beetle armour + Frozen Turtle Shell + Cross Necklace +
Charm of Myths with the Vortex Beater + Chlorophyte Bullets, kite 24, hands_first won 3 of 3 in ~5 min on a 600-wide
bridge; with Shroomite and the damage accessories every run died (0 of 18).

## What the mod already covers / gaps

- **Altars** (verified in the engine, scenario `67-hardmode-altar-ore-chain.json`): `collect {x, y, allow_altar: true}`
  walks within reach and smashes the altar with the best hammer (the Pwnhammer: 1-2 s of swings). It is refused before
  Hardmode and with a hammer below power 80 (vanilla: such a hit does nothing and hurts the player), and without
  `allow_altar` (`mine` on an altar says to use collect). report.reason: "smashed the Demon Altar: the world has been
  blessed with Cobalt (pick power 100); Wraiths may spawn ..."; report.result `{blessing, altarsSmashed}`. In 3 engine
  smashes no Wraith appeared within the 6 s collect window; they can come later: keep auto-defend on and look with
  `get_entities` before the next altar.
- **Hellforge for the Adamantite Forge**: the recipe consumes a Hellforge item, and stations are protected.
  `mine {x, y, allow_station: true}` breaks one station outside NPC houses and the spawn area (never chests or doors);
  then `pick_up_items`. The Hellforge at the Underworld ruin where Hellstone was smelted is the obvious one (smelt
  everything first: it is gone afterwards).
- **The chain with the real tools** (scenario 67, passes, ~200 game s): `find {category: "ore"}` lists the new ores
  ("Cobalt", "Mythril", "Adamantite"); `mine_vein` refuses a tier the pick can't mine ("too hard (needs pick power
  110)"); Molten Pickaxe (100) → Cobalt; 15 Cobalt Bars (3 ore each, Furnace) → Cobalt Pickaxe (110) → Mythril;
  25 Mythril Bars (4 ore, Furnace) → Mythril Anvil (10, at an Iron Anvil) + Mythril Pickaxe (15, Mythril Anvil, 150)
  → Adamantite; Adamantite Forge (30 ore + Hellforge, Mythril Anvil), `place`d; Adamantite Bars (4 ore at the forge)
  → Adamantite Mask (12) → `equip`. Ore needed for that minimum: 45 Cobalt, 100 Mythril, 78 Adamantite; the whole
  Titanium/Adamantite ranged set is 54 bars = 216 ore more.
- Recipes read from the game: Cobalt/Palladium Bar 3 ore, Mythril/Orichalcum 4, Adamantite/Titanium 4 (Adamantite
  Forge); Cobalt Pickaxe/Drill 15 bars, Mythril Pickaxe 15; Mythril Anvil 10 Mythril Bars at an Anvil; Adamantite
  Mask 12, Breastplate 24, Leggings 18; Holy Arrow = 200 Wooden Arrow + 3 Pixie Dust + 1 Unicorn Horn (not Fallen
  Stars); Cursed Arrow 150 + 1 Cursed Flame; Crystal Bullet 100 Musket Ball + 1 Crystal Shard, Cursed Bullet 150 + 1
  Cursed Flame (all Mythril Anvil); Star Cannon = Minishark + 20 Meteorite Bar + 5 Fallen Star (Anvil); Onyx Blaster =
  Shotgun + 2 Dark Shard + 10 Soul of Night (Mythril Anvil; Dark Shard: desert Mummies in Hardmode).
- Wraiths, Possessed Armor and other hardmode enemies: auto-defend and `attack` as for any enemy.
- Mechanical bosses: `attack target "boss"` knows the Destroyer (segment targeting, Probes, sky aim for the Stormbow,
  [bosses/destroyer.md](bosses/destroyer.md)), the Twins (both eyes, anticipated dashes) and Skeletron Prime (spin,
  arms first); with wings every boss fight's dodges fly ([flight.md](flight.md)).
- Plantera: `find`/`explore_caves` report a visible Plantera's Bulb (`plantera_bulb`), protected unless `collect
  allow_boss_summon`; attack dodges her invincible hooks, treats tentacles and spores as minions, and says
  `PLANTERA ENRAGED` outside the Underground Jungle ([bosses/plantera.md](bosses/plantera.md)).
- Golem: the Lihzahrd Door unlocks with `door open` (Temple Key). `collect allow_boss_summon` on the Lihzahrd Altar
  uses a power cell. attack shoots the head, then the body (fists with hands_first) and dodges the invincible free
  head. Progress says `GOLEM ENRAGED` outside the Underground Jungle. Fight from a platform row ~28 up
  ([bosses/golem.md](bosses/golem.md)).
- Lunatic Cultist: `attack target "boss"` (real one only, ritual broken from the far side, long range); progress
  says RITUAL and lists its summons ([bosses/lunatic-cultist.md](bosses/lunatic-cultist.md)).
- Celestial Pillars: `attack target "pillar"`; `get_state.lunar` ([bosses/lunar-pillars.md](bosses/lunar-pillars.md)).
- Moon Lord: `attack target "boss"` (eyes, then the core; Deathray as a beam) ([bosses/moon-lord.md](bosses/moon-lord.md)).
- Dev: `dev_setup {hardmode: true}` (test instances only) turns Main.hardMode on in the throwaway world; `wear: [...]`
  puts armour/accessories straight into the equipment slots; `invasion: "goblin army"` starts an army at the world
  spawn.
- Worm enemies outside boss fights (Wyverns): `attack` targets the head, aims at the best segment, dodges every
  segment; `dropsAt` in the result says where the loot fell. Every plain attack now dodges the other hostiles nearby
  and incoming shots too.
- Gaps: the Pixie Dust farm (surface Hallow by day) and Shark Fins (sharks in ocean water) are not benchmarked; the
  Hallow soul farm didn't register the biome in the test box; whether the Goblin Army's progress survives a death was
  not measured (only kills lower it in vanilla); flight is not used by move_to (the sky
  staircase is built without wings).
