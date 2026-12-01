# Skeletron Prime: plan and benchmarks

The third mechanical boss in the [hardmode plan](../hardmode-plan.md), after [the Destroyer](destroyer.md) and
[the Twins](twins.md). Measured in test instance 3 (throwaway world copy, `dev_setup hardmode`, drawing off, max time
scale) with `scripts/engine-test/scenarios/71-skeletron-prime.json` (the file holds the last round's variants), on the
Twins' arena in the sky: stone floor 320 wide, walls at both ends, platform rows 8 and 16 up, cleared 120 tiles up,
`arena` 2..298.

## The real kit (2026-12): not yet

Quick check at instance 0's window (1363x1360) with the real character (400 life, Cobalt Helmet + Titanium
Breastplate/Leggings, no wings, all five potion buffs), this arena, `kite 28, hands_first`, 3 runs each
(`scripts/engine-test/scenarios/171-skeletron-prime-real-kit.json`): Cobalt Repeater + Unholy 0 of 3 (dead after 80-177
s, head at ~89%), Laser Rifle 0 of 3 (98-181 s, ~84%). Prime Saw and Prime Vice contact and Death Lasers. If it spawns
by itself at night, the fight costs the death: keep coins banked. See [destroyer.md](destroyer.md).

## TL;DR

- With the gear the Twins already need (Hallowed armour, Angel Wings + Lightning Boots, 500 life, Megashark + Crystal
  Bullets, Greater Healing Potions, buffs), Prime is the easiest of the three: **`strategy "kite", keep_distance 28,
  target_part "hands_first"`** never died: **8 wins and 1 timeout (at 4%, with the first round's 420 s cap) in 9 runs**,
  ~7 minutes and ~750 damage per fight.
- Shooting the four arms first takes longer (~400 s instead of ~270 s) but halves the damage taken; the head-first
  variants died 1 in 3.
- It leaves at dawn: summon right at dusk (7:30 PM), the fight can take 7 minutes of the 9 the night has.

## The boss (Classic, 1.4.4, measured with `dev_npcs`)

| Part | Life | Defense | Contact | Attack |
|---|---|---|---|---|
| Head | 28000 | 24 (48 while spinning) | 47 (94 while spinning) | |
| Prime Cannon | 7000 | 23 | 30 | Bombs (hits of 49-63 through Hallowed armour) |
| Prime Saw | 9000 | 38 | 56 | swings at the player |
| Prime Vice | 9000 | 34 | 52 | grabs/swings at the player (the most contact hits) |
| Prime Laser | 6000 | 20 | 29 | Death Lasers (18-31) |

- Calm phase ~10 s (the head hovers above the player, the arms attack), then a spin of ~6.7 s: the head's sprite turns
  ~0.3 rad/tick (what `SpinDetector` reads, as for Skeletron), it chases at only ~2 px/tick but with double damage and
  defense. Arms are separate NPCs (`ai[1]` = the head), each with its own life; killing them removes their attacks
  for good. Everything flies through blocks.
- Summon: **Mechanical Skull** (30 Bone + 5 Iron/Lead Bar + 3 Soul of Light + 3 Soul of Night, Mythril/Orichalcum
  Anvil) at night; it leaves at dawn (4:30 AM). Loot: 25-40 Soul of Fright, 15-30 Hallowed Bar, Greater Healing
  Potions.

## What the mod does for it

- `attack target "boss"` = the head. The spin is detected from the sprite's rotation (`SpinDetector`), as for
  Skeletron: every strategy but hold runs from the spinning head (`SpinnerDodge`); auto with a ranged weapon waits at
  the arena's quarter points while it hovers.
- **`target_part "hands_first"`** shoots a visible arm in line of sight (least life first: the Laser, then the
  Cannon, ...) while one lives, then the head; movement and dodging follow the head and see every arm.
- With wings the dodges fly, and the breakout flies past the head when it pins the player at an arena end
  ([flight.md](../flight.md)).

## Benchmarks

All: Hallowed armour + Angel Wings + Lightning Boots, 500 life, Ironskin + Regeneration + Endurance + Archery, 20
Greater Healing Potions, Megashark + Crystal Bullets, `heal_below 0.6`, `retreat_below 0`.

Round 1 (8 PM, up to 420 s):

| Variant | Runs | Wins | Deaths | Time s | Damage | Hits | Potions | Head life left % |
|---|---|---|---|---|---|---|---|---|
| auto | 3 | 2 | 1 | 243 | 1423 | 48 | 3.7 | 0, 0, 41 |
| auto, hands_first | 3 | 2 | 0 | 401 | 1027 | 36 | 3.0 | 0, 0, 8 (time up) |
| kite 28 | 3 | 2 | 1 | 243 | 1029 | 35 | 2.0 | 28, 0, 0 |
| kite 28, hands_first | 3 | 2 | 0 | 411 | 765 | 25 | 1.3 | 0, 4 (time up), 0 |

Hits by source (all 12 runs): Death Laser 35%, Prime Vice 34%, Bombs 16%, Saw 12%; the head itself (spin) only
0-3 per fight. Shooting the arms first removes those attacks one by one: half the damage, no deaths, but ~140 s
longer.

Round 2 (summoned at 7:30 PM, up to 520 s: the night has ~540 s):

| Variant | Runs | Wins | Deaths | Time s | Damage | Hits | Potions | Head life left % |
|---|---|---|---|---|---|---|---|---|
| **kite 28, hands_first** | 6 | **6** | 0 | 417 | 765 | 26 | 1.5 | 0, 0, 0, 0, 0, 0 |

Every kill came at 396-433 s: summon right at dusk, a late start runs into dawn.

## Plan for instance 0

1. After the Twins (or before, it is easier): the same kit as the Twins (Hallowed armour, wings + Lightning Boots,
   500 life, Megashark + 1000+ Crystal Bullets, 15+ Greater Healing Potions, Ironskin/Regeneration/Endurance/Archery).
2. Mechanical Skull: 30 Bone (Dungeon, or Angry Bones), 5 Iron/Lead Bar, 3 Soul of Light + 3 Soul of Night, at the
   Mythril/Orichalcum Anvil (`craft`).
3. The Twins' arena: a flat strip 300 wide with 2 platform rows, clear sky above.
4. At dusk (7:30 PM): `use_item {item: "Mechanical Skull"}`, then once `get_state` shows it with a position:

```json
attack {"target": "boss", "weapon": "Megashark", "ammo": "Crystal Bullet", "target_part": "hands_first",
        "strategy": "kite", "keep_distance": 28, "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 300}
```

   Wait again while it runs (~7 minutes). If dawn comes first it leaves (`boss fled`): summon earlier next night.

## Gaps

- The arm-first order is by least life; whether one arm should go first (the Vice does the most contact hits, the
  Laser and Cannon fire from range) was not tested.
- Dawn: nothing watches the clock; a fight started late runs into the despawn.
