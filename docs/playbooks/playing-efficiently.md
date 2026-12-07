# Playing efficiently — rules for the playing LLM

How to play the real game (instance 0) fast and safely with the MCP tools. Collected from real play sessions; every
rule below cost time or a life once. Read this before every play session, together with `.claude/play-journal.md`.

## Keep the character moving while you think
- **Batch reads.** One `observe` per turn instead of 3–5 reads: it returns state + entities + plan + recent events
  in one reply (add `"inventory"` with `since_version` = the last reply's `inventoryVersion` to get only the slots that
  changed, `"task"`, `"drops"`, `"metrics_flags"` as needed). Reads that don't depend on each other (`observe` +
  `get_map`, `find` for two categories) go in ONE message; think once over all results.
- **Queue actions with `run_plan`.** Whenever the next 2+ steps are obvious (walk → restock → walk back; build a piece →
  clear enemies → next piece; a sell list), send them as one plan. The mod runs them back to back with no LLM pause.
- **Think ahead — the loop.** `run_plan {steps, wake: "steps_left:1"}` → it returns while the second-to-last step runs
  (`woke`, `plan_running: true`, the plan view with its `version`) → think → `edit_plan {if_version, append: [next
  steps], wake: "steps_left:1"}` → think → append again. Appended steps chain on with no stop, even onto a running last
  step; an append that arrives up to 5 s after the plan ended (nothing else started) still continues it. `step_done`
  wakes after every step. Wait for the end (default `task_done`) only when the next decision needs the outcome (a
  fight's result, a chest's contents). The character should never stand still waiting on you (idle was 12–22% of play
  time without this; engine test: 0.0 s gap vs 5.5 s).
- **Plan replies are compact:** a wait shows only the steps that changed since you last saw the plan (one line each)
  and the newest result; ask `verbose: true` only when you need every step's result.
- **Check it:** `get_metrics` `gaps` — plan / task gaps (how often and how long the character waited for you; median
  and total seconds) and `chained` (appends that arrived in time). The `[metrics]` log line shows them too.
- **Plan settings that work:** `stop_on: ["life_below:0.4"]`; at most `pause_on: ["hostile_near:4"]` or
  `["damage_above:120"]` — never `"hit"` or `hostile_near` above 5 (every slime pauses the plan). Give steps whose
  failure doesn't matter `on_fail: "skip"`. Only list sell/use steps for items you really have.
- **Visibility:** `loot_chest`, `mine` and `use_item` need the target in view (or seen before): put a `move_to` first.
- **Starting any task cancels the current one** (a running plan too; `wait` is a task). Reflexes keep running.

## Before a trip
- Put coins and valuables you don't need into a town chest: a death drops coins (Classic keeps items).
- Check `set_reflexes`: auto-defend on, weapon "auto" from Hardmode on (it ranks by damage after the threat's defense,
  never throws explosives, uses magic only with mana for 4 shots; the Musket alone lost 1 of 3 engine rope descents to a
  Black Recluse, auto none), "Musket" + "Musket Ball" before; `reserve_ammo` for boss ammo and thrown boss weapons
  (Hellfire, Jester's, Beenades, Grenades), `fallback_weapon`, `quick_heal_threshold` 0.5 (0.75 while bridge-building in the Underworld),
  `trash_when_full` for Dirt/Mud/Clay/Silt/Cobweb/Sandstone/Ash (not Acorn, not boss items), `on_respawn` = ONE
  `move_to` step out of the spawn house with `defend:false` (never a plan that switches auto-defend off).
  Re-check after every death or reload.
- Keep ≥5 free inventory slots; sell or stash junk first (Merchant, `sell`). An "inventory full, not picked up" note
  lists each left drop's value and rarity next to your cheapest stacks: trash one of those when the drop is worth more.
  Listed junk is trashed below 5 free slots and digging trashes dug junk that takes a new slot at 5 free; keep one stack of Stone/Mud you build with so it keeps stacking.
- `chop_tree` replants an Acorn after each tree (keep a few Acorns); herb seeds go with `place` on the tile above grass,
  a Clay Pot or a Planter Box.
- Carry torches, platforms, rope, a pickaxe, an axe (`chop_tree` needs one), potions.
- Keep 30+ cheap ammo (Musket Balls / Wooden Arrows, not in `reserve_ammo`) with the gun or bow: move_to shoots web-hung
  shafts and the webs beside a rope clear before sinking through them (a pickaxe cuts one web per swing; result `webShots`).
- Auto-defend with a repeater spends ~5 arrows a kill and ~35 a minute in a Hardmode jungle (engine 242): plan 1000+
  Wooden Arrows per long trip. Hardmode fix: an ENDLESS QUIVER (never runs out, fires Wooden Arrows) = 3996 Wooden
  Arrows (Merchant, 5 copper each, 2 gold) crafted at a Crystal Ball (Wizard, 10 gold). The Hel-Fire yoyo alone is no
  substitute on the move (engine: half the kills, 2-3x the damage taken).
- Travel home with the Magic Mirror (`use_item "Magic Mirror"`) or a Recall Potion — not by climbing.

## Fighting
- **Fight first:** when hostiles are near or hitting you, stop picking up / mining / walking and fight; collect drops
  when the area is clear.
- **Weapon:** the Musket is the most reliable ranged weapon pre-Hardmode (it kills Demons and Hellbats; Light's Bane
  can't reach Demons, and melee lost to Queen Bee and the Wall of Flesh). Buy Musket Balls in bulk (Arms Dealer).
- **Boss strategy `hold`** beat `kite` for Queen Bee (kiting wandered out of the jungle and enraged her). Fight on an
  OPEN floor with head room: a cramped nook or a floor with holes lost two Queen Bee fights (dodge jumps blocked).
  Fill floor holes with blocks before summoning; `check_biome` at the fight spot before Queen Bee.
- Boss fights you mean to finish: clear `emergency_item` first (`set_reflexes {emergency_item: ""}`) — with an
  emergency item set, the reflex Recalls you out when no heal can work and the next hits could kill, which ends the fight.
- Never raise `keep_distance` against the Wall of Flesh; never melee it. Follow `docs/bosses/*.md` "plan" sections.
- Summon, then `attack` at once (it waits for the boss to arrive). Moon Lord comes 12 s after the Sigil: `attack`
  then says "boss spawning ... in N s": wait that long and attack again.
- **Never kill a Prismatic Lacewing** (rainbow Hallow critter, 7:30 PM to midnight): a player kill summons the Empress of
  Light, and she killed the bot in its Moon Lord fight. Summon late bosses in daytime and away from Hallow ground; heed
  the "Prismatic Lacewing in view" warning (fire near it is held). Buy the Guide to Critter Companionship (Zoologist)
  and keep it in the inventory: your attacks then never hurt critters.
- Lunatic Cultist: the devotees only spawn while nobody is within ~72 tiles of the Dungeon entrance (any time of
  day): wait away from it, not at it. Walk up with `auto_defend` off (it stalls on the harmless devotees), then
  `attack target "all"` (see lunatic-cultist.md "Plan with the real kit"). Never Chlorophyte Arrows there.
- If a named ammo runs out, the same weapon goes on with other ammo of its class not in `reserve_ammo` (weapon_switch
  event "… ran out, firing Musket Ball"); only with none left does the attack end. Check the boss ammo right before a
  summon: auto-defend with set_reflexes ammo spends it on everything (Vortex Beater ~3.6 bullets/s).
- `attack` strategy fly_kite: progress should say "flying (N ticks of flight left)" with N going down. "STUCK on the ground" means the
  takeoff fails there (it kites on the ground meanwhile): cancel and start it again under open sky.

## Hazards (each one killed the bot once)
- **Hellstone, Hellstone Brick, Meteorite burn** without an Obsidian Skin Potion or Obsidian Skull (30 life/s):
  never stand on or press against them; drink Obsidian Skin (6 min) before Underworld work near them.
- **Lava:** don't mine veins inside lava lakes; build bridges a few rows above lava; kill Fire Imps/Demons before the
  next bridge piece; if you fall into lava without immunity, cancel everything and get out.
- **Never idle at the Underworld roof** (enemies hit through it): go down and fight on open ground, or leave.
- **Water:** move_to is breath-safe; never finish a bridge over water with solid blocks (it seals the surface).
- **Deep water pockets** (a chest on the floor of a flooded glowing-mushroom pocket): without Flippers or platforms the
  bot may not plan its way out from the floor. Carry platforms; a task stopped "stuck in water" means: move_to a dry
  stand at the pocket's rim (or place a platform at the surface), then go on.
- **Reads beside a wait are older than the wait's reply:** a `get_state` sent in the same message as `wait_for_task`
  can show a task "paused: surfacing" that the wait then reports ended; trust the wait (cancel_task's `note` says so).
- **Suffocation:** falling Sand/Silt buries you (20 life/s); the dig-out reflex mines you free — don't mine the tile
  that holds up sand above your own head.
- **Thorns** (Corruption/Crimson 10, Jungle 17 a touch, less defense; a touched thorn breaks): while 5 hits are
  affordable they show as `t` in get_map and move_to walks through them (about 1 life a thorn in endgame armour); at
  low life they are hazards again, so heal before crossing a thorn thicket.
- **Traps:** Explosives and pressure plates in caves; Dead Man's Chests (trapped gold chests) — skip them.
- **Encumbering Stone** blocks ALL pickups: trash it or put it in a chest.
- Goblin Army: stand your ground in town with auto-defend (`wait` rounds, the bow), not attack-all or kite
  (`get_playbook invasions`); a death respawns you at the town bed.

## Hardmode underground (from the first Hardmode sessions)
- Pre-Hardmode defense (18) dies there: craft armor from the first Hardmode bars before long trips (Cobalt Helmet first).
- Ore hunting with `explore_caves`: `stop_on: ["ore:hardmode"]` (or `"ore:Cobalt,Palladium"`) stops only on those ores;
  plain `"ore"` stops on every Copper/Iron vein. Started inside a biome it should avoid (e.g. the Glowing Mushroom one), it leads out.
- Drink Ironskin before descents; set `emergency_item: "Recall Potion"` and `quick_heal_threshold` 0.7 (Potion Sickness
  blocks the second heal). With Potion Sickness on, the Recall is the only way out: keep `emergency_below` ≥ 0.25 in
  Hardmode (hits of ~50 a second; it also fires early when two big hits would kill). The client log's `[heal]` lines
  say after a death whether the heal / emergency fired and why not.
- Skeleton Archers (Flaming Arrows 46–66) and Black Recluses (wall spiders, 73–106) line the shafts: stop and kill them
  with `attack {target: <id>}` instead of riding or exploring past them. If you are hit repeatedly and nothing hits
  back, leave the shooter's line of sight at once. Reflexes now do part of this: a seen shooter you can't shoot from
  here (its arrows arc over a lip) makes the bot step to a stand with a straight shot (reflex kind "line of fire") or out of its
  line; hits from an unseen one stop the task and take cover (`unseen shooter … direction (dx,dy)` recent event).
  Then decide: place a torch that way and `attack`, go around, or leave — don't just restart the same task.
  After a give-up the reflex leaves that shooter alone for 30 s, so the next task you start runs. Casters whose
  shots pass through blocks (Rune Wizard, Dark Caster) have no cover: shoot them first (a hit stops the volley) or leave.
- `explore_caves` with `stop_on: ["ore"]` stops on Copper too: use `stop_on: []` and `find {category:"ore"}` after.
- Hardmode ores need pickaxe power: Cobalt/Palladium 100, Mythril/Orichalcum 110, Adamantite/Titanium 150; they
  can't be blown up. Each smashed altar adds one ore tier.
- Hardmode nights: a mechanical boss can spawn by itself ("This is going to be a terrible night...", "You feel
  vibrations from deep below...", "The air is getting colder around you..."). Skeletron Prime killed the bot on the
  surface east of town. Before dusk be underground or done for the day; if one spawns and you aren't ready, go deep
  underground (it leaves at dawn) — don't run home along the surface.
- Invasions (Goblin Army, Pirates) camp the spawn bed: a Recall or a death lands you in the middle of them. Before
  any emergency Recall, check `get_state worldEvents`; while an invasion runs, set `emergency_item: ""` and keep
  `on_respawn` empty. **Pirates: never fight in the open** (engine: 9 of 9 open-ground runs died within 1.2 game
  minutes); build `shelter {mode: "box", window: "sides"}` on flat ground outside the protected area and let auto-defend
  shoot through the windows (0 deaths, ~7.5 kills a game minute). Full procedure: `get_playbook invasions`.
- `explore_caves` in the dark can fall into an unseen lava lake (underground desert x4470–4530 y1420–1490): keep an
  Obsidian Skin Potion active in lava areas, or avoid them.
- The Destroyer: fight it on platform rows hung 50+ tiles above the ground with open air below (near the ground its
  body hunts you through the blocks: every engine fight there was lost); Titanium Repeater + Unholy Arrows (the Arms
  Dealer sells them in Hardmode) + Regeneration/Endurance/Ironskin/Archery, summoned at 7:30 PM (a Cobalt Repeater
  doesn't finish it before dawn). The Twins and Skeletron Prime kill the bot
  on foot (0 of 12 with the current kit): no summon before wings. See docs/bosses/destroyer.md.
- Timing a summon (7:30 PM): poll `get_state` timeOfDay; never reach an hour with a long `wait` (a 55 s wait carried the
  clock from 7:19 PM to ~9:15 PM — the window was missed and the buffs weren't drunk). Drink buffs around 7:15 PM, then
  summon at 7:30. Don't stand on the sky arena through the night without a fight running: mechanical bosses spawn
  there by themselves.
- A boss fight longer than a buff (Moon Lord ~5 min, Endurance 4): `set_reflexes {"keep_buffs": ["Endurance Potion"]}`
  before the summon (carry 2-3) and only `wait_for_task` during the fight. Don't re-issue attack or `use_item` mid-fight:
  every restart costs (Moon Lord engine: steering between wakes never beat pure code; use_item + attack again won
  nothing back, keep_buffs 39 of 40). docs/bosses/moon-lord.md "LLM steering".
- Compare armor with real numbers (`inspect`/get_state defense) before selling: the Orichalcum Helmet (ranged) gave
  less defense than the Cobalt Helmet (melee) — helmets differ per class.
- Shops: `buy`/`talk_to_npc` need the NPC in view — walk outside the house first.

## Bound NPCs — always free them
A bound NPC you meet is a free upgrade for the town: walk next to it (in view, in reach) and `talk_to_npc` it; it moves
in once a free valid house exists (`check_housing`, `build_house`). Bound Goblin (caverns: Goblin Tinkerer — reforging,
Tinkerer's Workshop, Rocket Boots), Bound Wizard (caverns, Hardmode), Bound Mechanic (Dungeon), Webbed Stylist (spider
caves), Sleeping Angler (ocean shore). Never walk past one; note where it was in the journal.

## Reporting
- Log every inefficiency or bug (what you called, what happened, where, how long) to the coordinator's issues file,
  and copy the full `get_metrics` flags list there every ~20 minutes.
- Keep `.claude/play-journal.md` up to date: state, atlas of places found by fair play, lessons.

## Fishing bait
- Fishing needs bait (no bait, no cast). Shops near town sell none; the Angler sells nothing (quest rewards only).
- The Wood Fishing Pole takes plain Wood (vanilla: Ebonwood, Pearlwood etc. don't count); "Any Iron Bar" style
  ingredients take every member. Junk catches (Bass, Tin Can, Old Shoe…) fill the pack: put them on
  set_reflexes trash_when_full before a long fishing run, and bank catches with one `chest_deposit {items: [...]}`.
- Don't wander looking for bait critters: outside a town only ~1 in 15 surface spawns is a critter (the rest are
  slimes), and they appear 60-85 tiles off-screen. Measured: 6 game-minutes standing on open grass by day, far from
  town: 0 Grasshoppers/Worms/Butterflies (a few Stinkbugs after 1 PM). Our town is a Graveyard: its spawns are mostly
  zombies/ghosts, and its critters are Maggots (bait 22) and Ravens.
- Make them instead: cutting plants releases bait (vanilla `KillTile_DropBait`). `find {category:"bait_plant"}` lists
  patches ("14 bait plants x 2700-2719 (Tall Grass 10, Grass 4)"; get_map shows them as `"`), then
  `cut_plants {x1, y1, x2, y2, count}` over the patch (a few rows tall, up to 12000 tiles): it cuts only plants (never
  blocks, herbs, mushrooms; it walks to them without digging or building, so plants in sealed pockets are
  skipped) and catches each bait critter that pops out. Don't use mine_area for this: it digs the
  ground wherever the terrain steps. Free 2-3 slots first (a full pack stops catch: "inventory full").
  Chances per plant: tall grass 1/50 Grasshopper (bait 10) + 1/200 Worm (25); short grass 1/100 + 1/400; jungle plants
  1/80 (short) / 1/40 (tall) / 1/10 (big bushes) Grubby/Sluggy/Buggy (15-25+); small rubble piles underground 1/6 Worm.
  In a Graveyard Worms come out as Maggots. Measured (engine 83-cut-plants-bait, ~100 plants: 50 tall grass + 50 tall
  jungle plants): 1-6 bait per run, 3 on average, in ~28 game-s (~6 bait a game-minute). Best: the underground jungle's
  plants (the surface jungle is mostly thorns); surface forest grass is sparse near town (1 plant per 180 tiles seen).
- Also: Worms spawn on surface grass while it rains; Snails/Worms in the cavern layer; Fireflies at night and
  Butterflies by day only on some days (vanilla rolls a daily chance; some days none). Birds and Bunnies aren't bait.
- The Angler's daily quest is the big bait source: `talk_to_npc {name:"Angler", option:"quest"}` shows today's fish and
  where it's caught; with that fish in the inventory the same call turns it in (rewards: Apprentice/Journeyman/Master
  Bait, Fishing Potions, crates, better rods, coins). One quest a day: ask every morning, fish it, turn it in.

## Lunar Event
- While a Celestial Pillar stands, its monsters roam ~150 tiles around it on the surface: don't walk past a pillar on
  the way to something else (instance 0 died at the Stardust Pillar's edge going for Cactus). Go underground or around.
- Martian Madness centres on the world spawn and only spawns Martians within ~187 tiles of it on the surface; the
  Martian Saucer fully heals when you die and its Deathray/rockets pass blocks (docs/bosses/martian-saucer.md).
- You respawn at 50% life (vanilla, max(100, max/2)); quick-heal waits for the first hit after a respawn, so top up before re-entering a fight.
- Pillar fights (docs/bosses/lunar-pillars.md "Round 3"): each life is ONE Greater Healing (Potion Sickness 60 s) and
  lasts 25-90 s, so the fight is die and retry: the shield count and the pillar's damage stay through a death. Lives
  needed with Beetle + Repeater/Unholy (engine): Solar ~6 shield + 2 pillar, Nebula ~6 + 3, Stardust ~3 + 8,
  Vortex ~10 + 5. What decides it: not dying on the way in, and spending each life on the pillar.
  - Before each life: `set_reflexes {auto_defend: true, quick_heal_threshold: 0.6}`, drink Ironskin/Regeneration/
    Swiftness/Archery (+Endurance/Wrath), and arrive at FULL life (a quick-heal on the walk-in leaves Potion Sickness
    for the fight: heal or wait at Regeneration outside the zone; you respawn at 50%).
  - The long walk there (on_respawn legs): `move_to {x, y, defend:false}` with auto-defend ON and a weapon it may
    fire: passing fire shoots every hittable hostile on the way without stopping. NEVER put the only ammo of the
    auto-defend weapon in `reserve_ammo` (instance 0 reserved its Unholy Arrows: 10 min of jungle walking with 0 shots,
    117 hits, 1500 damage; engine 245, 300-tile jungle walk: 0 kills and 101-257 damage vs 10-11 kills and 35-54
    unreserved, for ~45 Unholy Arrows = ~16 silver). If get_state shows `autoDefend.noWeapon`, fix it before walking.
    `defend:true` takes no damage there but is ~1.7x slower (27-31 s vs 15-20 s per 300 tiles).
  - `attack {target:"pillar"}` from far away (shield up, none of its enemies in range, pillar > 110 tiles) walks toward
    the pillar by itself (to 90 tiles, shooting in passing), then fights there; while the shield holds it shoots other
    hostiles (jungle Derplings) only within 12 tiles, as their kills don't count.
  - Walk-in on open, walkable ground: start the attack at the zone edge and let it walk in fighting (engine: no walk
    deaths, the most pillar damage a life): `attack {target:"pillar", weapon:"Hallowed Repeater", ammo:"Unholy Arrow",
    strategy:"auto", heal_below:0.6, retreat_below:0, arena:{x1: <your x>, x2: <pillar x + 30>}}` then
    `wait_for_task {timeout_s: 300}`. The same call works shield up (its enemies, shooters and Flow Invaders first) and
    shield down (the pillar; Solar: not through a spinning Selenian).
  - Walk-in over rough ground (cactus, hot tiles, pits): `move_to` hops, then the attack within ~60 tiles with sight
    of the pillar. Inside a pillar zone move_to no longer stops to fight (auto-defend can't pause it there; passing
    fire still shoots), so `defend:true` and `defend:false` both walk through; before this fix `defend:true` died on
    the walk 11 of 12 times in the engine. Put a bed in a valid room (placed background walls) near each pillar.
  - Don't switch to shooting the enemies once the shield is down: it took 4% of the pillar a life instead of 14-25%.
  - Nebula: the hits are Floater lasers (each Floater: 3 eyes, a laser a second, only with a clear line, from any
    distance: blocks between you and it stop them), Predictor Piercers, Evolution Beast rams and its homing Nebula
    Spheres (through blocks, 7 s, slower than you: run straight away, don't sidestep). The attack dodges all of them;
    a move_to doesn't (it never stops in a zone), so on open ground start the attack at the zone edge (engine: 41% of
    the pillar a life vs 32% for move_to then attack).
  - Solar: Selenians leap at your head at 16 px/tick whenever they face you with a clear line (any range; from ~15+
    tiles they fall short), Srollers curl ~0.5 s then roll and bounce at you; the attack forecasts both and dodges
    (engine: 86% of the pillar a life shield down, walk-ins 75-84%). Use the attack, not a bare move_to, near them.
    Crawltipedes dive only when there is no ground within 15 tiles under you: don't fly high there.
  - Vortex: Storm Divers charge ~0.5 s and fire 4 lasers at 30 px/tick, only when you are within ~45° of level with
    them (they fly beside you at your height): ~70% of the damage. Alien Queens' goop (1 a second, leads your motion,
    half the hits give Distorted: you float/bob, wings don't lift) stops while you keep hitting the Queen: shoot Queens,
    kill Hornets before they grow into Queens, and keep a clear line to the pillar (out of its sight it drops lightning
    and Hornets on your head). The attack forecasts the volleys, the goop arcs and Distorted; shield-down lives ~40 s.
    Shield down, the best spot by far: dig a 2-wide shaft ~25 deep right under the pillar's centre and stand at its
    bottom: `attack {target:"pillar", strategy:"hold", arena:{x1:<shaft x>-3, x2:<shaft x>+4}}` (engine: 62% of the
    pillar a life, lives ~2 min, vs 15% and ~35 s on open ground). A shaft beside it does nothing (no line to the pillar).
  - After the kill its leftover monsters stay a while: wait them out. Fragments float (no gravity, up to ~25 tiles over
    the ground) and pick_up_items/move_to can't fly to them yet: `build_platforms` a row under them, then pick up.
- When a move/mine stalls ("path changed at Jump", "stuck"), log it in the issues file WITH a get_map crop (~30x20) around the spot: the devs can only fix what they can rebuild.
