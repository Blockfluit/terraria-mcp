# Getting a Guide Voodoo Doll (Wall of Flesh summon)

The Guide Voodoo Doll is the only way to summon the Wall of Flesh. It drops (100%) from a **Voodoo Demon** in the
Underworld: a Demon carrying a doll, about 1 in 70 Underworld spawns. No special tool is needed — it is ordinary
fighting with the existing tools; the only trick is WHERE the demon dies.

## The one rule: kill it over solid ground
The doll drops where the Voodoo Demon dies. Over lava it falls into the lava and — if the Guide is alive — summons
the Wall of Flesh right there, before you are ready. So a Voodoo Demon must die over stone, ash or your bridge.
- Auto-defend and `attack` already never shoot a Voodoo Demon while it is over lava (they wait until it flies over
  solid ground). Don't override that with your own aim.
- Voodoo Demons drift toward you, so standing over solid ground pulls them over solid ground.

## What decides the time: kills per minute, and that is decided by the PLACE
Measured (scenarios `151-doll-hunt-*`, 37 game hours, 18 000 kills): **1 kill in 78 is a Voodoo Demon** (1 per 9
Demons), whatever the method. Minutes per doll = 78 / kills per minute, and a doll costs about **300 Musket Balls**
(4 a kill) everywhere. So only the spawn throughput counts:

| Where / how (Musket auto-defend, 400 life) | kills/min | game min per doll | damage/min | deaths |
|---|---|---|---|---|
| OPEN (only the bridge or a flat floor within ~85 tiles): standing | 9.5-10.5 | **8** | 60 | 0 in 9 runs |
| open: 300-tile hops with 45 s stops / walking 1000-tile legs | 9.1 / 8.6 | 9 | 60 | 0 |
| open + Water Candle beside you | 12.6 | 6 | 70 | 0 |
| open + Battle Potion | 16.6 | 5 | 117 | 2 of 3 runs (minute 10, 22) |
| open + Battle Potion + Water Candle | 20-22 | 4 | 133-156 | 5 of 5 runs (minute 7-24) |
| ROCK around the bridge (ceiling, hanging rock, islands, caves): standing | 0.6-1.7 | **45-130** | 1-9 | 0 |
| rock: walking 800-1000-tile legs without stopping | 3.6-3.9 | 20-22 | 35 | 0 |
| rock: 300-tile hops with 45 s stops over the whole bridge | 4.4 | **18** | 31 | 0 |
| rock: walking legs + Battle Potion | 7.2 | **11** | 52 | 0 |

Why: at most ~10 enemies' worth may live around you (a Demon counts 2, a Fire Imp 3, a Bone Serpent 6, a Hellbat ½),
and nothing new spawns while the cap is full. Enemies spawn 62-84 tiles away on any solid tile. Over an open lava sea
the only tile is your bridge, so everything that spawns comes to you and dies: the cap never fills. Near rock they
spawn on ledges, islands and in closed caves where they cannot reach you and you cannot shoot them; within ~60 tiles
they never despawn, so after a few minutes the cap is full of them and spawns stop ("30 engagements in 5 minutes, then
it dries up"). Moving 120+ tiles on makes the stuck ones despawn (12.5 s) and spawning starts again.
What did NOT matter (all 7-9 minutes per doll in the open): stone vs platform bridge, bridge 5 or 22 rows over the
lava, depth, an ash floor instead of a bridge, the Guide alive or dead, Musket vs Platinum Bow + Hellfire Arrows
(52 arrows a minute), time of day.

## Method
1. **Find an open spot and stand there.** On the bridge where it crosses the widest lava: `get_map` shows no solid
   tile except the bridge within ~85 tiles left/right and ~50 rows up/down (the closer to that, the better). Stay 40+
   tiles from the bridge's ends and keep town NPCs away (the Guide within 120 tiles costs ~10%).
2. `set_reflexes {auto_defend:true, weapon:"Musket", ammo:"Musket Ball", quick_heal_threshold:0.6}`, then
   `wait {seconds:60}` in a loop (or a run_plan of waits with `stop_on: ["life_below:0.4"]`).
3. **Check the rate after 3 minutes** (`get_metrics` kills, or ammo: ~4 balls a kill): 8+ kills a minute (30+ balls)
   = a good spot, keep standing (8 minutes per doll on average, 25 minutes at worst in 19 of 20 cases). Under 5 kills
   a minute, or the fights dry up: rock is in range. Then don't stand:
4. **In rock: hop the whole bridge.** `move_to` 300 tiles along the bridge, `wait {seconds:45}`, move on, end to end
   and back (one run_plan; append before it runs dry). ~18 minutes per doll; never stand longer than a minute, and note
   which stops gave the most kills (those are the open ones: use only them next time). Walking short legs without
   stopping is no better (20-22) and Bone Serpents chase you the whole way.
5. When a recent event reads `killed Voodoo Demon`: `pick_up_items {items:["Guide Voodoo Doll"]}` AT ONCE. A doll
   left lying is lost: the world keeps only 400 dropped items and the coins of the next kills push it out (standing
   runs that picked up only at the end kept 7 of 11 dolls).
6. Budget ~40 Musket Balls and ~0.15 Lesser Healing Potions a minute in the open; Mirror home before they run out.

## Spawn boosters (optional; worth it only where the place is poor)
- **Battle Potion** (Bottled Water + Deathweed + Rotten Chunk at a Placed Bottle, 7 minutes; Underworld pots drop one
  now and then): doubles the cap and the rate. In rock it halves the hunt (18-22 → 11 minutes per doll) at no extra
  risk; in the open it gives 5 minutes per doll but 117 damage a minute, more than Lesser Healing Potions cover: drink
  ONE (7 minutes; deaths came from minute 10 on), then recover. A Corruption trip for Deathweed (mature plants on
  corrupt grass / Ebonstone, harvest any time) and Rotten Chunks (1 in 3 Eaters of Souls) only pays if the hunt has to
  be done in rock: 2-3 potions there save ~10-20 minutes.
- **Water Candle** (Dungeon shelves, taken with a pickaxe): +30% kills. It works only placed within 85 tiles (or held,
  which auto-defend's weapon swap ends), and it stands only on a platform or table: replace one bridge tile by a Wood
  Platform and place it on that. Not worth a Dungeon trip for one doll; with the Battle Potion together it is too
  dangerous for a 400-life kit (5 of 5 runs died).
- Never during the Wall of Flesh fight or the bridge build (take the candle away again).

## If you meet a Voodoo Demon while doing something else
Move under it onto solid ground (it follows you), then `attack {target:<its entity id>, weapon:"Musket",
ammo:"Musket Ball"}`: the attack holds fire while it is over lava and shoots once it is over solid ground. Pick the
doll up at once.

**Use the WHOLE bridge, in hops** (from real play: two sessions that walked only x2900–3900 saw no Voodoo Demon for
over an hour each; the doll came once the hunt covered more ground): move ~300 tiles along the bridge, stop about
45 s while auto-defend clears what spawned there, move on to the next spot, end to end (x2682–4087 and the solid
floor east of it), then back. Standing in one place gives many Demon fights for a few minutes, then the spawns dry up;
constant walking without stops burns ammo on Bone Serpents (about 1000 Musket Balls in 1.5 h). Hops get both: fresh
spawns at every spot and time to kill them.

## Keep the doll safe
- Never carry it near lava you might fall into, never `drop_item` it except for the summon, and leave it unfavorited
  only for the throw. Remove it from any `trash_when_full` list.
- The Guide must be alive AT THE MOMENT you throw it. Check right before the throw, standing on the tip — not only in
  town: `get_state` `guideAlive` must be true (shown while you carry the doll; `housing.canMoveIn` containing "Guide"
  also means he is dead). Thrown while he is dead the doll burns for nothing — a real doll was lost this way after a
  Goblin Army killed him while the player was in the Underworld. A dead Guide returns by day when a free valid house
  exists; wait for him before throwing. Throwing it kills the Guide.
- `drop_item` guards the doll (vanilla rules): it refuses to throw a Guide Voodoo Doll while the Guide is dead, outside
  the Underworld (the doll only summons the wall in Underworld lava; elsewhere it burns and only kills the Guide) and
  while a Wall of Flesh is alive. The refusal says why; don't reach for `force: true` (it throws the doll anyway, to
  burn) — wait for the Guide instead.
- A doll you dropped on purpose is left alone by sweeps and auto-pickup; `pick_up_items {items: ["Guide Voodoo Doll"]}`
  fetches it back.
- Keep the throw tile clear: a stray block on the tip makes the doll drop at your feet; stand exactly on the tip tile.
- A lost Wall of Flesh fight costs the doll: get one, then make sure the bridge and kit are ready before the throw.
