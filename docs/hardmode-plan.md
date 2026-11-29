# Early Hardmode plan: from the Wall of Flesh to the mechanical bosses and Plantera

What the real playthrough (instance 0) does right after the Wall of Flesh ([bosses/wall-of-flesh.md](bosses/wall-of-flesh.md)).
Facts from terraria.wiki.gg (Classic, desktop 1.4.4); every recipe below was read from the game itself
(`list_recipes {name, craftable_only: false}` in test instance 2). Boss fights are measured in the engine
([bosses/destroyer.md](bosses/destroyer.md)). Nothing here says where anything is in the real world: every location is
found with fair vision in instance 0.

Character going in (see [gear-plan.md](gear-plan.md)): ranged (Musket, Platinum Bow, Unholy/Jester's/Wooden arrows),
200-400 life, Molten armour if the Hellstone plan is done, Nightmare Pickaxe (65) or Molten Pickaxe, a Corruption world.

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
| 9 | **Daedalus Stormbow** (Hallowed Mimic, 1 in 5) if one shows up | the Destroyer weapon: in the engine nothing else the character can get before a mechanical boss came close ([bosses/destroyer.md](bosses/destroyer.md), "Without a Stormbow"); without one, do the Twins first |
| 10 | **Wings** (Soul of Flight from Wyverns in the sky; Angel/Demon Wings = 10 Feather + 20 Soul of Flight + 15 Soul of Light/Night, Mythril Anvil) | mobility: every Destroyer guide flies above it; without wings this character can only run |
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

- **The Destroyer** ([bosses/destroyer.md](bosses/destroyer.md)): **without a Stormbow** an **Adamantite Repeater**
  with Unholy or Hellfire Arrows in the open 3-row platform arena won 3 of 3 with Titanium or Adamantite armour,
  Regeneration + Endurance + Archery + Ironskin and Greater Healing Potions (4.5-7 min; with Ironskin only 0 of 3;
  Wooden Arrows, Onyx Blaster, Shotgun, Minishark, Clockwork Assault Rifle too weak; Star Cannon strong but ~600
  Fallen Stars a kill). With a Daedalus Stormbow: the stone sky box (`shelter {mode: "box"}`), Titanium 3 of 3.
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
8-10 min. **Mortal, every run died first (0 of 68)**: a life is worth ~5-35 shield kills (the Vortex Pillar's Storm Divers end a
life in ~30-60 s); the Moon Lord's defensive kit lived longest (one Solar run broke the shield and got the pillar to
47%). The shield count survives deaths, so a pillar can be cleared over several lives. Order: Solar, Stardust,
Nebula, Vortex.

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
  puts armour/accessories straight into the equipment slots.
