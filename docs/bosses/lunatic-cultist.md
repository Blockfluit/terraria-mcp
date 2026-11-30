# Lunatic Cultist: plan and benchmarks

The Lunatic Cultist is the boss after [Golem](golem.md) in the [hardmode plan](../hardmode-plan.md). I measured it in
test instance 3, a throwaway world copy with `dev_setup hardmode, downed {skeletron, golem, plantera}`, drawing off
and max time scale. The benchmarks are `scripts/engine-test/scenarios/80-cultist-*.json`. The arena is built from
scratch in the sky (a 320-wide stone floor, 0.45 × the surface depth, open sky). The ritual is started there by
`dev_setup cultist_ritual` (vanilla's own `CultistRitual.TrySpawning` at that spot). The copy's own Dungeon entrance
was never looked at: the world's own ritual is removed with `despawn` before each run, and nothing about where it was
is written down.

## TL;DR

- **Kill the devotees, then fight on open flat ground.** The Cultist rises from the tablet when the last Lunatic
  Devotee dies. Every run here was won on a plain 320-wide floor in the open sky, no platforms.
- **Best kit: 3 of 3 kills in ~115 s, 0-1 potion.**
  - **Weapon:** Venus Magnum + **Crystal Bullets** (not homing Chlorophyte: those lost a run and took 50% longer).
    Megashark + Crystal Bullets also won 6 of 6, in ~210 s with ~3 potions.
  - **Strategy:** `auto` (or `kite` 24: same result with the Megashark).
  - **Kit:** Shroomite armour, Angel Wings + Lightning Boots, 500 life, Ranger Emblem, Cross Necklace, Philosopher's
    Stone; Ironskin, Regeneration, Endurance, Swiftness, Wrath, Lifeforce, Rage; Heart Lantern + Campfire.
  - **Without** the accessories and Wrath/Rage/Lifeforce/Heart Lamp/Campfire: 0 of 5 (Megashark), died at 150-320 s.
- **What the mod does:** `attack target "boss"` shoots only the real Cultist, never a decoy; it shoots out to 50
  tiles (the usual 20 let a Megashark fire ~8% of the fight); during the **ritual** it goes to the far side of the
  real one and shoots it, which breaks the ritual before it summons anything; when the Cultist teleported out of
  sight it flies up toward the last sighting.
- attack: `{"target": "boss", "weapon": "Venus Magnum", "ammo": "Crystal Bullet", "strategy": "auto",
  "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}`.
- **Its death starts the Lunar Events at once** ([lunar-pillars.md](lunar-pillars.md)).

## The boss (Classic, 1.4.4)

Facts from the wiki ([Lunatic Cultist](https://terraria.wiki.gg/wiki/Lunatic_Cultist)) and the engine (`dev_npcs`
sampled every ~0.1 s wall during fights).

| NPC | Type | Life | Notes |
|---|---|---|---|
| Mysterious Tablet | 437 | 400 | Can't be hurt. The ritual's centre; the Cultist rises from it |
| Lunatic Devotee | 438 | 400 | Defense 0, no damage. Engine: 2 per ritual (the wiki says four cultists; here 2 devotees + up to 4 Cultist Archers) |
| Cultist Archer | 379 | 210 | Defense 14, arrows (45). Auto-defend shoots them |
| **Lunatic Cultist** | 439 | 32000 | Defense 42 (27 below half), contact 50, the boss |
| Ancient Cultist (decoy) | 440 | 10000 | A hit kills it and finishes the ritual. Can't be hurt in formation |
| Phantasm Dragon | 454-459 | 10000 | A worm, head contact 100, body 50 |
| Ancient Vision | 521 | 2000 | Slow flyer, contact 90 |
| Ancient Light | 522 | | Below half life: volleys of 5 that pass through blocks and explode |

- **The ritual spawn:** after Skeletron and Golem, `CultistRitual` puts the tablet and the devotees at the Dungeon
  entrance. Engine: nothing spawns with the player within ~50 tiles (it spawned with the player 146 and 446 tiles
  away), the devotees and archers come in over the next seconds, and only one ritual exists in the world at a time.
- **The fight starts** when every devotee is dead (auto-defend killed them in my first try: walking up to them with
  auto-defend on starts the fight). The Cultist can't be hurt while it rises (`dontTakeDamage`).
- **Its loop** (`ai[0]`): 0 hover, 1 teleport (can't be hurt), 2-4 and 6-7 attacks (Fireballs, Ice Mist, Lightning
  Orb, Ancient Light), **5 = the ritual**. It teleports ~25-40 tiles above the player, often just past the top of the
  screen (fair vision's screen is ±34 rows).
- **The ritual** (`ai[0]` 5, ~400 ticks ≈ 7 s): the real one stands still on a ring with the decoys; the decoys can
  be hurt then. Sampled: with the old behaviour the real one's life never changed during a ritual, so every ritual
  completed: by the end 6 decoys and up to 10 Ancient Visions were out. The decoys that survive fly with it in
  formation (can't be hurt) and shoot Shadow Fireballs.
- **Telling the real one from a decoy** is fair: it looks different (pointed eyes, a line on the hood, no light) and
  its hover shows its true life (decoys 10000/10000). The mod uses the NPC type for that visible difference.

## What the mod does for it

- **Targeting** (`CultistRules`, Core, tested; glue in `AttackTask`):
  - `target "boss"` finds the Cultist even while it can't be hurt (`LongBosses`, also used for Golem, Moon Lord's
    core and the pillars). A decoy is never the boss and never picked: an id of one maps to the real Cultist.
  - What gets shot: the real Cultist in sight and line of sight. With `kill_minions`, when it can't be shot: its
    summons (Ancient Light first, then a Vision, then the dragon). Decoys never, also not by the minion focus.
  - **Range:** the Cultist and Moon Lord's pieces are shot out to 50 tiles (`AttackTask.LongFireTiles`). Before, the
    20-tile limit of ordinary fights held fire most of the time: round 1 below, ~250 bullets in 300 s.
- **Movement** (`CultistRules.Goal` → `BossMoveInputs.Goal`, `BossMovement`):
  - **The ritual in sight:** head for the point 14 tiles out from the ring's centre beyond the real one (from there
    no decoy is between the gun and it), flying with wings.
  - **Out of sight for 0.5 s** (a teleport above the screen): toward the last sighting, flying up until 24 tiles
    below it; given up after 10 s.
  - Evasion still overrides both.
- **Progress:** `RITUAL (N decoys): shooting the real one breaks it ...`, `N decoys in formation`, `summons: Phantasm
  Dragon, 2 Ancient Visions, 5 Ancient Light`, `heading to (x,y)`.
- `get_boss_info {boss: "cultist"}`: `BossFacts.LunaticCultist`, defeated = `NPC.downedAncientCultist`.
- **Dev (test instances only):** `dev_setup cultist_ritual {x, y}` (the player must be ~100+ tiles away; it resets the
  ritual timers and any invasion), `downed {skeletron, plantera, golem, cultist, solar, vortex, nebula, stardust,
  moonlord}` (the runner resets the ones a scenario set), `lunar_event true|false`, `pillar_shields {...}`,
  `boss: "Moon Lord"` (the Celestial Sigil's countdown).

## Benchmarks

**Every run:** the real flow from the ritual: `dev_setup cultist_ritual` 140 tiles away, `wait` 20 s, two `move_to`
legs to the ritual, `attack target "all"` on the devotees and archers (Megashark + Chlorophyte), `await boss_visible`,
then the attack below (`heal_below 0.6`, `retreat_below 0`, arena = the floor, up to 420 game s). 500 life,
Shroomite Helmet + Breastplate + Leggings, Angel Wings, Lightning Boots, 20 Greater Healing Potions, Ironskin,
Regeneration, Endurance, Swiftness. No natural spawns. **"kit"** adds the Ranger Emblem, Cross Necklace and
Philosopher's Stone, plus Wrath, Lifeforce, Rage, Heart Lamp and Cozy Fire.

Round 1, before the fire range fix (20 tiles):

| Variant | Runs | Kills | Deaths | Damage | Hits | Potions | Left % |
|---|---|---|---|---|---|---|---|
| Megashark + Crystal, kite 24 | 3 | 0 | 3 | 1452 | 43 | 3.7 | 72 |
| Megashark + Chlorophyte, kite 24 | 2 | 0 | 2 | 1630 | 45 | 4.5 | 87 |
| kit, Megashark + Crystal, kite 24 | 3 | 0 | 1 (2 timeouts) | 2135 | 54 | 7.3 | 27 |
| kit, Megashark + Crystal, auto | 3 | 1 | 2 | 1960 | 47 | 5.7 | 18 |

Round 2, shooting out to 50 tiles (the shipped behaviour):

| Variant | Runs | Kills | Deaths | Kill s | Damage | Hits | Potions | Left % |
|---|---|---|---|---|---|---|---|---|
| Megashark + Crystal, kite 24 | 3 | 0 | 3 | died 194-325 | 1354 | 40 | 4.0 | 27 |
| Megashark + Chlorophyte, kite 24 | 2 | 0 | 2 | died 153-265 | 1202 | 38 | 3.0 | 71 |
| kit, Megashark + Crystal, kite 24 | 3 | **3** | 0 | 210 | 1104 | 27 | 2.7 | 0 |
| kit, Megashark + Crystal, auto | 3 | **3** | 0 | 219 | 1183 | 32 | 3.7 | 0 |
| **kit, Venus Magnum + Crystal, auto** | 3 | **3** | 0 | **117** | **434** | **13** | **0.7** | 0 |
| kit, Venus Magnum + Chlorophyte, auto | 3 | 2 | 1 | 182 | 864 | 22 | 1.3 | 3 |

(One Megashark + Chlorophyte run in each round failed before the fight: the boss didn't show within 30 s.)

God-mode probe before both fixes (one run each, 420 s, no kill): 277-477 hits, mostly the Phantasm Dragon and
Ancient Visions (~100 each), the boss lost 1-20%. With the goal and the range fix one god-mode run killed it.

**What the numbers say:**

- **Shooting range was the biggest lever.** At 20 tiles the gun was silent most of the fight (the Cultist hovers
  20-40 tiles away); at 50 the kit wins every time.
- **Breaking the ritual** keeps the summons away: in round 2 the hits are Fireballs, Lightning Orb Arcs and Ice Mist
  (~10 each), the dragon and visions are gone from the hit lists.
- **Damage per hit matters:** Venus Magnum (high damage per shot against defense 42) halves the fight against the
  Megashark and the hits with it.
- **Homing bullets are worse** (Chlorophyte: slower, one death): they curve into decoys and summons.
- **The kit is required:** without the accessories and the extra buffs every run died.

## Plan for instance 0

Play fair throughout. The Dungeon entrance is where the player found the Old Man; nothing here says where it is.

1. **After Golem.** `get_boss_info {boss: "cultist"}`: Golem `defeated` true.
2. **Gear.** Shroomite armour (Shroomite Bars: Chlorophyte Bar + Glowing Mushrooms at an Autohammer, from the
   Truffle) or Chlorophyte, wings + Lightning Boots, 500 life, **Venus Magnum** + 1000 **Crystal Bullets** (a fight
   used ~250-450), 15 Greater Healing Potions. Accessories: Ranger Emblem, Cross Necklace, Philosopher's Stone.
   Potions: Ironskin, Regeneration, Endurance, Swiftness, Wrath, Lifeforce, Rage; a Heart Lantern and a Campfire.
3. **Be ready for the Lunar Events before the kill:** they start the moment it dies (see
   [lunar-pillars.md](lunar-pillars.md)): more bullets, potions and buffs at home.
4. **At the Dungeon entrance** (walk there with `explore`/`move_to`): `get_entities` shows the Mysterious Tablet,
   the Lunatic Devotees and Cultist Archers. Look at the ground around it: flat and open is what was measured. Place
   the Heart Lantern and the Campfire a bit away from the tablet.
5. **Start it:** drink the potions with `use_item`, then

```json
attack {"target": "all", "radius": 40, "weapon": "Venus Magnum", "ammo": "Crystal Bullet"}
attack {"target": "boss", "weapon": "Venus Magnum", "ammo": "Crystal Bullet", "strategy": "auto",
        "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 240}
```

   The second call is refused while no Cultist is alive yet (`no boss is alive`): repeat it after a second. Once it
   is alive `attack` takes it even off screen and waits up to 20 s for it to come into view.
6. **After the kill:** pick up the Ancient Manipulator; the pillars' icons appear on the map (`get_state.lunar`).
7. **If it goes wrong:** the devotees come back ~12 in-game hours later. Before a retry: the full kit.

## Gaps

- **The arena** was an open sky floor. The real Dungeon entrance has the Dungeon's walls and spikes nearby and the
  surface's terrain around it; a walk-through of a cramped spot wasn't measured.
- **Natural spawns** were off. On the surface at night enemies would add to it (fight by day).
- **The ritual goal alone** wasn't measured separately from the range fix (both changed between the rounds).
- **Ancient Light** is only dodged; `kill_minions` would shoot it when the Cultist can't be shot (not benchmarked).
