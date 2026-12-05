# Roadmap: from the mechanical bosses to Moon Lord

The order, the gear and the arena for every step after the three mechanical bosses, and what the mod still lacks
for each. Most bosses already have an engine-measured plan; this page puts them in order, fills the gaps between them
(gear, optional bosses) and ranks the missing capabilities. Facts are from terraria.wiki.gg (Classic, desktop 1.4.4),
cited per step. Nothing here says where anything is in the real world.

Where we stand: Eye, Eater of Worlds, King Slime, Skeletron, Queen Bee and the Wall of Flesh are dead; the world is in
Hardmode (Classic, large, Corruption). The character has 400 life and 41 defense (Cobalt Helmet with Titanium
Breastplate and Leggings: a mixed set, so no set bonus), Hermes Boots, Cloud in a Bottle, Star Cloak, Cross Necklace,
Grappling Hook and Dual Hook. Weapons: Musket, Hel-Fire, Laser Rifle, Platinum Bow. Tools: Orichalcum Pickaxe,
Mythril Anvil and Titanium Forge. No wings and no Goblin Tinkerer yet. The mechanical bosses come first:
[destroyer.md](destroyer.md), [twins.md](twins.md), [skeletron-prime.md](skeletron-prime.md), and the early-Hardmode
route in [../hardmode-plan.md](../hardmode-plan.md). The Destroyer is dead (2026-12); measured next with the real
kit: Hallowed Repeater + wings (20 Souls of Flight) → **Skeletron Prime** → Life Fruit to 500 → **the Twins**
([skeletron-prime.md](skeletron-prime.md#plan-with-the-real-kit-2026-12-wings--hallowed-repeater-then-prime-first)).

## The order

| # | Step | Unlocked by | Trigger | Plan |
|---|---|---|---|---|
| 1 | Gear between the mechanical bosses and Plantera | each mechanical boss | farming and crafting | [below](#1-gear-between-the-mechanical-bosses-and-plantera) |
| 2 | **Plantera** | all three mechanical bosses | break a Plantera's Bulb (Underground Jungle) | [plantera.md](plantera.md) (real kit: Hallowed Repeater + Titanium set + Regeneration/Archery/Ironskin won 10 of 10; no Life Fruit needed) |
| 3 | **Golem** | Plantera (Temple Key) | Lihzahrd Power Cell at the Lihzahrd Altar | [golem.md](golem.md) |
| 4 | Optional bosses | mostly Plantera | various | [below](#4-optional-bosses-which-are-worth-it-for-this-bot): **skip them all** unless a later step stalls |
| 5 | **Lunatic Cultist** | Golem (+ Skeletron) | kill the 4 devotees at the Dungeon entrance | [lunatic-cultist.md](lunatic-cultist.md) |
| 6 | **Lunar Events** (4 Celestial Pillars) | the Cultist's death, at once | automatic | [lunar-pillars.md](lunar-pillars.md) |
| 7 | **Moon Lord** | the 4th pillar, 60 s later (or a Celestial Sigil) | automatic | [moon-lord.md](moon-lord.md) |

Ranged all the way. The weapons go Megashark, then Venus Magnum, then Vortex Beater. The bullets go Crystal, then
Chlorophyte. The armour goes Hallowed, then Chlorophyte or Shroomite, then Beetle for defense at the end.

## 1. Gear between the mechanical bosses and Plantera

The [Plantera plan](plantera.md) was measured with this kit, and so were the Twins and Prime. Most of it gets made
during the mechanical bosses, so this step is mostly what is still missing after them.

| Item | How (wiki / game recipes) | Tool calls | Notes |
|---|---|---|---|
| **Wings** | Fairy Wings: 20 Soul of Flight + 99 Pixie Dust, Mythril Anvil. Souls of Flight come from Wyverns at night on a sky floor | `build_platforms` staircase, then `set_reflexes auto_defend` + `wait` on the floor, then `pick_up_items` at `dropsAt`, then `craft` | Needed before the Twins. The route is in [../hardmode-plan.md](../hardmode-plan.md#wings-boots-hallowed-and-chlorophyte-gear-the-route) |
| **Life Fruit to 500** | Life Fruit grows in the Underground Jungle after the first mechanical boss ([Life Fruit](https://terraria.wiki.gg/wiki/Life_Fruit)); 20 fruit | `explore_caves` there, `find` / `collect`, `use_item` | Plantera won 2 of 3 at 400 life and 9 of 9 at 500 |
| **Hallowed armour** | 12/24/18 Hallowed Bars, Mythril Anvil; 15-30 bars per mechanical boss ([Hallowed armor](https://terraria.wiki.gg/wiki/Hallowed_armor)) | `craft`, `equip` | The ranged head is the **Hallowed Helmet** (+15% ranged damage, +8% crit; the Mask is melee) |
| **Megashark** | Minishark + Illegal Gun Parts (Arms Dealer, the parts at night) + 5 Shark Fin + 20 Soul of Might ([Megashark](https://terraria.wiki.gg/wiki/Megashark)) | `buy`, then `attack` sharks from an ocean platform row, `craft` | Saves 50% ammo. Hallowed Repeater + Chlorophyte Arrows measured the same |
| **Crystal Bullets** | 100 Musket Balls + 1 Crystal Shard (Hallow), Mythril Anvil | `find` / `collect` shards, `buy` balls, `craft` | 1000+ for Plantera |
| **Pickaxe Axe / Drax** | 18 Hallowed Bars + 1 Soul of Fright, Might and Sight each ([Pickaxe Axe](https://terraria.wiki.gg/wiki/Pickaxe_Axe)) | `craft` | Pick power 200, the only way to mine Chlorophyte |
| **Chlorophyte** | Chlorophyte Ore in the Underground Jungle's mud; 5 ore makes 1 bar at the Titanium Forge ([Chlorophyte Ore](https://terraria.wiki.gg/wiki/Chlorophyte_Ore)) | `explore_caves`, `find ore`, `mine_vein`, `craft` | Chlorophyte Bullets are homing: needed for Golem and Moon Lord |
| **Greater Healing Potions** | 3 Bottled Water + 3 Pixie Dust + 1 Crystal Shard makes 3 | `craft` | 15+ per boss. The mechanical bosses and Plantera drop 5-15 each |
| **Buff potions** | Ironskin, Regeneration, Archery, Swiftness: herbs and ores. **Endurance** (Armored Cavefish), **Wrath** (Ebonkoi), **Lifeforce** (Prismite) and **Rage** (Hemopiscis) need fish ([Endurance Potion](https://terraria.wiki.gg/wiki/Endurance_Potion), [Wrath Potion](https://terraria.wiki.gg/wiki/Wrath_Potion)) | `craft` at a Bottle; the fish from `fish` (or chests) | **`fish` exists; rod and bait still needed**, see [the capability list](#capabilities-the-mod-will-need-ranked-by-when-they-are-needed) |
| **Lightning Boots** | Spectre Boots (Hermes + Rocket Boots) + Anklet of the Wind + Aglet, at a Tinkerer's Workshop | Free the **Goblin Tinkerer** (beat a Goblin Army, then find him in the caverns), `buy`, `craft` | Every post-Twins plan assumed them |
| Ranger Emblem, Philosopher's Stone | Wall of Flesh, Mimics | `equip` if they dropped | Halved the damage taken at Plantera |
| Heart Lantern, Campfire | Heart Lantern: Life Crystal + 4 Chains (Anvil); Campfire: wood + torches | `craft`, `place` in each arena | Cheap, and every late plan uses them |

## 2. Plantera

- **Unlock and summon:** after all three mechanical bosses, bulbs grow on Jungle Grass in the Underground Jungle.
  Breaking one summons her. She enrages outside the Underground Jungle
  ([Plantera](https://terraria.wiki.gg/wiki/Plantera)).
- **Gear:** step 1's kit: Hallowed armour, wings + boots, 500 life, Megashark + Crystal Bullets, the buffs, and a
  Heart Lantern + Campfire.
- **Arena (measured):** dig a room beside the bulb, ~160 wide and 22-30 tall, with **no platform rows**. Use
  `strategy "kite", keep_distance 28`. That won 9 of 9; the usual 14-tall tunnel lost 20 of 21. Before breaking the
  bulb, check that `get_state` says biome `jungle` in the room.
- **Danger:** seeds and thorn balls in phase 1; in phase 2 she gets faster and spawns biting tentacles and spores.
  Hardmode jungle spawns before the fight (Moss Hornets killed the bot once).
- **Drops:** Temple Key (always). The **first kill in Classic always drops the Grenade Launcher**; later kills drop
  one of 8 weapons (Venus Magnum 12.5%). Pygmy Staff 25%.
  - Shortcut: Golem was measured with the Venus Magnum. Without one, the Megashark + Chlorophyte Bullets measured a
    little worse ([golem.md](golem.md)). Upgrade when the Magnum drops.
- **What opens after her:** Ectoplasm from Dungeon Spirits, the stronger Dungeon (Tactical Shotgun, Sniper Rifle),
  the Truffle's **Autohammer** (Shroomite), Empress of Light, and both Moons.

## 3. Golem

- **Unlock:** the Temple Key opens the Lihzahrd Door at a top corner of the Jungle Temple. Lihzahrd Brick needs the
  Picksaw (Golem's own drop), so the only way in is the door and the winding corridor. Pressure plates trigger dart,
  flame, spear and spiky-ball traps, and only players trigger them
  ([Jungle Temple](https://terraria.wiki.gg/wiki/Jungle_Temple)).
- **Summon:** a Lihzahrd Power Cell at the altar in the big room at the bottom. Cells are guaranteed in Lihzahrd
  Chests and drop from Lihzahrds and Flying Snakes ([Golem](https://terraria.wiki.gg/wiki/Golem)).
- **Gear between Plantera and Golem:**
  - Chlorophyte armour (12/24/18 bars), 1000+ Chlorophyte Bullets, Venus Magnum if it dropped.
  - Accessories: Ranger Emblem, Cross Necklace, Philosopher's Stone.
  - Buffs, including Lifeforce and Rage (fish again).
  - A Dangersense Potion for the plates.
- **Arena (measured):** on the altar room's floor, 0 of 33 fights were won: the fists punch across the room. Build a
  full-width platform row **~28 above the floor** with a platform ladder beside the altar. Then
  `strategy "auto", target_part "hands_first"`. That won 6 of 7 (2 of 3 end to end).
  Summon from the floor and climb after Golem has landed (with the player on the row it lands on the row). With the
  real 2026-12 kit (Titanium, Hallowed Repeater, 420 life) every fight was lost (0 of 155); the kit above won 5 of 5
  in a vanilla-sized room: [golem.md](golem.md#plan-with-the-real-kit-2026-12).
- **Danger:** fist punches, Eye Beams (they pass blocks: half the hits on the row), the body landing on you. In phase 2
  the head detaches and shoots lasers.
- **Drops:** 4-8 Beetle Husks (always), the Picksaw 25%, and one of 7 items (Stynger and Heat Ray for ranged; Sun Stone
  and Eye of the Golem as accessories).

## 4. Optional bosses: which are worth it for this bot

| Boss / event | Unlock and summon (wiki) | What it would give this bot | Verdict |
|---|---|---|---|
| [Queen Slime](https://terraria.wiki.gg/wiki/Queen_Slime) | Hardmode. A Gelatin Crystal used in the Hallow (mine it from the underground Hallow). 18 000 life; phase 2 flies through blocks | One Crystal Assassin piece, Hook of Dissonance 33%, **Gelatinous Pillion** 25% (a flying mount the mod doesn't model) | **Skip.** Nothing ranged, and the mount is a new movement model |
| [Duke Fishron](https://terraria.wiki.gg/wiki/Duke_Fishron) | Hardmode, no boss needed. **Fish in the Ocean with a Truffle Worm**, caught with a **Bug Net** in the Glowing Mushroom biome ([Truffle Worm](https://terraria.wiki.gg/wiki/Truffle_Worm)). 60 000 life, 50 defense, contact 100-120. Leaving the ocean enrages him (double damage and defense) | **Tsunami** 1 in 7, Fishron Wings 6.67%, 5-15 Greater Healing | **Skip for now.** It needs two missing capabilities (fishing, bug-net catching), and the Tsunami only replaces the Venus Magnum. Reconsider once fishing exists for the potion fish |
| [Empress of Light](https://terraria.wiki.gg/wiki/Empress_of_Light) | After Plantera. Kill a Prismatic Lacewing in the surface Hallow (dusk to midnight). 70 000 + 35 000 life. **By day every hit kills**; at night her projectiles are homing bolts, lances and rainbow rings | One of 4 weapons, each 25% (**Eventide** is a bow), Empress Wings 6.67% | **Skip.** The wiki rates her post-Golem. It is a projectile bullet hell, which the pillars benchmarks show the dodge handles worst |
| [Pumpkin Moon](https://terraria.wiki.gg/wiki/Pumpkin_Moon) | Pumpkin Moon Medallion (Ectoplasm + pumpkins + Hallowed Bars). 20 waves, until 4:30 AM. Pumpking flies through blocks | Candy Corn Rifle, Stake Launcher, Jack 'O Lantern Launcher (Pumpking, Mourning Wood); rare drops | **Skip.** Crowd waves on open ground are the bot's weak spot. The measured plans don't need its weapons |
| [Frost Moon](https://terraria.wiki.gg/wiki/Frost_Moon) | Naughty Present (Ectoplasm + Silk + Souls). 20 waves; harder than the Pumpkin Moon; several bosses at once | **Chain Gun** (Santa-NK1), Elf Melter, Snowman Cannon | **Skip.** It is the hardest event, and its drops are very rare |

None of these appear in a measured plan. If the pillars stall (see step 6), the best extra damage would come from the
Tsunami or a Chain Gun, but both cost a new capability or a crowd event. Making the Cultist kit first (Shroomite,
Venus Magnum) is cheaper.

## 5. Lunatic Cultist

- **Unlock:** Golem and Skeletron dead. Four Cultists stand at the Dungeon entrance; killing them raises the boss at
  the Mysterious Tablet. A lost try needs 12 game hours before they come back. **Its death starts the Lunar Events
  at once** ([Lunatic Cultist](https://terraria.wiki.gg/wiki/Lunatic_Cultist)).
- **Gear between Golem and the Cultist:**
  - Shroomite armour: each Shroomite Bar is 1 Chlorophyte Bar + 15 Glowing Mushrooms at the Autohammer (sold by the
    Truffle after Plantera). The set is 54 bars, 51 defense, and stealth gives up to +50% ranged damage while slow
    ([Shroomite armor](https://terraria.wiki.gg/wiki/Shroomite_armor)). The **Truffle** needs a house in a
    **surface** Glowing Mushroom biome.
  - Venus Magnum + 1000 Crystal Bullets, the full buff kit.
- **Real kit (2026-12, measured):** Hallowed Repeater + Chlorophyte loses (2 of 15). Wrath, Endurance and Lifeforce
  (fishing) plus a Heart Lantern and a Campfire win 23 of 37 ([plan](lunatic-cultist.md#plan-with-the-real-kit-2026-12)).
- **Arena (measured):** open flat ground around the tablet, `strategy "auto"`. 3 of 3 won in ~115 s; the Megashark won
  6 of 6 in ~210 s. Without the accessories and extra buffs: 0 of 5.
- **Danger:** fireballs, ice mist, lightning orbs, Ancient Light, and clone decoys. The mod shoots only the real one
  and breaks the ritual from the far side.
- **Before the kill:** stock up for the pillars (bullets, 30+ healing potions, buffs). There is no pause afterwards.

## 6. Lunar Events: the four Celestial Pillars

- **Trigger:** the Cultist's death. The pillar icons show on the map (`get_state.lunar`). Each pillar's shield
  falls after 100 kills in its zone (Classic) ([Lunar Events](https://terraria.wiki.gg/wiki/Lunar_Events)).
- **Gear:** the defensive kit beats the damage kit:
  - Beetle armour: Turtle armour (54 Chlorophyte Bars + 3 Turtle Shells from Giant Tortoises in the Hardmode jungle)
    + 18 Beetle Husks, about 3 Golem kills ([Beetle armor](https://terraria.wiki.gg/wiki/Beetle_armor)).
  - Frozen Turtle Shell (Ice Tortoises, underground Snow, rare).
  - Charm of Myths (Band of Regeneration + Philosopher's Stone at a Tinkerer's Workshop).
  - Cross Necklace, Lightning Boots.
- **Arena and strategy (measured):**
  - **Solar first**, grounded (wings off), Venus Magnum + Crystal Bullets, never shooting through a Selenian.
  - Then Nebula and Vortex (Nano Bullets), then Stardust.
  - **No pillar fell in one life.** The shield count survives a death, so a pillar takes 2-4 lives.
- **Danger:**
  - Solar: Selenians reflect bullets; Crawltipedes chase you if you fly.
  - Vortex: Storm Divers' bursts.
  - Nebula: lasers.
  - Stardust: its enemies split into many.
  - Many shooters at once is where the dodge can't keep up.

## 7. Moon Lord

- **Trigger:** 60 s after the fourth pillar. Later, a Celestial Sigil (20 of each fragment, Ancient Manipulator)
  summons him again ([Moon Lord](https://terraria.wiki.gg/wiki/Moon_Lord)).
- **Gear:**
  - The pillars' defensive kit.
  - **Vortex Beater** (18 Vortex Fragments) + 3000 Chlorophyte Bullets.
  - 20 Super Healing Potions (fragments + Greater Healing Potions).
- **Arena (measured):** a flat sky bridge 500-600 wide, away from the pillar zones. `kite 24, target_part
  "hands_first"`. 3 of 3 won in ~5 min with Beetle + Charm of Myths; 0 of 18 with the Shroomite damage kit.
- **Danger:** Phantasmal Deathray (dodged as a sweeping beam), Phantasmal Bolts and Spheres, True Eyes, and the
  tongue pulling you in.
- **Drops:** S.D.M.G. (the ranged pick), Portal Gun, Luminite. The game is beaten.

## Capabilities the mod will need, ranked by when they are needed

1. **Flight outside fights.** `move_to` / `explore` plan jumps only; the flight model is used only in boss dodges
   ([../flight.md](../flight.md)). Wings would make every trip from now on faster: jungle shafts, the sky farm, the
   Dungeon, the pillars. Needed as soon as wings are equipped (before the Twins).
2. **Fishing.** The `fish` tool exists (engine scenarios 160-fish-*). Endurance, Wrath, Lifeforce and Rage potions need
   fish, and every plan from the Destroyer on assumes Endurance (the Destroyer lost 3 of 3 with Ironskin only). The bot
   still needs: a rod (Wood Fishing Pole: 8 Wood at a Work Bench; Reinforced: 8 Iron/Lead Bars), bait (Apprentice /
   Journeyman / Master Bait from crates and Angler quests; worms and fireflies need a Bug Net, sold by the Merchant,
   and no tool catches critters yet), and a pool of 300+ water tiles underground or in the caverns for the Armored
   Cavefish (75 is the minimum for any catch). Fishing also gives Duke Fishron (needs critter catching).
3. **The Goblin Tinkerer and Tinkerer's Workshop combos.** He isn't found yet. Lightning Boots (Twins onward) and
   the Charm of Myths (Moon Lord) depend on him. The tools exist (`find` npc, `talk_to_npc`, `craft`); what is missing
   is triggering or waiting for a Goblin Army and searching the caverns for him. Needed before the Twins.
4. **The temple run.** The traps, plates and door are covered; Lihzahrd Chests open without a key (1.4.4 code, engine
   `211`); the vanilla altar room is ~74-98 x 46-61 inside, so a row 28 up fits ([jungle-temple playbook](../playbooks/jungle-temple.md)).
   Left: **dodging Golem's fist punches** (the real 2026-12 kit lost 0 of 155 fights to them, [golem.md](golem.md)) and
   Eye Beams. Needed for Golem.
5. **Surviving several shooters at once / dying on purpose.** Pillars need 2-4 lives each. The respawn-and-walk-back
   loop (`on_respawn` plus long travel by trail memory), a shield count in the attack result, and Selenian-aware line
   of fire are missing. Needed for the pillars.
6. **Biome checks while digging in the jungle.** Plantera's room must keep enough jungle grass to count
   (`check_biome` exists; the count after digging a real 160×22 room is unmeasured). Needed for Plantera and Golem
   (both enrage outside the jungle).
7. **A surface Glowing Mushroom biome for the Truffle.** Plant Mushroom Grass Seeds on mud on the surface, then
   `build_house` there. `plant` and `build_house` exist, but the biome size the game needs wasn't tested. Needed for
   Shroomite, before the Cultist. Chlorophyte armour is the fallback.
8. **Rare-drop farming loops** (Ice Tortoise for the Frozen Turtle Shell, Giant Tortoises for Turtle Shells,
   Mimics for the Philosopher's Stone). These are long `explore_caves` + `attack` + `pick_up_items` loops with
   `guard.sh`-style bounds. Needed for Moon Lord.
9. **Bug-net catching** (Truffle Worm, Prismatic Lacewing): only for the optional bosses.

## Rough time per step at the current pace

The Wall of Flesh took ~4 real attempts and about a day of fixes. Steps with a measured plan should go faster; steps
with unmeasured parts (the temple, pillars, rare drops) slower.

| Step | Estimate | Main cost |
|---|---|---|
| 1. Gear between the mechanical bosses and Plantera | 2-4 days | Wings, Life Fruit, the Goblin Tinkerer, fishing for Endurance |
| 2. Plantera | 1-2 days | Finding a bulb, digging the room, 1-3 attempts |
| 3. Golem (with Chlorophyte gear) | 3-5 days | Finding the temple, cells, the altar-room row; Chlorophyte armour |
| 4. Optional bosses | 0 (skipped) | Duke Fishron would add ~2 days once fishing exists |
| 5. Lunatic Cultist (with Shroomite) | 2-3 days | Truffle biome + house, Shroomite; the fight itself is short |
| 6. Pillars | 4-7 days | Multiple lives per pillar, Beetle armour, the dodge under fire |
| 7. Moon Lord | 3-5 days | Charm of Myths, Frozen Turtle Shell (rare), Vortex Beater, Super Healing |

Total after the mechanical bosses: roughly **3-4 weeks**, assuming capabilities 1-3 are built in parallel by agents
while the main session plays.
