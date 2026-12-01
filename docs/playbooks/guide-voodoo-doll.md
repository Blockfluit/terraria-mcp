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

## Default: hunt (Way 2). Waiting (Way 1) only as a fallback
Hunting is the default: walking keeps new ground (and the enemies already living there) coming into view, so more
Voodoo Demons are seen per minute than by standing still, and the time also maps the Underworld for the bridge.
Wait on the bridge only when walking is unsafe (low life, no potions, no Obsidian Skin near Hellstone).

## Way 1 — wait on the bridge (passive fallback, measured)
Only once the Wall of Flesh bridge exists (see docs/bosses/wall-of-flesh.md):
1. Stand on the bridge at least 40 tiles from either end (only stone under you, the lava far below).
2. `set_reflexes {auto_defend:true, weapon:"Musket", ammo:"Musket Ball", quick_heal_threshold:0.6}`.
3. Loop `wait {seconds:60}` (or a run_plan of several waits with `stop_on: ["life_below:0.4"]`).
4. When a recent event reads `killed Voodoo Demon`, call `pick_up_items {items:["Guide Voodoo Doll"]}`.
5. Mirror home to restock ammo/potions when low; come back.
Measured in tests: 6 dolls in about 140 game minutes of waiting (30–60 minutes per doll is a fair budget), about 30
Musket Balls and 40–110 damage taken per minute.

## Way 2 — hunt (active, the default)
1. Walk the Underworld floor on solid ground (ash, the bridge, ruined houses' roofs — not Hellstone without Obsidian
   Skin) with auto-defend on.
2. Every so often check `get_entities` for a "Voodoo Demon".
3. When one is visible: move under it onto solid ground (it follows you), then
   `attack {target:<its entity id>, weapon:"Musket", ammo:"Musket Ball"}` — the attack holds fire while it is over
   lava and shoots once it is over solid ground.
4. After the kill: `pick_up_items {items:["Guide Voodoo Doll"]}` at once (Demons and Fire Imps keep coming).
Batch it: a run_plan of move_to steps along the floor (stretches of 40–80 tiles, back and forth over known solid
ground and along the bridge) covers ground while auto-defend fights; append more stretches before the plan runs dry.
Don't pause between stretches — keep walking. Turn back at lava you can't cross on solid ground.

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
