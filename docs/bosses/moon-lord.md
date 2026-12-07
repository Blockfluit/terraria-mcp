# Moon Lord: plan and benchmarks

Moon Lord is the last boss: it comes after the four [Celestial Pillars](lunar-pillars.md). I measured it in test
instance 3 (a throwaway world copy, drawing off, max time scale) with `scripts/engine-test/scenarios/82-moon-lord-*.json`:
a 600-wide stone sky bridge in the open sky, built from scratch, Moon Lord summoned with `dev_setup boss "Moon Lord"`
(the Celestial Sigil's call, `WorldGen.StartImpendingDoom`: the 12 s countdown, then it appears over the player).

**Next fight in instance 0: see [No Honey (2026-12-07)](#no-honey-2026-12-07)** (no honey found: Endurance + head
first, the real 200-wide arena, `set_reflexes keep_buffs ["Endurance Potion"]`: [LLM steering](#llm-steering-2026-12-07)) and [Instance-0 kit (2026-12-07)](#instance-0-kit-2026-12-07) (the character's exact gear
and buffs). No Chlorophyte left: [Ammo without Chlorophyte](#ammo-without-chlorophyte-2026-12-07) (Cursed Bullets, carry 2000). Older: [Real kit (2026-12)](#real-kit-2026-12) (Hallowed Repeater, Chlorophyte, 500 life).

## TL;DR

- **Won 3 of 3 in ~5 min** with a **defensive kit** and `kite` 24 + `target_part "hands_first"`:
  - **Armour:** Beetle Helmet + Shell + Leggings (defense, not damage).
  - **Accessories:** Angel Wings, Lightning Boots, Frozen Turtle Shell, Cross Necklace, **Charm of Myths**.
  - **Weapon:** Vortex Beater + Chlorophyte Bullets (18 Vortex Fragments at the Ancient Manipulator: the Vortex
    Pillar's drop). 20 Super Healing Potions (~6 a fight), 500 life, all the Cultist kit's buffs.
- **With the damage kit** (Shroomite + Ranger Emblem + Philosopher's Stone) **every run died** in 56-137 s (0 of 18):
  ~1000 damage taken before the eyes were half down. A Beetle kit without the Charm of Myths lived 210-270 s and got the
  core to 31-65% (0 of 3).
- **What the mod does:** `attack target "boss"` (= the core): shoots an open eye (head first by default, hands first
  with `hands_first`), then the core once all three eyes are down; never the invincible True Eyes; the **Phantasmal
  Deathray** is dodged as a sweeping beam (`BeamThreat`); shoots out to 50 tiles. Progress shows each eye's life,
  `core shut`/`CORE OPEN`, True Eyes and `DEATHRAY`.
- attack: `{"target": "boss", "weapon": "Vortex Beater", "ammo": "Chlorophyte Bullet", "strategy": "kite",
  "keep_distance": 24, "target_part": "hands_first", "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}`.
- **Ammo (real death 2026-12-07):** the Vortex Beater burns **~3.6 Chlorophyte Bullets a second** (engine, N18 call,
  218 in 60 s; nothing else takes ammo, a full pack with trash_when_full included) = ~1100 a 5-min fight. Check the
  stack right before the Sigil: auto-defend with set_reflexes ammo Chlorophyte spends it on pillar mobs too (instance 0
  started the fight with ~65 left, gone in 18 s). When the named ammo runs out the same gun now fires other
  unreserved bullets (Musket Balls) with a weapon_switch event instead of stopping / switching to the Nimbus Rod.
  Engine: `253-moon-lord-ammo-*`.

## Instance-0 kit (2026-12-07)

**Verdict:** with the Deathray fix below, the character's gear as it is wins **19 of 20** with a real Honey pool and
**Super Healing Potions** (K5). Super Healing matters here: with Greater Healing only it is 9 of 20 (K6). **Charm of Myths**
in place of the Band of Regeneration makes it safer (20 of 20 with Super, 8 of 10 with Greater only); a Frozen Turtle
Shell in place of the Cloud in a Bottle also won 10 of 10 but takes ~1 min longer. Bring **10 Super Healing Potions**
(a win used 3-5, at most 7 with the Charm and the Shell): 3 crafts = 12 Greater Healing + 3 of each fragment.
Measured in test instances 2 and 3 with `gen-moonlord-real-kit.py` → `249-moon-lord-instance0-kit-*.json`, 10 runs a row,
one life a run, 2026-12-07.

**The kit:** 500 life; Beetle Helmet, Beetle Shell, Beetle Leggings; Harpy Wings (Guarding); Band of Regeneration,
Hermes Boots, Cross Necklace, Cloud in a Bottle (all Warding); Vortex Beater + Chlorophyte Bullets (~1050 a fight).
Buffs: Ironskin, Regeneration, Swiftness, Endurance, Archery (does nothing for bullets), Well Fed, Heart Lantern,
Campfire. No Lifeforce, Wrath or Rage. Reflexes: quick heal 0.6.

**The arena:** a 400-wide row of Wood Platforms (one layer) in the open sky, the Heart Lantern and Campfire in the middle
(100 wide is as good: f2). **The Honey pool:** 9 wide and 2 deep, sunk under the platform row where the fight starts:
take out 9 platforms, put stone under them (11 wide, 3 rows down) and on both sides (rows 1-2), fill it with honey. Stand
in it when you use the Sigil. The kite crosses it now and then; a dip gives Honey only for a short time after leaving the pool.

**The call** (the same as before):

```json
attack {"target": "boss", "weapon": "Vortex Beater", "ammo": "Chlorophyte Bullet", "strategy": "kite",
        "keep_distance": 24, "target_part": "hands_first", "heal_below": 0.6, "retreat_below": 0,
        "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 420}
```

| Row | Change from the kit above | Wins | Fight s (median) | Potions (mean, max) | Damage taken / s |
|---|---|---|---|---|---|
| K0 | Honey as a 20-minute buff (optimistic), Super Healing | 9/10 | 304 | 3.5, 5 | 6.8 |
| K2 | K0, 20 Greater Healing instead of Super | 10/10 | 311 | 3.9, 5 | 6.6 |
| K1 | no Honey at all, Super Healing | 6/10 | 305 | 3.8, 5 | 6.8 |
| K5 | **the real Honey pool**, Super Healing | 4/10; **19/20 after the fix** | 289; 310 | 3.5, 5; 3.9, 5 | 6.9; 6.3 |
| K6 | the real Honey pool, Greater Healing | 4/10; 9/20 after the fix | 261; 272 | 3.3, 5; 3.0, 5 | 6.5; 6.5 |
| **K7** | **K5 + Charm of Myths (for the Band of Regeneration)** | **10/10, again 10/10** | 312 | 4.4, 6 | 6.4 |
| K3 | K0 + Charm of Myths | 10/10 | 311 | 3.5, 4 | 6.4 |
| K8 | K5 + Frozen Turtle Shell (for the Cloud in a Bottle) | 10/10 | 366 | 4.9, 6 | 6.4 |
| K10 | K7 + Frozen Turtle Shell (for the Cloud in a Bottle) | 10/10, again 10/10 | 356 | 5.7, 7 | 6.9 |
| K11 | K7 with Greater Healing only (after the fix) | 8/10 | 309 | 4.8, 6 | 6.5 |
| K9 | K5 + Lifeforce | 9/10 | 312 | 3.6, 4 | 6.4 |
| K4 | K0 + Frozen Turtle Shell (for the Cloud in a Bottle) | 10/10 | 344 | 4.2, 5 | 6.9 |

(Rows without "after the fix" ran before the Deathray fix below; K7 again, K10 again and K11 after it.)

**What the numbers say:**

- **Honey decides the gear-as-is fight:** 9 of 10 with Honey all fight long, 6 without any, 4 with the real pool. The pool
  gives Honey only for a short time after each dip, so plan for the pool rows (K5, K6), not K0.
- **Charm of Myths** (Band of Regeneration + Philosopher's Stone at a Tinker's Workshop) is worth the most: potion
  sickness drops from 60 s to 45 s, so one more potion fits in a fight. 20 of 20 with the pool. The Philosopher's Stone
  drops from Mimics (Hardmode, ~14%).
- **Frozen Turtle Shell** (Ice Golem, blizzard in the Snow biome) is the other option: 10 of 10 but ~55 s longer. The
  Cloud in a Bottle is the slot to give up (the Harpy Wings already fly).
- **Super vs Greater Healing:** with Honey all fight long no difference (K0 9 vs K2 10), but with the real pool Super
  Healing wins far more (after the fix: K5 19/20 vs K6 9/20; with the Charm 10/10 vs K11 8/10). Potion sickness allows
  ~one potion a minute, so each potion's 200 against 150 adds up.
- **Lifeforce** helps less than the Charm (9 of 10).
- **Where the damage comes from:** the Deathray ~39%, Phantasmal Spheres ~26%, Phantasmal Eyes ~24%, Bolts ~9%,
  True Eyes 2% (all rows alike). The deaths came at 235-295 s with the core 5-80% left.

**Fixed: dodging into the Deathray.** A new hit context (`dx` and `cross` in BENCH `[hits while: ...]`: how fast the
beam's crossing point moves along the player's row) showed that half of the Deathray hits came from the player moving
into the beam (654 hits over 40 runs: 25% running after a slower beam and catching it, 25% running into it against its
sweep, 34% the beam caught up, 14% standing). When no move is clear of every threat, the evasion took the move whose
first contact came latest, whatever it touched: often a Bolt avoided and the Deathray (~50 a hit, often twice) taken.
Now Deathray points are heavy (`EnemyMotion.Heavy`) and a move that touches one loses to any move that only touches
something else (`Evasion.HeavyContactCost`; test `NoMoveIsClear_KeepsOutOfTheHeavyBeam_RatherThanTheLatestContact`).

| Row (same build otherwise) | Before: wins | Deathray hits / run | After: wins | Deathray hits / run |
|---|---|---|---|---|
| K5 real pool, Super Healing | 4/10 | 16.0 | **19/20** | 15.2 |
| K6 real pool, Greater Healing | 4/10 | 14.4 | 9/20 | 13.3 |
| K1 no Honey, Super Healing | 6/10 | 15.9 | 6/10 | 14.5 |
| all three | 14/30 (47%) | 15.4 | 34/50 (68%) | 14.5 |

Deathray hits fell ~6-9% in every row, and the share from moving into the beam stayed about half (52% after): the beam
is often in the way of every move. The win gain is clear in K5 only; K6 and K1 moved within noise. Kept: it never chose
worse in the tests and costs one forecast per maneuver only while a Deathray is on screen.

**What matters, in order:** Beetle armour + Vortex Beater (as before), the Honey pool, 10 Super Healing Potions, then
Charm of Myths (the margin; it is what makes Greater Healing enough), then a Frozen Turtle Shell. Not needed: Lifeforce,
Wrath, Rage, a 400-wide arena (100 wide is as good).

## No Honey (2026-12-07)

Instance 0 found no honey. **Verdict: drink an Endurance Potion and shoot the head first (`target_part "head"`): 39 of 40
without Honey and without new gear (N18), against 4 of 20 for the old call without Endurance (N0).** A Charm of Myths or
a Frozen Turtle Shell together with Endurance won 20 of 20 (N15, N16). Without Endurance, the Charm of Myths alone is
18 of 20 (N1), the Charm + Frozen Turtle Shell 20 of 20 (N3). Endurance lasts 4 minutes, the fight ~5: re-drink it
(below). Arena: the one 200-wide row as built; wider or a second row didn't help.

**The scene:** the real arena: one platform row 200 wide (`arena` = its ends minus 5), Pearlstone (Hallow) ground 13
below, Heart Lantern + Campfire buffs. The character's gear (Beetle Helmet/Shell/Leggings, Harpy Wings, Band of
Regeneration, Hermes Boots, Cross Necklace, Cloud in a Bottle), Vortex Beater + Chlorophyte Bullets, 19 Super + 53
Healing Potions, buffs Ironskin, Regeneration, Swiftness, Well Fed (no Endurance, no Archery: it does nothing for
bullets). Quick heal 0.6. 20 runs a row (A0 and A4: 40), one life a run, test instances 2 and 3 on feat/v1 e20503c (after the Deathray
fix); `gen-moonlord-real-kit.py` → `250-moon-lord-no-honey.json` (rows N*).

**The call** (with 2-3 Endurance Potions in the inventory; see [LLM steering](#llm-steering-2026-12-07)):

```json
set_reflexes {"quick_heal_threshold": 0.6, "keep_buffs": ["Endurance Potion"]}
attack {"target": "boss", "weapon": "Vortex Beater", "ammo": "Chlorophyte Bullet", "strategy": "kite",
        "keep_distance": 24, "target_part": "head", "heal_below": 0.6, "retreat_below": 0,
        "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 420}
```

| Row | Change from the kit above (call: kite 24 hands_first unless named) | Wins | Fight / life s (median) | Potions (mean, max) | Damage taken / s | Deathray share |
|---|---|---|---|---|---|---|
| N0 | as is, no Endurance | 4/20 | 228 | 3.0, 4 | 7.35 | 42% |
| N4 | + Endurance | 11/20 | 300 | 3.5, 5 | 6.60 | 39% |
| N10 | head first | 10/20 | 295 | 3.6, 5 | 6.70 | 35% |
| **N18** | **+ Endurance, head first** | **19/20, again 20/20** | 300 | 3.6, 5 | 6.0 | 33% |
| N19 | N18 with heal_below 0.7 | 17/20 | 304 | 4.0, 5 | 6.03 | 34% |
| N20 | N18, Endurance runs out 225 s into the fight (not re-drunk) | 16/20 | 299 | 3.6, 5 | 6.37 | 34% |
| N1 | + Charm of Myths (for the Band of Regeneration) | 18/20 | 303 | 5.3, 6 | 7.09 | 40% |
| N17 | + Charm of Myths, head first | 17/20 | 301 | 4.8, 6 | 6.93 | 35% |
| N15 | + Charm of Myths + Endurance | 20/20 | 306 | 5.0, 6 | 6.57 | 38% |
| N2 | + Frozen Turtle Shell (for the Cloud in a Bottle) | 16/20 | 326 | 4.5, 5 | 6.74 | 38% |
| N16 | + Frozen Turtle Shell + Endurance | 20/20 | 331 | 4.5, 5 | 6.25 | 36% |
| N3 | + Charm of Myths + Frozen Turtle Shell | 20/20 | 328 | 5.9, 7 | 7.03 | 39% |
| N5 | a 400-wide row | 7/20 | 277 | 3.5, 5 | 7.22 | 42% |
| N6 | a second row 8 above | 6/20 | 228 | 3.1, 4 | 7.32 | 44% |
| N7 / N8 / N9 | kite 20 / 28 / 32 | 4 / 3 / 2 of 20 | 233-255 | 3.0, 5 | 7.3 | 39-43% |
| N11 | flee_and_shoot | 5/20 | 273 | 3.5, 5 | 7.30 | 43% |
| N13 / N14 | heal_below 0.7 / 0.8 | 8 / 5 of 20 | 278 / 242 | 3.8, 5 | 7.2 / 7.5 | 42-44% |

**What the numbers say:**

- **Endurance** (10% less damage) is worth the most for its price: 4 → 11 of 20 alone. It is a potion (Bottled Water +
  Blinkroot + Armored Cavefish at an Alchemy Table / Placed Bottle), lasting 4 minutes: drunk just
  before the Sigil it runs out ~225 s into a ~300 s fight, and that cost 4 of 20 (N20: 16/20, the losses with the core
  2-23% left). **Don't re-drink it with `use_item` + a new attack call** (measured: no better than letting it run
  out); set `keep_buffs: ["Endurance Potion"]` before the fight instead, see [LLM steering](#llm-steering-2026-12-07).
  Bring 2 (better 3).
- **Head first** (the wiki's advice: the head fires the Deathray and the Phantasmal Bolts) cut the Deathray's share
  from 42% to 35% and won 10 of 20 alone; with Endurance 39 of 40. With the Charm of Myths it changed nothing (17 vs 18).
- **Charm of Myths** (Band of Regeneration + Philosopher's Stone from Mimics, ~1 in 7, at a Tinker's Workshop): potion
  sickness 45 s instead of 60 s, so ~5 potions a fight instead of 3. **Frozen Turtle Shell** (Ice Tortoises in the
  Hardmode underground Snow, 1 in 50) also works, ~25 s longer fights. Either one with Endurance: 20 of 20.
- **Healing is limited by Potion Sickness, not the threshold:** most quick heals fire as soon as the sickness ends,
  already well under 60%; heal_below 0.7/0.8 drank barely more (3.8 vs 3.0) and didn't win more (8 and 5 of 20; with
  Endurance + head first 17 of 20, N19). Keep 0.6.
- **The arena:** 200 wide is enough; 400 wide (7/20) and a second row 8 above (6/20) are within noise of N0. Keep the
  one row.
- **Natural spawns don't matter during the fight:** vanilla spawns nothing within ~281 tiles of the Moon Lord's Core
  ([NPC spawning](https://terraria.wiki.gg/wiki/NPC_spawning)); one N12 run with spawns on over Pearlstone saw no
  Hallow enemy. Clear the Pixies before using the Sigil.
- **Summon in daytime, not over Hallow if possible (instance-0 death, 2026-12-07):** the Sigil at ~11:30 PM over the
  Pearlstone arena; the Empress of Light joined and did ~570 of the 1015 damage (Sun Dance, Everlasting Rainbow,
  Prismatic Bolt), death at 112 s. In 1.4.4 she only comes when the player kills a **Prismatic Lacewing** (Hallow surface
  critter, only 7:30 PM to midnight, despawns outside the Hallow), and stray bullets hit critters. The mod now holds fire
  while a visible Lacewing is within 3 tiles of the line of fire (out to 25 tiles past the aim point), every task's
  progress and a recent event warn when one is in view, and killing one logs a sticky recent event. A **Guide to
  Critter Companionship** in the inventory (Zoologist, 5 gold) stops all player damage to critters: buy it if a
  Zoologist lives in town.
- **Damage by source (N0):** Deathray 42%, Phantasmal Spheres 25%, Phantasmal Eyes 22%, Bolts 10%, True Eyes 2%. ~90% of
  the hits land while airborne (the kite flies most of the time). Deaths came with the core 6-100% left.
- K1 above (6 of 10, no Honey) had Endurance; N4 (11 of 20) is the same within noise. N0's 4 of 20 is the honest
  number for the character as it is now.

## LLM steering (2026-12-07)

**Question:** once the fight starts it is all mod code; would the LLM steering it between `wait_for_task` wakes help?
**Verdict: no.** None of the steering policies beat the pure-code call; every attack re-issue costs a little. The one
real gap, Endurance running out ~225 s into a ~300 s fight, is closed by the mod, not by steering: **set_reflexes
`keep_buffs: ["Endurance Potion"]`** (new) drinks it again the moment it runs out, inside the running attack, as
vanilla's Quick Buff key does: **39 of 40**, as good as Endurance all fight long. Re-drinking with `use_item` and a new
attack call (what the LLM can do without it) won nothing back: 31 of 40 against 30 of 40 not re-drinking.

**How it was measured:** the No Honey scene and kit above with N18's call (Endurance, `target_part "head"`, kite 24,
heal 0.6, the 200-wide row), 3 Endurance Potions carried, test instances 2 and 3, feat/v1 c8323e1 (+ keep_buffs for
S9/S10). A simulated LLM (`run.mjs` step `steer`, `lib.mjs` `steerDecide`) wakes every 20-30 game s (sooner for the
re-drink: it sets the timeout), then "thinks" 3-8 game s while the attack runs on, then acts on what it read before
thinking: a new attack call replaces the running one at once; `use_item` stops the attack until the next attack call.
`gen-moonlord-real-kit.py` → `251-moon-lord-steer.json` (rows S*), one life a run.

| Row | Policy | Wins | Fight s (median) | Potions (mean, max) | Damage taken / s | Deathray share |
|---|---|---|---|---|---|---|
| S0 | pure code, Endurance all fight (= N18) | **39/40**, again 19/20 | 304 | 3.7, 5 | 5.74 | 35% |
| S1 | pure code, Endurance runs out at 225 s (= N20) | 30/40 | 298 | 3.4, 5 | 5.94 | 38% |
| S2 | S0 + the same attack call re-issued at every wake (what a restart costs) | 18/20 | 304 | 3.6, 5 | 5.97 | 32% |
| S3 | S1 + re-drink at ~200 s: use_item, wait_for_task, attack next think cycle (3-8 s with no attack) | 13/20 | 302 | 3.4, 4 | 6.22 | 35% |
| S4 | S1 + re-drink at ~200 s, attack at once (= run_plan [use_item, attack]) | 31/40 | 302 | 3.8, 5 | 6.39 | 36% |
| S5 | S0 + phase: hands_first once the head eye is down, kite 20 once the core opens | 18/20 | 300 | 3.8, 5 | 6.15 | 34% |
| S6 | S0 + kite 32 while CORNERED or under 45% life with Potion Sickness, back to 24 after | 19/20 | 300 | 3.8, 5 | 6.12 | 32% |
| S7 | S1 + S4 + S5 + S6 | 15/20 | 303 | 3.7, 4 | 6.29 | 35% |
| S8 | S1 + Endurance refreshed at ~200 s without touching the attack (dev_setup: the upper bound) | 19/20 | 302 | 4.0, 5 | 6.28 | 34% |
| **S9** | **S1 + set_reflexes keep_buffs ["Endurance Potion"], no steering** | **39/40** | 302 | 3.6, 5 | 5.71 | 35% |
| S10 | S0 + keep_buffs (never fired: 0 drunk in 10 counted runs, so the same play as S0) | 41/50 | 300 | 3.6, 5 | 5.88 | 35% |

**What the numbers say:**

- **Noise:** S10 plays exactly as S0 (keep_buffs never fired) yet won 41 of 50 against S0's 58 of 60: batches of 20
  spread more than chance alone suggests, so N18's real rate is ~90% and a 2-of-20 difference means nothing. The gaps
  that count here are 10 of 40 and more (S1/S4 vs S0/S9).
- **Steering can't add much:** the pure-code call already wins 39 of 40, and the losses die with the core nearly
  down (the last 5-20%), not from a phase the LLM could see coming 10-30 s ahead. The things the LLM could change
  (target part after the head, kite distance, evading when cornered) the mod already does every tick.
- **A new attack call is not free:** damage taken per second went up in every row that re-issued attack (5.97-6.39 vs
  5.74), and re-issuing the same call every 25 s alone lost 2 of 20. The restart drops the task's sub-second state.
- **The Endurance re-drink with use_item doesn't pay:** it stops the attack (S3 with an honest LLM gap: 13 of 20, the
  worst row; S4 with no gap: 31 of 40 = not re-drinking). With the buff refreshed inside the attack (S8, dev_setup) or
  by keep_buffs (S9), it is 19 of 20 and 39 of 40.

**The procedure for instance 0:** drink every buff, `set_reflexes {"keep_buffs": ["Endurance Potion"]}` (carry 2-3;
the reply shows `inInventory`), use the Sigil, the attack call above, then only `wait_for_task {"timeout_s": 420}`
until it ends: don't re-issue the attack mid-fight. After the fight, `set_reflexes {"keep_buffs": []}` so it doesn't
keep drinking them.

## Ammo without Chlorophyte (2026-12-07)

Instance 0 ran out of Chlorophyte Ore. **Verdict: Cursed Bullets** (1 Cursed Flame + 150 Musket Balls at a Mythril or
Orichalcum Anvil; Cursed Flame drops from Hardmode Corruption enemies, Musket Balls from the Arms Dealer) **are as good
as Chlorophyte within noise: 35 of 40 (A4) and 17 of 20 with the potions left (P1), against 34 of 40 (A0) and 19 of 20 (P0) for Chlorophyte in the same batches**, but the fight takes
~420 s instead of ~300 s and ~1500 bullets (max 1590) instead of ~1050. **Carry 2000 Cursed Bullets** (14 Cursed Flame +
2100 Musket Balls). Plain Musket Balls (or the Endless Musket Pouch, the same bullet), Crystal Bullets and the
Crystal-then-Musket mix the character has now win only 12-14 of 20 in ~540 s fights.

**How it was measured:** S9's exact setup ([LLM steering](#llm-steering-2026-12-07): Endurance kept by `keep_buffs`,
head first, kite 24, heal 0.6, the 200-wide row, 19 Super + 53 Healing), only the bullet changed (3 stacks of 999 in
place of the Chlorophyte), 20 runs a row (A0 and A4: 40), one life a run, test instances 2 and 3 on feat/v1 6aa0dfd.
`gen-moonlord-real-kit.py` → `252-moon-lord-ammo-a/b.json` (rows A*), `253-moon-lord-ammo-potion-mix.json` (rows P*).
Bullets and potions are per **won** fight (what to carry).

| Row | Bullet (how to get it) | Wins | Won fight s (median) | Bullets a won fight (mean, max) | Potions a won fight (mean, max) | Boss left in losses |
|---|---|---|---|---|---|---|
| A0 | **Chlorophyte** (baseline) | 34/40 | 302 | 1050, 1108 | 3.8, 5 | 5-18% |
| A4 | **Cursed** (Cursed Flame + Musket Ball) | 35/40 | 424 | 1500, 1586 | 5.2, 7 | 3-34% |
| A7 | Venom (Vial of Venom + Empty Bullet) | 14/20 | 390 | 1340, 1443 | 5.1, 6 | 4-32% |
| A6 | Exploding (Explosive Powder + Empty Bullet) | 12/20 | 473 | 1690, 1766 | 6.0, 8 | 12-100% |
| A8 | Silver (Silver Bar + Musket Ball) | 11/20 | 511 | 1800, 1876 | 5.9, 7 | 5-56% |
| A1 | Musket Ball (Arms Dealer) | 12/20 | 540 | 1910, 1979 | 7.0, 8 | 2-63% |
| A2 | Endless Musket Pouch (= Musket Ball, never runs out) | 13/20 | 537 | 0 | 7.0, 8 | 2-37% |
| A3 | Crystal (Crystal Shard + Musket Ball) | 12/20 | 585 | 2005, 2081 | 7.5, 9 | 13-41% |
| A5 | High Velocity (Cog + Empty Bullet) | 2/20 | 651 | 2200 | 7.5, 8 | 11-85% |

**With the potions instance 0 has left** (5 Super, 16 Greater, 57 Healing; no Stardust for more Super):

| Row | Bullet | Wins | Won fight s | Bullets a won fight (mean, max) | Super / Greater a won fight (mean, max) |
|---|---|---|---|---|---|
| P0 | Chlorophyte | 19/20 | 305 | 1050, 1105 | 3.7, 4 / 0 |
| P1 | Cursed | 17/20 | 420 | 1480, 1549 | 4.8, 5 / 0.4, 2 |
| P2 | 900 Crystal in the first ammo slot, then ~2000 Musket (`ammo "auto"`) | 14/20 | 544 | 900 + 965 (max 1032) | 4.9, 5 / 1.6, 3 |

**What the numbers say:**

- **Damage per bullet decides it**, not special effects: Cursed (high damage + the Cursed Inferno debuff) and
  Chlorophyte (homing: nearly every bullet hits an eye) end the fight fastest; every extra minute is ~1.5 more potions
  and more Deathray sweeps, and the losses die with the boss 10-40% left. Crystal's shards and High Velocity's speed
  don't help against three big targets (High Velocity lost 18 of 20).
- **More Super Healing is not worth a Cultist + pillar cycle:** with 5 Super + Greater + Healing the Chlorophyte and
  Cursed rows win as often as with 19 Super (P0 19/20, P1 17/20); a won fight drinks 4-5 Super and then a Greater or two.
- **Noise:** A0 won 16 then 18 of 20 here, 19 of 20 in P0 and 39 of 40 as S9: batches of 20 spread a lot; only gaps of
  ~6 of 20 and more count (Cursed vs Musket/Crystal does).
- **Not measured:** Ichor Bullets (the world is Corruption: no Ichor), Nano/Party/Golden Bullets (Cyborg / Party Girl
  / Gold Dust), fragment weapons (Nebula Blaze, Stardust Dragon Staff: 18 fragments each; the spare fragments after
  the Sigil are 13 Nebula, 3 Stardust: not enough).

**The call** (as [No Honey](#no-honey-2026-12-07), only the ammo): `"ammo": "Cursed Bullet"`. A named ammo is the only
one fired: when it runs out the attack stops, so carry 2000. To fire a mix (Crystal, then Musket) name `"ammo": "auto"`
and put the one to fire first in the first ammo slot.

## The boss (Classic, 1.4.4)

From the wiki ([Moon Lord](https://terraria.wiki.gg/wiki/Moon_Lord)) and the engine (`dev_npcs`).

| Part | Type | Life | Defense | Notes |
|---|---|---|---|---|
| Core (the boss) | 398 | 50000 | 70 | Can be hurt only once the three eyes are down. Its death ends the fight |
| Head (eye) | 396 | 45000 | 50 | Hurt only while open (~12.5 s of a 20 s loop). Phantasmal Deathray, Phantasmal Bolts, Moon Leeches |
| Hand (eye) ×2 | 397 | 25000 | 40 | Hurt only while open (~8 of 10 s). Phantasmal Eyes (homing, explode), Spheres (through blocks), Bolts |
| True Eye of Cthulhu | 400 | | | A dead eye flies on: can't be hurt, bolts, spheres and its own thinner deathray |
| Moon Leech Clot | 401 | | | From the head; heals Moon Lord if it reaches the mouth |

- **Summon:** 60 s after the fourth pillar ("Impending doom approaches..."), or a Celestial Sigil (12 s). It
  appears over the player and follows slowly; the core stays ~8 tiles below the player's level.
- **The Phantasmal Deathray** (projectile 455; measured): a beam from the eye, `localAI[1]` its length (growing to
  2400 px = 150 tiles), `ai[0]` its sweep (±0.012 rad/tick: ~0.7° a tick, ~120° over its life), velocity its unit
  direction, width 36 px, 50 damage on the scaled projectile (150 in the wiki's table). At 40 tiles from the origin the
  beam's edge moves ~0.5 tiles/tick, faster than a run: staying close to the source makes it easier to step out of.
- **Engine hit lists** (god mode, a kill): Phantasmal Eyes ~40%, Bolts and Spheres ~20% each, the Deathray ~10-15%,
  True Eyes the rest.

## What the mod does for it

- **Targeting** (`MoonLordRules`, Core, tested; glue in `AttackTask`):
  - `target "boss"` finds the core even while it can't be hurt (`LongBosses`); an id of a head, hand or True Eye maps
    to the core.
  - What gets shot (`MoonLordRules.Pick`): an open eye in sight and line of sight, the head's first (it stops the
    Deathray and the leeches), the hands' with `hands_first` (least life first), the core once it can be hurt. True
    Eyes and closed eyes never.
  - Shots go out to 50 tiles (`LongFireTiles`, as for the Cultist).
- **The Deathray** (`BeamThreat`): every visible-range beam becomes up to 6 points along it within 30 tiles of the
  player, each moving with the sweep (ω·r, ω from the beam's `ai[0]`), half-width 2 tiles. The usual evasion then sees
  the beam coming and steps, jumps or flies out of it. Lasers are no longer treated as a box at their origin
  (`CombatKit.IsBeam`).
- **Progress:** `head eye 80%, 2 hand eyes left (42000 life), core shut (kill the eyes), 1 True Eye (can't be hurt),
  DEATHRAY`.
- `get_boss_info {boss: "moon lord"}`: `BossFacts.MoonLord`, defeated = `NPC.downedMoonlord`; `get_state.lunar.moonLordCountdownS`
  during the countdown.

## Benchmarks

**Every run:** `dev_setup boss "Moon Lord"` on the 600-wide bridge, `await boss_visible`, then `attack` with
`heal_below 0.6`, `retreat_below 0`, arena = the bridge, up to 900 game s. 500 life, 20 Super Healing Potions, buffs
Ironskin, Regeneration, Endurance, Swiftness, Wrath, Lifeforce, Rage, Heart Lamp, Cozy Fire, no natural spawns.

**Kits:**
- **damage:** Shroomite Helmet + Breastplate + Leggings, Angel Wings, Lightning Boots, Ranger Emblem, Cross Necklace,
  Philosopher's Stone.
- **tank:** Beetle Helmet + Shell + Leggings, Angel Wings, Lightning Boots, Paladin's Shield, Frozen Turtle Shell,
  Cross Necklace.
- **tank2:** Beetle Helmet + Shell + Leggings, Angel Wings, Lightning Boots, Frozen Turtle Shell, Cross Necklace,
  Charm of Myths.

"Core left" is the core's life at the end (100 = the eyes weren't all down).

| Variant (kit, weapon, strategy) | Runs | Kills | Deaths | Kill / lived s | Damage | Hits | Potions | Core left % |
|---|---|---|---|---|---|---|---|---|
| god: damage, Vortex Beater + Chloro, kite 24 | 1 | 1 | - | 184 | 2549 | 63 | - | 0 |
| god: damage, Phantasm + Holy Arrows, kite 24 | 1 | 1 | - | 810 | 10689 | 267 | - | 0 |
| god: damage, Megashark + Chloro, kite 24 | 1 | 0 | - | 900 (timeout) | 13475 | 340 | - | 92 |
| damage, VB, kite 24 | 3 | 0 | 3 | 86-100 | 1098 | 29 | 2.0 | 92 |
| damage, VB, auto | 3 | 0 | 3 | 67-92 | 891 | 24 | 1.3 | 96 |
| damage, VB, kite 32 | 3 | 0 | 3 | 79-97 | 967 | 29 | 2.0 | 89 |
| damage, VB, fly_kite 24 | 3 | 0 | 3 | 58-78 | 867 | 26 | 1.7 | 100 |
| damage, VB, kite 24, hands_first | 3 | 0 | 3 | 100-137 | 1205 | 33 | 2.3 | 73 |
| damage, VB, kite 40, hands_first | 3 | 0 | 3 | 56-102 | 835 | 25 | 1.3 | 97 |
| tank, VB, kite 24, hands_first | 3 | 0 | 3 | 212-267 | 1655 | 87 | 3.7 | 48 |
| **tank2, VB, kite 24, hands_first** | 3 | **3** | 0 | **309** | 2355 | 105 | 6.0 | 0 |
| tank2, VB, auto, hands_first | 3 | 1 | 2 | 299 | 2112 | 90 | 4.7 | 29 |
| tank2, VB, kite 24, head first | 3 | 2 | 1 | 308 | 2240 | 102 | 5.7 | 1 |

**What the numbers say:**

- **Defense beats damage here.** The damage kit takes ~35 per hit and dies after ~30 hits; the Beetle kits ~19 per
  hit and last 100+ hits. The fight is longer without Shroomite (~5 min against ~3 in god mode) but it is survived.
- **Charm of Myths** (Band of Regeneration + Philosopher's Stone: potions every 45 s) turned the tank kit's 0 of 3
  into 3 of 3: 6 potions a fight instead of 4.
- **hands_first** helps (3/3 vs 2/3 head first with tank2): the Phantasmal Eyes, the biggest hitter, stop sooner.
- **kite 24** beats auto and fly_kite; farther (kite 32/40) is no better.
- **The Vortex Beater** is the weapon: Phantasm (arrows) took 4x as long in god mode, the Megashark didn't get the
  eyes down in 15 min.

## Real kit (2026-12)

**Verdict: the real kit can't win (about 9% of the Moon Lord per life, and the fight must be won in one life: it
leaves when the player dies). The cheapest kit that won every time (10 of 10, twice) is Beetle armour + the Vortex
Beater (18 Vortex Fragments) + Super Healing Potions, on a platform floor with Honey and all the buffs. Each half alone
is not enough: the Vortex Beater without Beetle armour won 2 of 80, Beetle armour with the Hallowed Repeater 0 of 20.
The next try needs a Celestial Sigil (12 of each fragment), so one more Cultist → pillars cycle is needed in any case.
One cycle drops ~30 of each fragment, enough for the Vortex Beater and about two Sigils.**
Measured 2026-12-06 in test instance 3 with `scripts/engine-test/gen-moonlord-real-kit.py` →
`221-moon-lord-real-kit.json` and `221-pillar-fragment-drop.json`.

**The scene:** a 400-wide stone (or Wood Platform) floor at 0.57 × the surface depth, as in the pillar bench. Natural
spawns off, instance 0's window (1363×1360, 75 tiles across). Moon Lord summoned by `dev_setup boss` (the Sigil's
call). One life per run, up to 900 game s.

**The real kit (row a):** 500 life; Chlorophyte Helmet (ranged), Plate Mail, Greaves; Harpy Wings (Guarding); Band of
Regeneration, Hermes Boots, Cross Necklace, Cloud in a Bottle (all Warding); Hallowed Repeater + Chlorophyte Arrows;
80 Healing + 3 Greater Healing Potions; no buffs. Reflexes: quick heal 0.6, auto-defend on. Call:
`attack {target: "boss", weapon, ammo, strategy: "kite", keep_distance: 24, target_part: "hands_first",
heal_below: 0.6, retreat_below: 0, arena: the floor}`.
**Full buffs:** Ironskin, Regeneration, Swiftness, Archery, Endurance, Lifeforce, Wrath, Rage, Heart Lamp, Cozy Fire.
**Beetle armour:** Beetle Helmet, Shell, Leggings instead of Chlorophyte (accessories unchanged).

"Moon Lord dealt" = damage dealt to its parts / its 145000 life (the head 45000, hands 25000 each, core 50000), the
median over 10 runs. Clots that reach the mouth heal it, so it can pass 100% without a kill. "Eyes down" = runs that
opened the core.

| Row | Kit (10 runs each) | Kills | Moon Lord dealt / life (median, range) | Eyes down | Life s (median) | Potions |
|---|---|---|---|---|---|---|
| a | real kit, kite 24 hands_first | 0 | 9% (7-10) | 0 | 52 | 1.0 |
| a | real kit, auto | 0 | 9% (7-11) | 0 | 56 | 1.0 |
| b | + full buffs + 20 Greater Healing | 0 | 18% (14-30) | 0 | 89 | 1.5 |
| c1 | b + **Vortex Beater** + Chlorophyte Bullets | 0 | 66% (52-77) | 5 | 87 | 1.3 |
| c2 | b + Phantasm + Chlorophyte Arrows | 0 | 48% (40-55) | 0 | 86 | 1.4 |
| c3 | c1 + 20 Super Healing | 0 | 72% (65-83) | 8 | 100 | 1.5 |
| d | c1 on a platform floor + Honey | 1 | 80% (59-100) | 6 | 103 | 1.5 |
| e1 | c1 + Honey (stone) | 0 | 71% (61-85) | 6 | 101 | 1.3 |
| e2 | c1 on a platform floor | 0 | 66% (55-91) | 5 | 82 | 1.3 |
| e3 | c3 on a platform floor + Honey | 1 | 74% (62-100) | 7 | 94 | 1.3 |
| e4 | e3 with cheap buffs only (Ironskin, Regeneration, Swiftness, Heart Lamp, Cozy Fire) | 0 | 57% (51-75) | 3 | 82 | 1.4 |
| e5 | e3 in a 100-wide arena | 0 | 81% (62-96) | 8 | 103 | 1.3 |
| **f1** | **e3 in Beetle armour** | **10** | kill | 10 | **244 (kill)** | 2.9 |
| f2 | f1 in a 100-wide arena | **10** | kill | 10 | 244 (kill) | 3.0 |
| f1′ | f1 again (same-build control for f3/f4, 5 runs) | **5 of 5** | kill | 5 | 245 (kill; 379 life left) | 2.4 |
| f3 | f1 with Beetle **Scale Mail** instead of the Shell | 1 | 94% (72-kill) | 9 | 192 | 2.4 |
| f4 | f3 with the Chlorophyte Helmet (ranged) instead of the Beetle Helmet | 0 | 87% (80-111) | 10 | 151 | 2.1 |
| g1 | a (real kit as is) in Beetle armour | 0 | 5% (3-6) | 0 | 118 | 2.0 |
| g2 | b in Beetle armour (Repeater, no fragments) | 0 | ~100% (18-100, clots heal) | 4 | 729 | 10.5 |
| g3 | c1 in Beetle armour (stone, Greater Healing, no Honey) | 1 | 84% (71-100) | 8 | 248 | 3.0 |
| g4 | c1 in Turtle armour (no Beetle Husks) | 0 | 80% (72-91) | 9 | 206 | 3.0 |
| h1 | g3 + Super Healing (stone) | 4 | 94% (74-100) | 8 | 288 | 3.5 |
| h4 | g3 + Honey (stone) | 7 | kill (83-100) | 7 | 308 | 3.0 |
| h5 | g3 on a platform floor | 5 | 99% (88-100) | 9 | 238 | 3.0 |
| h2 | g3 on a platform floor + Honey | 9 | kill (89-100) | 10 | 252 | 2.5 |
| h3 | f1 with cheap buffs only | 3 | 94% (74-100) | 10 | 278 | 3.5 |

**What the numbers say:**

- **Damage per life is the Vortex Beater** (18 Vortex Fragments): 66% against 18% for the Hallowed Repeater with the
  same buffs. The Phantasm (also 18 Vortex) did 48%. Both keep the ammo the bot has: Phantasm uses the Chlorophyte
  Arrows, the Vortex Beater needs Chlorophyte Bullets (~900 a won fight, 66% saved by the gun).
- **Survival is Beetle armour.** Without it every kit died in 80-105 s: ~34 damage per hit, ~30 hits, and only one
  potion fits in a life (Potion Sickness 60 s). In Beetle armour a hit costs ~20 and the bot took 84 hits in a 244 s
  kill. Beetle armour costs the Chlorophyte set's ranged damage (g1: 5% a life with the Repeater), so it only pays
  with the Vortex Beater.
- **Honey, a platform floor and Super Healing** are each small without Beetle armour (+5-14 points a life), but with
  Beetle + Vortex Beater each one adds wins: 1 of 10 bare (g3), Super Healing 4, platforms 5, Honey 7, platforms +
  Honey 9, all three 10 (f1, f2). Turtle armour (no Beetle Husks yet) is close to Beetle on stone (80% against 84%
  a life) but didn't win.
- **It has to be the Beetle Shell, not the Scale Mail** (measured 2026-12-06, instance 3, same build: Shell 5 of 5,
  Scale Mail 1 of 10). The Scale Mail's set bonus (Beetle Might) is melee only, so it is just armour, and the Shell's
  Beetle Endurance is what keeps a hit small: ~20 a hit in the Shell, ~28 in the Scale Mail, ~31 with the Chlorophyte
  Helmet on top (f4: more ranged damage, but dead sooner). A kill takes ~245 s; in the Scale Mail the bot lives
  ~190 s and gets the Moon Lord to ~94%. The Shell costs another Turtle Scale Mail (24 Chlorophyte Bars + Turtle
  Shell) + 8 Beetle Husks.
- **The fished buffs** (Endurance, Lifeforce, Wrath, Rage) and Archery matter: without them e3 dropped from 74% to
  57% a life and f1 from 10 wins to 3 (h3).
- **Arena width:** 100 wide (Heart Lantern and Campfire range) is as good as 400 (f2 = f1).
- **kite 24 vs auto:** the same with the real kit.

**Fragments** (`221-pillar-fragment-drop.json`, 3 kills a pillar, Classic single player): a destroyed pillar drops
24-39 fragments (Solar 33-39, Vortex 27-37, Nebula 26-30, Stardust 24-32; the wiki: 12-20 stacks of 1-3). They float
up to ~17 tiles above the floor where the pillar stood and despawn if left (instance 0 lost its Nebula and Stardust
ones): collect them right after each kill, with wings or a block tower. Recipes checked in the engine:

| Item | Cost | Station |
|---|---|---|
| Celestial Sigil | 12 Solar + 12 Vortex + 12 Nebula + 12 Stardust | Ancient Manipulator |
| Vortex Beater | 18 Vortex | Ancient Manipulator |
| Super Healing Potion ×4 | 4 Greater Healing + 1 of each fragment | Bottle / Alchemy Table |
| Beetle Helmet / Shell / Leggings | Turtle Helmet + 4 / Turtle Scale Mail + 8 / Turtle Leggings + 6 Beetle Husks (18; Golem drops them) | Mythril Anvil |
| Turtle Helmet / Scale Mail / Leggings | 12 / 24 / 18 Chlorophyte Bars + 1 Turtle Shell each (Giant Tortoise drop) | Mythril Anvil |

One cycle (~30 of each) + the 31 Solar and 14 Vortex the character holds: Vortex Beater 18 + Sigil 12 + 5 for 20
Super Healing = 35 Vortex; ~30 Nebula/Stardust make 2 Sigils or 1 Sigil + 20-ish Super Healing. Enough for two tries.

### Plan for instance 0 (real kit)

1. **Before the next Cultist** (the pillars start at once when it dies):
   - Beetle armour: 3 Turtle Shells (Giant Tortoises, Underground Jungle) + 54 Chlorophyte Bars → Turtle armour; 18
     Beetle Husks (Golem: summon it again with a Lihzahrd Power Cell) → Beetle Helmet, **Shell** (not the
     Scale Mail: f3), Leggings.
   - 3000 Chlorophyte Bullets (~900 a fight; Musket Balls + Chlorophyte Bars), 30+ Greater Healing Potions, the buff potions (Endurance, Lifeforce, Wrath, Rage need fishing/herbs), a Heart Lantern, a
     Campfire, a Honey source (Honey Bucket from a hive pool).
2. **Pillar cycle:** as in [lunar-pillars.md](lunar-pillars.md). Pick up every fragment stack right after each pillar
   dies. Don't fight the Moon Lord that comes 60 s after the fourth pillar: go home and let it come and leave (or
   fight it only with the full kit).
3. **Craft:** Vortex Beater (18 Vortex), Celestial Sigil (12 each), Super Healing Potions (4 Greater + 1 each → 4).
4. **Arena:** a 100-tile Wood Platform row (one layer) with a small Honey pool, the Heart Lantern and the Campfire in
   the middle, away from town (no NPCs to lose) and on open sky or flat surface.
5. **The fight:** wear the Beetle armour, drink all the buffs, dip in the honey, use the Sigil (12 s), then:

```json
attack {"target": "boss", "weapon": "Vortex Beater", "ammo": "Chlorophyte Bullet", "strategy": "kite",
        "keep_distance": 24, "target_part": "hands_first", "heal_below": 0.6, "retreat_below": 0,
        "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 300}
```

   Expect ~4 min and ~3 Super Healing Potions.

**Fixed on the way:** progress counted a killed eye as an eye left: a dead head or hand stays active at full life
with `ai[0] = -2`, so it read "2 hand eyes left (27802 life)" with one hand already dead (`MoonLordRules.IsDeadEye`).

**Gaps:** Honey was a 20-minute buff here; a real pool gives it only after a dip, so the honey share of the gain is
optimistic (measured with a real pool in [Instance-0 kit (2026-12-07)](#instance-0-kit-2026-12-07): 4 of 10 instead of 9). Minions (Stardust Dragon Staff, 18 Stardust) and the Nurse (town only, a
kite over 100 tiles can't reach her) weren't measured. The first Moon Lord of instance 0 came in town and is not
in the bench (spawns off here).

## Strategy at fixed gear (2026-12)

**Verdict: it is the gear. With the e3 kit (no Beetle armour: Chlorophyte ranged set, Vortex Beater + Chlorophyte
Bullets, full buffs, Super Healing, platform floor + Honey) every attack call won 2-3 of 10 and died at 90-125 s;
no strategy got near Beetle armour's 10 of 10 (f1). Keep the f1 call (Beetle armour, `kite` 24, `hands_first`).**
Measured 2026-12-06 in test instance 3 with `scripts/engine-test/gen-moonlord-real-kit.py` →
`223-moon-lord-strategy.json` (same scene as above; only the attack call changes). Damage taken per source from
`dev_status.god.damageBy` (new: BENCH `[damage by: ...]`).

| Row | Call (e3 kit unless b) | Wins | Moon Lord dealt (median, range) | Life s (median, deaths) | Damage taken / hits | Potions | Damage taken by source |
|---|---|---|---|---|---|---|---|
| S0 | kite 24 hands_first (the old call) | 2/10 | 85% (78-108) | 100 | 1215 / 36 | 1.4 | Deathray 30%, Phantasmal Eye 27%, Sphere 24%, Bolt 14%, True Eye 3% |
| S1 | kite 24, head first (`target_part` omitted) | 2/10 | 106% (75-110) | 124 | 1377 / 42 | 1.9 | Eye 29%, Sphere 28%, Deathray 26%, Bolt 13%, True Eye 1% |
| S2 | flee_and_shoot 24 | 3/10 | 102% (74-108) | 117 | 1330 / 40 | 1.7 | Eye 29%, Deathray 27%, Sphere 26%, Bolt 13%, True Eye 3% |
| S3 | fly_kite 24 | 2/10 | 92% (79-108) | 110 | 1300 / 39 | 1.7 | Deathray 31%, Eye 30%, Sphere 20%, Bolt 13%, True Eye 2% |
| S4 | kite 16 (5 runs) | 2/5 | 79% (74-108) | 89 | 1213 / 35 | 1.4 | Eye 31%, Deathray 31%, Sphere 21%, Bolt 12%, True Eye 3% |
| H1 | S0 on a platform ladder (rows every 5 tiles up to 25 over the floor) | 2/10 | 97% (72-108) | 116 | 1272 / 37 | 1.7 | Deathray 30%, Eye 28%, Sphere 25%, Bolt 13%, True Eye 2% |
| B0 | b kit (Hallowed Repeater, Greater Healing, stone), kite 24 hands_first | 0/10 | 30% (19-34) | 120 | 1061 / 35 | 1.7 | Deathray 34%, Eye 29%, Sphere 19%, Bolt 16% |
| B1 | b kit, kite 24 head first | 0/10 | 30% (17-43) | 119 | 1047 / 35 | 1.7 | Deathray 33%, Eye 29%, Sphere 20%, Bolt 16% |
(Clots that reach the mouth heal it, so "dealt" passes 100% without a kill. The same S0 call measured 1 of 10 and 74%
as e3 above: about ±10 points and ±1 win is noise at 10 runs.)

**What the numbers say:**

- **The b anchor** (no fragments) lived 120 s and dealt 30% either way, short of a win by a factor of three (row b above
  measured 18% and 89 s on an older build); with the Repeater no call comes close.
- **No call changes the outcome.** Head first (the wiki's advice: the head's eye fires the Deathray and the leeches)
  lived ~25 s longer and dealt the most; flee_and_shoot won 3. Both are within noise of the old call. kite 40, hold
  and no projectile dodging (rows S5-S7 in the generator) weren't run: the first five rows were all the same.
- **Where the damage comes from (S0, every row alike):** the Phantasmal Deathray ~30%, Phantasmal Eyes ~27%,
  Spheres ~24%, Bolts ~14%, True Eyes ~3%, Moon Leech Clots and contact 0 (the Moon Lord's body does no contact
  damage). Of the shots that came within 4 tiles, 42% of the Eyes, 43% of the Spheres and 32% of the Bolts hit; **every
  Deathray that came near hit** (223 hits from 211 near beams over 45 runs, ~90 life each).
- **The Deathray can't be dodged by moving (three dodges tried, all reverted).** With the e3 kit and the S0 call:
  | Deathray rule (wings: Harpy Wings) | Runs | Beams hit / came near | Wins |
  |---|---|---|---|
  | none (the usual evasion of points along the beam) | 45 | 223 / 211 | 11/45 |
  | run along the floor the way it sweeps (`RunDir`) | 4 | 22 / 20 | 0/4 |
  | fly straight up toward the head (`ClimbFrom`) | 3 | 22 / 20 | 0/3 |
  | fly up and the way it sweeps (`EscapeDir`) | 4 | 27 / 25 | 1/4 |
  A dev hit context for Deathray hits (`beam→/← pvx dy` in BENCH `[hits while: ...]`) shows why: 12 of 21 hits came
  while the player ran at full speed (6-7 px/tick) the way the beam swept, 14-17 tiles under its source, where the
  beam's crossing point moves only ~3 px/tick. The Moon Lord moves with the player (it keeps the player under its
  head), so the sweep always reaches the player; and the height under the source stayed 14-17 tiles even while flying up
  (Harpy Wings' flight is short). What could still work, untested: wings that hover long enough to stay beside the head,
  or more immunity per hit (Star Veil, Cross Necklace's longer immunity is already worn).
- **A platform ladder** (rows every 5 tiles up to 25 over the floor: the bot climbs them; H1) changed nothing: 2/10,
  97% (72-108), 116 s, the same damage split. The Moon Lord sets its height from the player's, so the hands stay at the
  same height relative to the player wherever the fight is.
- **So the non-Beetle e3 kit stays at 2-3 of 10.** The ≥8/10 goal needs damage taken per hit down (Beetle armour, f1),
  not movement.

**Research (Terraria wiki [Moon Lord](https://terraria.wiki.gg/wiki/Moon_Lord) and
[Guide:Moon Lord strategies](https://terraria.wiki.gg/wiki/Guide:Moon_Lord_strategies), 1.4.4):**

1. Kill the head's eye first (no more Deathray or leeches): S1, no win gain, a little longer life.
2. Keep moving on a long skybridge (700-1000 platforms), heal from Honey + Campfire + Heart Lantern: S2 and the e-rows.
3. Deathray: it starts 60° off the player and sweeps 120° in 3 s; dodge by flying over the head or staying close to it
   and moving around it (slow near the origin); a solid roof under the head blocks it only partly. Tried with Harpy
   Wings: no gain (above).
4. Hand attacks: Spheres aimed at a player 0-22 tiles above the hand go diagonally down instead; Phantasmal Eyes dive
   only while homing and ignore a player straight above them. Staying high above the hands should cut both (~50% of
   the damage), but the Moon Lord follows the player's height: fly_kite (S3) and a 25-tile platform ladder (H1) didn't help.
5. Bolts aim 0.33 s ahead and lock 1.18 s before: a sudden change of speed or direction dodges them.
   Mobility (Master Ninja Gear's dash, faster wings, a minecart track) and Star Veil are the wiki's cheap survival items.

## Plan for instance 0

1. **After the pillars:** Moon Lord comes 60 s after the fourth ("Impending doom approaches...": `get_state.lunar.moonLordCountdownS`).
   Don't leave the world. If the first fight is lost: a Celestial Sigil (12 of each fragment at the Ancient
   Manipulator) summons it again (12 s countdown).
2. **Gear before the last pillar:** Beetle armour (Beetle Husks from Golem + Turtle armour, Autohammer/Mythril Anvil),
   Frozen Turtle Shell, Cross Necklace, Charm of Myths, wings + Lightning Boots; **Vortex Beater** (18 Vortex
   Fragments) + 3000 Chlorophyte Bullets (a fight used ~900); 20 Super Healing Potions (fragments + Greater Healing
   Potions); all the buffs; a Heart Lantern and a Campfire.
3. **Arena:** a long flat bridge (500+ tiles) in the open sky or on the surface, away from the pillars' zones (their
   enemies would join). Place the Heart Lantern and Campfire in the middle.
4. **The fight:**

```json
attack {"target": "boss", "weapon": "Vortex Beater", "ammo": "Chlorophyte Bullet", "strategy": "kite",
        "keep_distance": 24, "target_part": "hands_first", "heal_below": 0.6, "retreat_below": 0,
        "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 300}
```

   Repeat the call if it is refused before Moon Lord is on screen.
5. **After the kill:** Luminite, two weapons (S.D.M.G. for this ranged character), the Portal Gun. The game is beaten.

## Gaps

- **The Deathray dodge** wasn't compared against no beam handling (no control run): it causes ~10-15% of the hits
  either way.
- **Natural spawns and the pillars' leftovers** were off; a real arena near a pillar zone would add enemies.
- **Platforms/honey arenas** (common in human play) weren't tried; one flat stone bridge only.
- **Gear realism:** the tank kit assumes Beetle armour and a Charm of Myths (Band of Regeneration + Philosopher's
  Stone at a Tinkerer's Workshop) are made before; neither is in the character's inventory yet.
