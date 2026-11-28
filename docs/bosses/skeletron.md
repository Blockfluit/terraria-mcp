# Skeletron: the plan for the real fight

Target character (instance 0): 160 max life, 9 defense (+8 with Ironskin), Platinum Bow (15) with Jester's / Flaming
/ Unholy / Wooden Arrows, Musket (31) with ~1100 Musket Balls, ~27 Lesser Healing Potions. Classic mode, 1.4.4.

## 1. What Skeletron does (wiki + what the engine showed)

- Head: 4400 life, 10 defense, contact 32 (hits of 23-31 through 17 defense). Hands: 600 life each, 14 defense,
  contact 20 (hits of 12-18). Everything flies through blocks.
- Calm phase (~13.3 s): the head hovers about 12 tiles above you and gets back over you fast whenever you move (up to
  ~30 tiles/s); the hands swipe at you (up to ~60 tiles/s).
- Spin (~6.7 s, every ~13.3 s): defense 0, the head chases you at only **~5.6 tiles/s** (you run ~9). One spin pushes
  you **35-40 tiles** across the arena.
- Right after a spin the head is still down at your height and flies back up over you at up to ~20 tiles/s: the
  hardest hits of the fight. Almost every death in the benchmarks happened at an **arena end** at that moment (or
  during the spin, cornered).
- In Classic, killing the hands does not lower the head's defense, but it removes the swipes.
- At dawn (4:30 AM) it enrages (9999 damage). Inside the Dungeon, Dungeon Guardians kill instantly. Fight on the
  surface, at night, starting right after dusk.

## 2. What the mod does now (attack, target "boss" = the head)

- **Spin detection** from what the player sees: the head's sprite spinning (`SpinDetector`, rotation > 0.15 rad/tick).
  Progress shows `it SPINS (running from it)`.
- **Strategy auto with a ranged weapon** (`SpinnerDodge`): while the head hovers, stand at the nearer **quarter point**
  of the arena (the head settles right overhead); when it spins, run toward the far end (three quarters of the arena
  of runway; under the head if it is still high enough), keeping `keep_distance` (default 12) tiles from it, and keep
  running while the head is still low after the spin. The next spin then runs back from the other quarter point.
- kite / flee_and_shoot / hit_and_run keep their own plan while it hovers but also run from the spin; hold never moves
  except to dodge. Evasion (head and hands) overrides every plan.
- **target_part "hands_first"**: shoots a visible hand (least life first) while one lives, then the head; movement
  still follows the head.
- **Summon**: `talk_to_npc {name: "Old Man", option: "curse"}` presses the Old Man's Curse button (night only; the
  command refuses by day or for another NPC). Not yet verified in game (see section 6).

## 3. Benchmarks

Engine scenarios (test instance 3, max time scale): `scripts/engine-test/scenarios/20-skeletron-flat.json` (stone
floor, arena 99 tiles wide) and `21-skeletron-platforms.json` (same + platform rows 5 and 10 up). Real loadout via
`dev_setup`, Ironskin drunk with `use_item`, Skeletron Head spawned 30 tiles above at 8 PM, `heal_below 0.5`,
`retreat_below 0`, `arena {x1: 1, x2: 99}`, at most 300 s. Run: `scripts/engine-test.sh -i 3 <file>`.

"damage taken" is the task's own count and misses the killing blow; kill time = game seconds from attack to the kill.

### Final code (quarter-point wait + spin run + low-head run), recommended params in bold

| variant | runs | kills | deaths | mean kill time s | mean damage taken | potions |
|---|---|---|---|---|---|---|
| **Musket, auto, target_part hands_first** (keep 12 and 16 pooled) | 16 | **15** | 1 | 85.4 | 59 | 0.3 |
| Platinum Bow + Jester's, auto, hands_first | 10 | **10** | 0 | 118.7 | 107 | 0.9 |
| Musket, auto, head only (keep 12) | 4 | 3 | 1 | 74.4 | 110 | 1.0 |
| Musket, auto, head only, keep 16 | 6 | 2 | 4 | 72.0 | 115 | 1.0 |
| Platinum Bow + Jester's, auto, head only | 4 | 1 | 3 | 98.6 | 144 | 1.3 |
| 2 platform rows, Musket, auto, hands_first | 3 | 3 | 0 | 90.2 | 97 | 1.0 |
| 2 platform rows, Musket, auto, head only | 4 | 2 | 2 | 65.8 | 93 | 0.8 |

Shooting the hands first costs ~12 s (Musket) to ~20 s (bow) but nearly removes the deaths: without the swipes the
player isn't knocked around and the spins are dodged cleanly. Platform rows neither help nor hurt measurably.

### Before the Skeletron code (generic boss kiting across the whole arena), 2 runs each

| variant | kills | deaths | kill time s | damage |
|---|---|---|---|---|
| bow auto | 0 | 2 | - | 178 |
| bow kite 15 | 0 | 2 | - | 146 |
| bow hold | 0 | 2 | - | 136 |
| bow flee_and_shoot 12 | 2 | 0 | 139.9 | 109 |
| musket auto | 2 | 0 | 96.8 | 87 |
| musket kite 15 | 0 | 2 | - | 98 |

Every death was at an arena end (one in the first try was a knockback off the sky arena's end and a fatal fall).

### Intermediate version (spin run, wait at the arena's middle), 3 runs each

| variant | kills | deaths | kill time s | damage |
|---|---|---|---|---|
| bow auto | 1 | 2 | 103.9 | 146 |
| bow flee_and_shoot 12 | 0 | 3 | - | 127 |
| musket auto | 3 | 0 | 73.3 | 74 |
| musket auto hands_first | 3 | 0 | 92.1 | 36 |
| musket kite 15 | 3 | 0 | 71.6 | 91 |
| musket hold | 0 | 3 | - | 112 |
| musket flee_and_shoot 12 | 1 | 2 | 78.2 | 106 |

hold dies at the second spin every time (~35 s): don't use it. Spins starting in the middle pushed the player to an
end (35-40 tiles), where the head coming back up hit hardest; hence the quarter points.

## 4. Recommended plan for instance 0

1. **Find the Dungeon** (section 5). Note the Old Man's position, go back to spawn or set a bed nearby if far.
2. **Arena** next to the entrance, on the surface, outside the Dungeon bricks: flat ground at least 100 tiles long
   (120 is safer), both ends on solid ground (no drop you can be knocked off: in the first sky test a knockback off the
   arena end killed by fall damage). Flatten bumps with mine_area or bridge dips with build_platforms on the ground row;
   no platform rows needed (they didn't help, see the table).
3. Daytime prep: craft and carry Ironskin Potions (and Regeneration / Swiftness if possible), 20+ Lesser Healing
   Potions, the Musket with 1000+ Musket Balls.
4. At dusk (7:30 PM), stand on the arena, `use_item {item: "Ironskin Potion"}`, walk to the Old Man (he must be within
   talk range, ~5 tiles), then:

```json
talk_to_npc {"name": "Old Man", "option": "curse"}
attack {"target": "boss", "weapon": "Musket", "ammo": "Musket Ball", "strategy": "auto",
        "target_part": "hands_first", "heal_below": 0.5, "retreat_below": 0,
        "arena": {"x1": <arena left x>, "x2": <arena right x>}}
wait_for_task {"timeout_s": 300}
```

   Start the attack as soon as Skeletron is on screen (target "boss" needs it visible). Check get_state between waits
   (life, potions, progress `CORNERED`). Fallback weapon if the Musket runs dry: Platinum Bow + Jester's Arrow (the
   task falls back by itself; `fallback: true` is the default).
5. If it goes wrong (below ~40 life with Potion Sickness, cornered): there is no running away from Skeletron (it flies
   through blocks and is faster than you while calm); dying just respawns you at spawn and it despawns. Retry next
   night: the Old Man offers Curse again after dawn.

## 5. Finding the Dungeon (fair)

- The Dungeon is always near one end of the world, on the opposite side from the Jungle (same side as the Snow biome
  in normal worlds). Here the Jungle is east (x ≈ 6190-7290) and the snow is west (x ≈ 2300-2900), and nothing was
  seen east up to the Corruption at x ≈ 7720: **walk west along the surface beyond the snow** (x < 2300), toward the
  world's left edge (the world is 8400 wide; the ocean is the last ~250 tiles).
- Signs: a brick tower (Blue / Green / Pink Brick) sticking out of the surface, and the Old Man standing at its
  entrance (find category npc, or get_entities, once on screen). `find {category: "block", name: "Blue Brick"}` (or
  Green/Pink) spots the bricks once they have been seen.
- Tools: `explore {direction: "left", distance: 150, surface: true}` repeatedly (follows the ground, never tunnels),
  checking get_map / find between legs. move_to swims across lakes; for a wide lake a Water Walking potion lets explore
  walk over it.
- Possible gaps (not tested here, the test world is a copy of the real one and walking it would leak the real
  layout): `explore surface` stops with "no visible surface" at a wide chasm or a lake/ocean edge, and the snow biome's
  ice slides; when that happens, use move_to to the farthest visible point, or build_platforms across. Don't enter the
  Dungeon (Guardians) and don't break Dungeon Bricks.

## 6. Not verified

- The Curse button (`talk_to_npc option "curse"`): compiled; thin glue around vanilla `NPC.SpawnSkeletron` (what the button calls in single player);
  it couldn't be tested in a sky scene (a spawned Old Man vanishes at once away from the Dungeon) and the test world's
  Dungeon is the real one's, which an agent must not look up. Verify at the real Old Man: the task result's `option`
  says "cursed", and get_state lists Skeletron.
- Hands in the Expert-only behaviours (skulls) don't apply: the world is Classic.
