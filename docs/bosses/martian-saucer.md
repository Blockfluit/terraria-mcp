# Martian Saucer (Martian Madness, Classic 1.4.4): real kit, 2026-12

**Verdict: with the real kit the Saucer is not worth fighting (2 kills in 10 tries at best). Run away from it: at
~180+ tiles it despawns (25 of 25 runs, no deaths).** Measured 2026-12-06 in test instance 2 with
`scripts/engine-test/gen-saucer-real-kit.py` → `221-saucer-real-kit.json`.

**The scene:** 400-wide grass ground in the sky at 0.57 × the surface depth (no Harpies), by day, natural spawns and a
Martian Madness (`dev_setup invasion: "martians"`: Grays, Officers, Drones, Walkers come in as in the real event; the
Saucer runs were 1500 tiles from the spawn, so few of them), the Saucer (`MartianSaucerCore`) spawned 20 tiles away, instance 0's window (75 tiles across).

**The kit:** 500 life; Chlorophyte Helmet, Plate Mail, Greaves; Band of Regeneration, Hermes Boots, Cross Necklace,
Cloud in a Bottle (Warding), Harpy Wings (Guarding); Hallowed Repeater + Chlorophyte Arrows; 15 Greater Healing;
Ironskin, Regeneration, Swiftness, Archery, Heart Lamp, Cozy Fire. Reflexes: quick heal 0.6, auto-defend on.

## The fight (engine + 1.4.4 source)

- **Core** (10000 life, the boss bar) can't be hurt while any of its 4 guns lives: 2 **Turrets** (~5000 each, Saucer
  Laser) and 2 **Cannons** (3500 each, Martian Rockets). ~26600 life in all; this kit deals ~330/s (god-mode kill
  in 80 s).
- After the guns: the core is open and sweeps the **Deathray** sideways over the player.
- **What passes through blocks** (projectile `tileCollide`, engine): **Martian Deathray: through tiles. Martian
  Rocket: through tiles** (homing). Saucer Laser: stopped by tiles. So a house or a roof doesn't shelter you.
- **Despawn:** it never flees on its own while you live, but an NPC that far off screen times out: every run that
  kited across a 380-wide arena (auto, kite 24, flee_and_shoot) left it 180-220 tiles behind and it vanished in
  24-48 s.

## Results (5 runs each unless noted)

| Variant | Kills | Deaths | Despawned | Life s |
|---|---|---|---|---|
| open ground, `auto` / `kite 24` / `auto` Unholy, arena 380 wide | 0 | 0 | 15 | 32-48 |
| **open ground, `flee_and_shoot`, arena 380 wide** | 0 | 0 | **5** | 24 |
| open ground, `auto` / `kite 24`, arena 60 wide (3 + 5 / 3) | 0 | 11 | 0 | ~50 |
| open ground, `hold` (3) | 0 | 3 | 0 | 33 |
| arena 60 wide + Endurance + Wrath | 0 | 5 | 0 | 47 |
| **open ground, `flee_and_shoot`, arena 120 wide (10)** | **2** | 8 | 0 | 59-71 |
| under a 40-wide roof, `hold` | 0 | 5 | 0 | 52 |
| inside a wooden house with 1-tile windows, `hold` | 0 | 5 | 0 | 65 (Deathray through the roof) |

~15-20 hits a life (Rockets, Saucer Laser, Deathray ≈ 1/3 each, plus Martian Laser Rays), one Greater Healing a
life (Potion Sickness). The guns die at ~40-60 s, about when the player does.

## The rules that matter (1.4.4 source, decompiled from tModLoader.dll)

- **The Saucer doesn't keep its damage across a death.** With its target dead it sets `ai[0] = -1`, climbs and calls
  `EncourageDespawn(10)`: it is gone before the respawn. The next one has full life. It must die within one life.
- **The invasion never ends by itself.** Only kills lower its size. Its centre always drifts to the world spawn
  (`Main.UpdateInvasion`), and its enemies spawn only near a player within 3000 px (~187 tiles) of that centre and
  above `worldSurface` + one screen. Far away or underground: no new Martians; the ones out despawn like other mobs;
  the progress stays.

## Ending the invasion (`gen-martians-real-kit.py` → `222-martians-real-kit.json`)

The same kit on a 400-wide stone floor 280 tiles above the world spawn (the invasion's centre), Saucers included. Each
run is one life from a full invasion (2 runs each, a first round at 1500 tiles from the spawn spawned too little to
count):

| Variant | Life s | Invasion done per life | Hit by |
|---|---|---|---|
| open floor, `attack all` kite | 12, 45 | 13%, 20% | Ray Gunner Laser Rays, Brain Scrambler bolts |
| **2x3 stone box, 1-tile windows both sides at the middle row, auto-defend turret (`wait` 30 s)** | **258, 423** | **39%, 72%** | Tesla Turret bolts, Martian Drones, a Saucer late on |
| the same + Battle + Water Candle | 130, 274 | 17%, 40% | the same |

So ~1-2 lives in the box for a half-done invasion, against ~3-4 on open ground. The box is the pirates' bunker
([invasions.md](../playbooks/invasions.md)); most Martian shooters fire only with vanilla `CanHit`, which treats a 1-tall
gap as closed. Tesla Turrets (built by Engineers), Drones and the Saucer's Deathray and rockets still get in.

## What changed in the mod

- `attack {target: "boss"}` finds the Saucer (before: "no boss is alive", its core can't be hurt) and shoots its guns
  first, least life first, then the core (`SaucerRules`, Core, tested; an attack on a gun or the hull id means the
  whole Saucer).
- `dev_setup invasion: "martians"` (test instances).

## Call sequence for instance 0

0. **Ending the invasion:** leave the zone (190+ tiles from the spawn, or underground) until the camp has despawned. Then
   on flat ground 5-15 tiles from the spawn bed (so a death respawns next to the box): `set_reflexes {auto_defend: true,
   quick_heal_threshold: 0.6, weapon: "Hallowed Repeater", ammo: "Chlorophyte Arrow", emergency_item: ""}`, `shelter
   {mode: "box", window: "sides", item: "Stone Block"}`, then `wait {seconds: 30}` again and again. A Tesla Turret in
   view: `attack` it by id. When a Saucer comes and life is under ~50%, a death costs nothing (the progress stays,
   the Saucer leaves); otherwise run 190+ tiles off.
1. **Don't fight the Saucer in town.** When `get_state` lists the Martian Saucer: `move_to` 200+ tiles away along the surface
   (any direction away from it; Hermes Boots), keep moving until it is gone from the boss list (~30 s), then come back.
   The rest of the invasion (Grays, Officers, Walkers) is fine to fight with auto-defend.
2. **If it must die** (its loot: Influx Waver, Xenopopper, Laser Machinegun, Charged Blaster Cannon, Electrosphere
   Launcher, Cosmic Car Key): only on open flat ground ~120 tiles wide, full life, no Potion Sickness, buffs on:

```json
attack {"target": "boss", "weapon": "Hallowed Repeater", "ammo": "Chlorophyte Arrow", "strategy": "flee_and_shoot",
        "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X-80, "x2": X+40}}
```

   Expect ~1 kill in 5 lives. Never inside a house or under a roof: the Deathray and the rockets pass through.
