# Wiki audit: what standard player knowledge would change

This compares what the mod and its plans do ([gear-plan.md](gear-plan.md), [hardmode-plan.md](hardmode-plan.md),
[flight.md](flight.md), [bosses/](bosses/), [MCP-tools.md](MCP-tools.md)) with what terraria.wiki.gg and its strategy
guides tell players. It was written 2026-11-29 for the real character: 300 life, 18 defense (Ancient Gold Helmet,
Ancient Shadow Scalemail + Greaves), Hermes Boots, Shackle, Grappling Hook; Platinum Bow + ~700 Wooden Arrows, Musket
(no balls), Light's Bane; Nightmare Pickaxe; 26 Lesser Healing Potions, 17 Glowing Mushrooms, 739 Rope, ~0 coins. Eye,
EoW, King Slime and Skeletron are dead, and the Goblin Army is active. Queen Bee (lost once) and the Wall of Flesh are
still to do.

All wiki facts are for Desktop. The wiki pages describe 1.4.5/1.4.6, so wherever a page notes a change made after
1.4.4, the 1.4.4 rule is given here. Recipes still have to be checked in game with
`list_recipes {name, craftable_only: false}` before relying on them. Nothing here is about the real world's layout.

Ranked by impact on finishing the game **fast and safely**. Tags: **[code]** needs a mod/MCP change, **[plan]** only a
plan, doc or play-step change, **[bench]** an engine benchmark in a test instance first. Effort: S (< 1 h), M (half a
day), L (a day or more).

## Top 10 at a glance

| # | Item | Tag | Effort |
|---|---|---|---|
| 1 | Turn the 26 Lesser Healing Potions + 13 Glowing Mushrooms into 13 Healing Potions | plan | S |
| 2 | A `sell` tool: we have ~0 coins and nothing to earn them with | code | M |
| 3 | Shadow Key → Shadow Chests on the Underworld trip (Hellwing Bow, Hellfire Arrows, Restoration Potions) | plan | S |
| 4 | Cobalt Shield → Obsidian Shield (knockback immunity): the WoF bridge and lava deaths were knock-offs | plan + bench | S-M |
| 5 | Fall model: 25 tiles in vanilla, liquids/rope/hook/Horseshoe cancel it; the planner uses 20 | code | M |
| 6 | Ropes as a movement primitive (739 in the bag): descend and climb hellevators safely | code | L |
| 7 | Queen Bee: fight in or next to the hive, she can't be escaped by Recall, honey regen | plan | S |
| 8 | Recall/Magic Mirror while Horrified (WoF) or during Queen Bee is a trap: guard it | code | S |
| 9 | Nurse healing between fights and during the Goblin Army defence in town | code | S-M |
| 10 | Sleep in a bed to run time ×5 (waiting for night/day) | code | S-M |

---

## 1. Craft Healing Potions from what we carry [plan] S

- **Players:** Healing Potion = 2 Lesser Healing Potion + 1 Glowing Mushroom at a placed Bottle/Alchemy Table, and it
  heals 100 instead of 50. The potion sickness is the same (60 s), so per minute of fighting it doubles the healing.
  ([Healing Potion](https://terraria.wiki.gg/wiki/Healing_Potion))
- **We:** the plans count "20+ Lesser Healing Potions". The character carries 26 Lesser and 17 Glowing Mushrooms (the
  Underground Jungle/mushroom biome gives more).
- **Gap:** in every Queen Bee/WoF benchmark the healing per minute is the limit, not the stock of potions.
- **Do:** at the home Bottle `craft {item: "Healing Potion", count: 13}` (check first with `list_recipes`). Keep a
  few Lesser ones for trips. Re-run the WoF scenario 40/43 benchmarks with Healing Potions (dev wear) to measure the
  effect; expect fewer deaths at `heal_below 0.75`.

## 2. A `sell` tool, and a money plan [code] M

- **Players:** an NPC buys items back at 1/5 of their value, 133% of that with a happy NPC. Good things to sell: spare
  chest weapons and accessories (duplicates, the Mace, Shoe Spikes, Flare Gun), gems, spare ore/bars, the Golden Key
  chest's off-class items (Muramasa, Blue Moon, Valor, Magic Missile, Aqua Scepter), Life Crystals once at 400, the
  Shadow Chests' gold. Pre-Hardmode bosses also drop coins. Coins in a Piggy Bank/Safe can be spent in shops.
  ([Guide:Making money](https://terraria.wiki.gg/wiki/Guide:Making_money), [NPC happiness](https://terraria.wiki.gg/wiki/NPC_happiness))
- **We:** `buy` exists and already uses Piggy Bank/Safe coins (`Player.BuyItem`, BuyTask.cs). There is no sell
  tool. gear-plan G says "sell nothing (no sell tool), so coins come from chests, pots and enemies".
- **Gap:** the route needs money every step: Minishark 35 g and Illegal Gun Parts (the Megashark), Musket Balls (the
  Musket has none), Rocket Boots and the Tinkerer's Workshop, a Piggy Bank (1 g), pylons (10 g each), Nurse heals,
  reforges.
- **Do:** add `sell {name, item, count}`, the mirror image of BuyTask: walk to the NPC, open the shop, sell through
  vanilla's sell path (`Player.SellItem` plus the shop-sell helper, so the price includes happiness). Refuse
  favourited items and keep a configurable keep-list (keys, the current weapons and ammo, potions). Add a "sellable
  junk" summary to `get_inventory` (value per stack). Effort M (BuyTask is the template).

## 3. Shadow Key → Shadow Chests in the Underworld [plan] S

- **Players:** the first Locked Gold Chest generated in the Dungeon (usually the highest one) always holds a
  **Shadow Key**, and other Dungeon gold/water chests have 1/3. The key is never used up. Each Underworld **Shadow
  Chest** (on or in the ruined houses) holds one of Sunfury, Flower of Fire, Flamelash, Dark Lance or **Hellwing Bow**
  (1/5 each). Half the chests also have **50-74 Hellfire Arrows**, half have 15-20 Restoration Potions and half have
  15-29 Meteorite Bars, plus Spelunker potions and 2-4 gold.
  ([Shadow Key](https://terraria.wiki.gg/wiki/Shadow_Key), [Shadow Chest](https://terraria.wiki.gg/wiki/Shadow_Chest), [Hellwing Bow](https://terraria.wiki.gg/wiki/Hellwing_Bow))
- **We:** `loot_chest` already unlocks Shadow Chests with the Shadow Key (ChestAccess.cs). The gear plan's Underworld
  trip (C/D) only plans Hellstone, Obsidian and the Hellforge, and the Golden Key chest (F) is planned for its primary
  item only.
- **Gap:** free Hellfire Arrows and a strong bow (Hellwing Bow: 22 damage, use time 13, Wooden Arrows become bats
  that pierce without limit; the wiki's ranger pick for pre-WoF crowds) sit beside the Hellforge we have to visit
  anyway. The Restoration Potions heal more with a shorter cooldown.
- **Do:** check the Dungeon chests already looted for a Shadow Key in `get_inventory`. If there is none, open the
  Golden Key chest (754,818) and look for its secondary items. With the key, the Underworld trip loots every Shadow
  Chest it sees (`find {category: "chest"}` there; Mimics disguised as locked Shadow Chests exist only in Hardmode). Add a WoF
  benchmark row for the Hellwing Bow + Wooden Arrows (scenario 43).

## 4. Cobalt Shield / Obsidian Shield: knockback immunity [plan + bench] S-M

- **Players:** the Cobalt Shield (Locked Gold Chest 1/7) makes the player immune to knockback. With an Obsidian Skull
  at a Tinkerer's Workshop it becomes the **Obsidian Shield** (also fire-block immunity). The hellevator guide names it
  against enemies knocking you around in the shaft. The Queen Bee page: "Bees push players around. Without a Cobalt or
  Obsidian Shield, a grappling hook can anchor you to blocks."
  ([Cobalt Shield](https://terraria.wiki.gg/wiki/Cobalt_Shield), [Queen Bee](https://terraria.wiki.gg/wiki/Queen_Bee), [Guide:Hellevator](https://terraria.wiki.gg/wiki/Guide:Hellevator))
- **We:** the gear plan lists the shield as one of the Golden Key's possible items. But **every WoF end-to-end loss
  was a knock-off** (Demon sickles, Tortured Souls), the Rolling Cactus knocked the bot into lava, and Underworld mining
  died to knockback into pools (gear-plan D "Knockback ... is what still puts the player into lava").
- **Gap:** one accessory removes the cause of most of our lava deaths. We treat it as a lucky drop.
- **Do:** (a) benchmark scenarios 40/64 with `wear: ["Cobalt Shield"]` to measure it. (b) If it helps as expected, make
  it a goal: Golden Keys drop from Dungeon enemies (about 1 in 65 per kill, wiki Golden Key), and each opens one more
  Locked Gold Chest, which can also hold the Handgun (Phoenix Blaster) and the Shadow Key. A Dungeon farm walk (kill
  Dungeon enemies in the upper Dungeon with auto-defend, `pick_up_items`, `loot_chest`) is cheap with Skeletron dead.
  (c) Once the Goblin Tinkerer moves in: `craft "Obsidian Shield"`.

## 5. Fall damage and fall resets, modelled like vanilla [code] M

- **Players:** a fall of up to **25 tiles** (from where vertical speed was last 0) does no damage, beyond that it does
  10 per tile. Landing in liquid more than 1 tile deep, on cobwebs, or with the Lucky Horseshoe or a Featherfall Potion
  cancels it. A grappling hook, rope, the Umbrella, a double jump or a teleport resets the count, and so does
  enemy knockback on Desktop.
  ([Fall damage](https://terraria.wiki.gg/wiki/Fall_damage))
- **We:** `ProfileBuilder` sets `SafeFallTiles = 25 + extraFall - 5` (the margin makes it 20).
  `NoFallDamage` = noFallDmg or wings. The pathfinder's `SafeLanding` only counts drop rows. There is no credit for a
  water landing, a hook or rope catch, or Featherfall, and the explore-down descent builds platform ladders instead.
- **Gap:** deep drops are planned as builds (slow, platform-hungry) where a player drops into the shaft's water or
  catches the rope. Possibly the margin is too large: vanilla counts the start and landing tiles, so measure it rather
  than guess.
- **Do:** (a) measure the exact threshold in the engine (drop 24/25/26/27 rows: damage?) and set the margin to 1-2
  rows. (b) Count a landing cell with liquid ≥ 2 tiles deep (not lava without immunity) as safe at any height. (c) Count
  Featherfall (`p.slowFall`) like noFallDmg, with a slower fall in JumpModel. (d) Combine with items 6 and 13 (rope/hook
  catches). (e) Put the Lucky Horseshoe on the route (item 12).

## 6. Rope as a movement primitive [code] L

- **Players:** a line of Rope down a hellevator lets you climb, slide down, or catch yourself before a fall ("Placing a
  line of Rope to catch onto"). Rope is also "the fast way to move up or sideways without placing blocks". It is the
  standard pre-wings way up and down shafts and to sky islands.
  ([Guide:Hellevator](https://terraria.wiki.gg/wiki/Guide:Hellevator))
- **We:** 739 Rope in the bag and none of the planners uses it. Climbs place platforms or blocks (a single 45-tall
  platform column "stalled after 7 tiles"; the sky staircase costs ~850 platforms). The explore-down descent uses a
  platform ladder. BuildPlatformsTask only knows rope tiles as an anchor.
- **Gap:** the hellevator and the sky staircase are the two biggest build costs on the route. With rope they become
  one column of rope tiles placed from where you hang.
- **Do:** model rope tiles in the pathfinder (climb up/down at a fixed speed, can stand still, jump off sideways, no
  fall damage while holding). Add a `climb` mode to `move_to`/`explore up|down` that places Rope above or below while
  hanging on it (vanilla reach). Let explore-down lay a rope line down the hellevator so the way back up is a climb.
  Engine benchmark: a 150-deep shaft descent and climb, time and damage vs the platform ladder. Effort L (new move
  kind), but it pays back on every shaft and on the sky staircase (scenario 81).

## 7. Queen Bee: what the guides do differently [plan] S

- **Players:** fight her **in the hive** (Hive blocks count as jungle tiles, and the honey pool gives the Honey buff:
  more regeneration, which stacks with Regeneration Potions). Put platforms about every 5 tiles. Use piercing ammo
  (Jester's/Unholy) aimed at her tail to pop the bees as they spawn. A grappling hook anchors you against the bees'
  push. She **does not despawn when you leave**: if you teleport (Mirror/Recall) she chases you across the map, and
  only the death of every player ends her. Aim for ~300 life. Bring a Campfire and a Heart Lantern.
  ([Guide:Queen Bee strategies](https://terraria.wiki.gg/wiki/Guide:Queen_Bee_strategies), [Queen Bee](https://terraria.wiki.gg/wiki/Queen_Bee))
- **We:** [bosses/queen-bee.md](bosses/queen-bee.md) digs a 90×24 room out of mud next to the hive. It loses jungle
  tiles (we found the enrage only afterwards) and has to replant Jungle Grass Seeds. The plan's buffs are Ironskin,
  Regeneration and Archery, with no Honey or Campfire, and it uses Lesser Healing.
- **Gap:** the arena work fights the biome count. The plan doesn't mention that she follows a Recall: a retreat home
  means fighting her enraged in town.
- **Do:** plan change in queen-bee.md: (a) prefer an arena that keeps the hive or jungle grass around it (widen the
  hive's own cavity, or dig the room through the hive edge so Hive blocks remain in the 169×124 scan). (b) Place a
  Campfire in the room and leave a honey pocket reachable at one end as a regen stop. (c) Take Healing Potions (item 1)
  and Jester's/Flaming Arrows, never Wooden only. (d) Never Recall during the fight (item 8). (e) She is the best
  next boss for the bow: The Bee's Knees (1/3) turns Wooden Arrows into piercing bees, and is listed by the wiki's
  ranger setup for the WoF.

## 8. No Recall/Mirror while Horrified or during Queen Bee [code] S

- **Players:** "Don't use a Teleporter, Mirror, or Recall Potion while Horrified. It can kill you on arrival at spawn"
  (the Wall kills Horrified players when it reaches the world's edge, or drags them back). Queen Bee follows a teleport.
  ([Guide:Wall of Flesh strategies](https://terraria.wiki.gg/wiki/Guide:Wall_of_Flesh_strategies))
- **We:** BossFacts knows the WoF's Horrified rule as text. `use_item "Recall Potion"` is not guarded, and the LLM
  used Recall to get home after jungle trips.
- **Do:** `use_item` refuses Recall Potion / Magic Mirror / Ice Mirror while the Horrified buff is on or a Queen Bee
  is alive (with a reason that explains why), and allows them with an explicit `force: true`. Add the rule to
  get_boss_info's tips for both. Effort S.

## 9. Nurse healing [code] S-M

- **Players:** the Nurse heals all missing life and removes debuffs for coins. After Skeletron in Classic it costs about
  25 silver per 100 life (18-37 silver depending on her happiness; she loves the Arms Dealer as a neighbour). Players
  fight near her house and run to her between waves.
  ([Nurse](https://terraria.wiki.gg/wiki/Nurse))
- **We:** the Nurse lives in town. `talk_to_npc` opens the chat, but there is no button press for "Heal". The Goblin
  Army plan stands in town among the NPCs (benchmark 79: town = the only pre-HM kit that won), which is the ideal
  Nurse situation.
- **Do:** add `nurse_heal` (walk to the Nurse, open the chat, the vanilla heal button path, the price shown first, fail
  if it costs more than `max_cost`). Use it in the Goblin Army plan (heal between waves instead of drinking potions) and
  before every trip. This needs coins (item 2). Effort S-M.

## 10. Sleep to fast-forward time [code] S-M

- **Players:** lying in a bed (the head half) runs time 5× (an in-game hour in ~12 s). It doesn't work during
  invasions, Blood Moons, eclipses or boss fights, and a hit wakes you.
  ([Bed](https://terraria.wiki.gg/wiki/Bed))
- **We:** `use_bed` only sets the spawn point. `wait` passes time at 1× (max 60 s per call). The plans wait for night
  (mechanical bosses, Illegal Gun Parts at night, the Eye, star-night.sh), for dusk/dawn, and for herbs to grow.
- **Do:** `use_bed {sleep: true, until: "dusk"|"dawn"|"<hh:mm>"}`: lie down, wait until the time or a hit or an event,
  get up. Report when sleeping can't speed time (invasion, Blood Moon, boss). It saves several real minutes per night
  wait. Effort S-M.

## 11. Necro armour vs Molten armour for a ranger [plan + bench] M

- **Players:** the wiki's pre-WoF ranger setup names **Necro armour** (Work Bench: 150 Bone + 135 Cobweb in total;
  19 defense; +15% ranged damage, +10% ranged crit with the set). Molten is 25 defense with a melee set bonus.
  ([Necro armor](https://terraria.wiki.gg/wiki/Necro_armor), [Molten armor](https://terraria.wiki.gg/wiki/Molten_armor), [Guide:Class setups](https://terraria.wiki.gg/wiki/Guide:Class_setups))
- **We:** the gear plan picks Molten (45 Hellstone Bars) and calls Necro "weaker". Bones drop from Dungeon skeletons,
  which are safe now that Skeletron is dead. Cobwebs are everywhere in caves.
- **Gap:** Necro can be made **before** the Underworld trip, with no Obsidian or Hellforge. +15% damage and crit may
  shorten every fight by ~20%. The trade-off was never measured.
- **Do:** benchmark scenario 43 (WoF) and 79 (Goblin Army) with Necro vs Molten (dev wear). If Necro wins or ties,
  route: Dungeon farm (Bones, Golden Keys, item 4) → Necro → Underworld. The Hellstone then goes to the Molten Fury,
  Hellfire Arrows and Imp Staff instead of armour (and saves ~135 Hellstone).

## 12. Sky islands before Hardmode: Lucky Horseshoe, Shiny Red Balloon [plan] M

- **Players:** each island has one Skyware Chest: Shiny Red Balloon, Starfury, **Lucky Horseshoe** (no fall damage
  at all; back in Skyware chests since 1.4.4) or Celestial Magnet. The first four islands give these items in a fixed
  order. On a large world the islands sit 325-600 tiles up. You reach them with a staircase or a rope and a sky bridge,
  and Fallen Stars land on islands (a hint they are there). Harpies are the danger.
  ([Floating Island](https://terraria.wiki.gg/wiki/Floating_Island), [Lucky Horseshoe](https://terraria.wiki.gg/wiki/Lucky_Horseshoe))
- **We:** sky floors are planned only in Hardmode (Wyvern farm, scenario 81 staircase), and no island has been looked
  for.
- **Gap:** the Horseshoe solves every fall question (item 5) and makes the hellevator a free-fall. The Balloon adds
  jump height (Queen Bee, Twins), and with the Horseshoe at a Tinkerer it becomes a Horseshoe balloon.
- **Do:** fair search while doing other things: watch the sky above long surface walks. `get_map` shows what is on
  screen, and a waterfall or the island's underside is visible from the ground. Climb with rope (item 6) or
  the existing `build_platforms rows` staircase, `loot_chest` the Skyware Chest. Cheap once rope climbing exists.

## 13. Grappling hook as a movement primitive [code] M-L

- **Players:** "hooks are called essential for exploring and boss fights". A hook catches a fall (it resets fall
  damage), climbs to a ceiling, crosses gaps and anchors you against knockback.
  ([Guide:Game progression](https://terraria.wiki.gg/wiki/Guide:Game_progression), [Fall damage](https://terraria.wiki.gg/wiki/Fall_damage))
- **We:** the Grappling Hook is equipped and used by one reflex: re-grab the bridge after a knock-off over lava
  (GrappleRescue; 0 of 16 runs ended in lava with it). The pathfinder doesn't hook.
- **Do:** (a) a pathfinder move kind "hook up to a solid tile within 18 tiles" (Grappling Hook reach), so that shafts
  and ledges cost no platforms. (b) Use the GrappleRescue reflex on any fall that would hurt (not only over lava), and
  against Queen Bee's push. Model the hook reach from `Main.projHook`/the item's shoot speed. Engine test: ledge climbs
  and shaft drops with/without.

## 14. Magic Mirror instead of Recall Potions [plan] S

- **Players:** Underground and Cavern **Gold Chests** hold one of Band of Regeneration, **Magic Mirror**, **Cloud in a
  Bottle**, Hermes Boots, Mace or Shoe Spikes (1/6 underground, ~2/15 in caverns). Lava-layer Gold Chests can hold the
  Lava Charm (1/20). The Magic Mirror is an unlimited Recall.
  ([Gold Chest](https://terraria.wiki.gg/wiki/Gold_Chest))
- **We:** 3 Recall Potions left. `explore_caves stop_on: ["chest"]` exists, and the gear plan lists cave accessories
  as "on the way".
- **Do:** make "loot every Gold Chest seen" a standing rule on cave trips (`stop_on: ["chest", "life_crystal"]`,
  then `loot_chest`). This also fills the Life Crystals (to 400) and the empty accessory slots: Band of Regeneration,
  and Cloud in a Bottle once the planner knows double jumps (item 22). Recall Potions can be crafted
  (`list_recipes {name: "Recall Potion", craftable_only: false}`).

## 15. Pylons and NPC happiness [code + plan] M

- **Players:** a pylon costs 10 gold from a vendor NPC with another NPC nearby. In **1.4.4** the vendor also had to be
  happy enough: a price modifier of 90% or better (removed in 1.4.5.0). It works with 2+ housed NPCs within 169×124
  tiles, in its biome (Forest, Jungle, Cavern, Snow, Desert, Ocean, Hallow, Mushroom). In 1.4.4 it was **blocked while
  a boss or invasion is active**. You teleport by opening the map near a pylon and clicking another. Happiness:
  crowding (more than 3 NPCs within 25 tiles is a penalty), solitude, liked/loved neighbours and biomes; happy NPCs sell
  at 75% and buy at 133%.
  ([Pylons](https://terraria.wiki.gg/wiki/Pylons), [NPC happiness](https://terraria.wiki.gg/wiki/NPC_happiness))
- **We:** the world is 8400 wide. The town is at x~4200, the jungle base at ~5780, the Dungeon at ~770, the Underworld
  2000 rows down. Every trip is walked; travel-west.sh crossed the Dungeon route. There is no pylon tool, and
  `check_housing` reports residents but not happiness.
- **Do:** (a) `check_housing`/`talk_to_npc` reports each NPC's happiness (`ShopHelper` price adjustment). Then lay out
  the town for it: Nurse beside the Arms Dealer, split crowded houses. (b) A `pylon_teleport {to: "Jungle"}` tool:
  vanilla's map-click teleport, legal only near a working pylon. (c) Route: Forest pylon in town, Jungle pylon at the
  jungle base (the Witch Doctor arrives after Queen Bee, plus one more NPC there), Cavern pylon at the hellevator bottom
  (2 NPC houses there). This needs ~30 gold (item 2). It pays back on every jungle, Plantera and Golem trip. Effort M.

## 16. Hellevator done the standard way [plan] S

- **Players:** dig straight down, **not near the Jungle** (Jungle Temple, water). At the bottom, land in a small pool
  of water just above the Underworld (it doesn't evaporate there) or use a rope line, Horseshoe or hook. Explosives
  (the Demolitionist sells Dynamite/Bombs) and Mining Potions speed it up. Gills Potions for water, Obsidian Skin for
  lava. Back up by Mirror/Recall. A 3-wide shaft also works as an evil-spread barrier.
  ([Guide:Hellevator](https://terraria.wiki.gg/wiki/Guide:Hellevator))
- **We:** today's lessons match this (dry forest near town, not the desert or the jungle). explore-down digs a 2-wide
  shaft with platform ladders and walls water off.
- **Do:** plan change for the dig in instance 0: the shaft from dry forest **in town** (so the Recall/spawn is its
  top and the Nurse is next to it). Once the floor is near, carry 2 Water Buckets and pour them into a 1-wide pit at
  the bottom of the shaft so later trips drop into it (item 5b). `blast` with Dynamite/Bombs where the Demolitionist
  lives, and a Mining Potion if one drops. Keep the shaft 3 wide where cheap: it is also a containment line for the
  Hardmode spread (item 21).

## 17. Wall of Flesh: details the guides add [plan] S

- **Players:** aim for ~400 life. Kill the Hungry first with piercing weapons, then the **eyes (defense 0)**. Blocks
  rather than platforms over the lower eye (halves lasers). Build from the Underworld's **outer edges** (ruined houses
  cluster toward the middle) and summon at the far left or right for the most room. Archery, Ironskin, Endurance,
  Regeneration, Swiftness; Calming against spawns. Weapons named for rangers: Phoenix Blaster (Handgun + 10 Hellstone
  Bars), Hellwing Bow, Molten Fury, Bee's Knees, Star Cannon (fast, but eats Fallen Stars), Beenade.
  ([Guide:Wall of Flesh strategies](https://terraria.wiki.gg/wiki/Guide:Wall_of_Flesh_strategies), [Guide:Class setups](https://terraria.wiki.gg/wiki/Guide:Class_setups))
- **We:** [bosses/wall-of-flesh.md](bosses/wall-of-flesh.md) already matches most of this (Stone Block bridge,
  Calming, kill_minions, eye first, ~1000-1400 tiles), and benchmarks show Molten Fury + Hellfire 3/3. It plans 300 life.
- **Do:** (a) reach 400 life (5 more Life Crystals) before the WoF. (b) Benchmark Hellwing Bow + Wooden Arrows (bats
  pierce, no ammo cost) and Bee's Knees in scenario 43, plus Cobalt Shield (item 4) and Healing Potions (item 1).
  (c) Plan the bridge from an Underworld edge region found by exploring, and never Recall mid-fight (item 8).

## 18. Arena regeneration: Campfire, Heart Lantern, Honey, Sunflower [plan] S

- **Players:** every boss arena gets Campfires (Cozy Fire regen) and Heart Lanterns (Heart Lamp +1 life/s within
  170×125 tiles; recipe a Life Crystal + 4 Chain). They stack with each other and with Honey and Regeneration. Sunflowers
  give Happy! (move speed, fewer spawns).
  ([Heart Lantern](https://terraria.wiki.gg/wiki/Heart_Lantern), [Guide:Game progression](https://terraria.wiki.gg/wiki/Guide:Game_progression))
- **We:** a Campfire was used for the Eye. Heart Lantern + Campfire appear only in the Plantera/Golem benchmarks
  ("halve the damage taken").
- **Do:** carry a Campfire (wood + torches) on every boss trip and `place` it in the arena middle (Queen Bee room,
  WoF bridge start). After 400 life, turn spare Life Crystals into Heart Lanterns (4 Chain = Iron Bars) instead of
  ignoring them. A Sunflower in the arena when one is at hand.

## 19. Well Fed and cheap buff potions; herbs in Planter Boxes [plan + small code] M

- **Players:** Well Fed (any cooked food at a Cooking Pot, e.g. cooked fish or Bowl of Soup) is a long small all-round
  buff (+defense, damage, crit, speed). The standard pre-WoF potions are Ironskin (Iron Ore + Daybloom), Regeneration
  (Mushroom + Daybloom), Archery (Lens + Daybloom), Swiftness, Endurance and Calming. Ammo Reservation is for rangers.
  Herbs grow fast in **Planter Boxes** (Dryad, 1 silver each, any herb in any box; in 1.4.4 some boxes only after
  progress) or Clay Pots, and bloom under their own conditions (Daybloom by day, Moonglow at night, Blinkroot at random,
  Waterleaf in rain, Fireblossom at dusk/dawn, Deathweed under a Blood/full moon, Shiverthorn after some time).
  ([Guide:Class setups](https://terraria.wiki.gg/wiki/Guide:Class_setups), [Planter Box](https://terraria.wiki.gg/wiki/Planter_Box))
- **We:** every benchmark that wins assumes Ironskin + Regeneration + Archery (+ Endurance in Hardmode). In instance 0
  potions come from what happened to drop. `plant` exists for grass seeds; whether it places herb seeds into Planter
  Boxes was not checked.
- **Do:** (a) a home herb farm: 2 rows of ~20 Planter Boxes from the Dryad (or Clay Pots: Clay at a Furnace) on the
  roof of a town house, seeds from cut wild herbs. `plant` needs to accept herb seeds on Planter Boxes/Clay Pots (small
  code change, verify in a test instance). `find {category: "plant"}` already reports "(blooming)". (b) A Cooking Pot
  and Bowl of Soup/cooked fish for Well Fed before each boss. (c) Check every recipe with `list_recipes` once and write
  them into gear-plan.md.

## 20. Imp Staff and minions for a ranger [bench] S

- **Players:** a minion adds damage on its own, with no ammo, whatever weapon you fire. The Imp Staff (17 Hellstone
  Bars) is the standard pre-WoF minion. Mana Crystals (5 Fallen Stars) give the mana to summon.
- **We:** the gear plan lists the Imp Staff as optional, not benchmarked. star-night.sh collects Fallen Stars.
- **Do:** WoF scenario 43 with Molten Fury + Hellfire + an Imp (`use_item "Imp Staff"` before the summon). If the kill
  time drops a lot, put the 17 bars in the Hellstone budget. Same for Queen Bee with a Finch Staff (Living Tree
  chests) if one turns up.

## 21. Hardmode spread: protect the jungle before the WoF dies [plan] S-M

- **Players:** killing the WoF carves Hallow and Corruption stripes through the world, and afterwards the evil spreads
  faster. "Watch world purity." Plantera, Life Fruit, Chlorophyte and the Temple all need a healthy Underground
  Jungle. Dig 3-wide trenches or hellevators as barriers, and buy Purification Powder from the Dryad.
  ([Guide:Game progression](https://terraria.wiki.gg/wiki/Guide:Game_progression), [Guide:Hellevator](https://terraria.wiki.gg/wiki/Guide:Hellevator))
- **We:** hardmode-plan.md mentions the faster spread but plans nothing against it. Our jungle base sits next to the
  corrupt surface (x ~5300-5650).
- **Do:** before the WoF, one 3-wide shaft (or a trench of a few columns) between the corruption at ~5650 and the
  jungle at ~5715, from the surface down to the cavern layer (explore down + `mine_area`). Purification Powder from the
  Dryad on corrupted grass touching the jungle. It's a cheap insurance against losing the Plantera route.

## 22. Double jump and the other movement accessories [code] M

- **Players:** Cloud in a Bottle (Gold Chests) / Blizzard / Sandstorm in a Bottle, Shiny Red Balloon, Shoe Spikes /
  Climbing Claws (wall slide), Lucky Horseshoe are the pre-wings mobility kit. The Queen Bee guide's first accessory
  advice is "prioritize vertical mobility". A mid-air jump also resets fall damage.
  ([Guide:Queen Bee strategies](https://terraria.wiki.gg/wiki/Guide:Queen_Bee_strategies))
- **We:** the flight model covers wings and rocket boots. JumpModel/MiniPhysics know no extra jumps, balloon jump
  boost or wall slide (no grep hit for extraJump/Cloud in a Bottle).
- **Do:** read `hasJumpOption_*`, `jumpBoost`, `spikedBoots` in ProfileBuilder. Model the extra jump in JumpModel (one
  more `jumpHeight` impulse in the air), the balloon boost and the wall slide. Let Evasion use the extra jump. The engine
  traces work the same way as flight.md did (dev_controls). Then Cloud in a Bottle/Balloon are worth equipping for
  Queen Bee and the WoF.

## 23. Blood Moon and other night events [code S + plan]

- **Players:** a Blood Moon (1/9 nights, once someone has more than 120 life) brings far more surface spawns. Towns
  don't suppress them, zombies open doors, and sleeping doesn't skip the night. If underequipped, go underground. Its
  drops include the Shark Tooth Necklace and the Money Trough (a portable Piggy Bank).
  ([Blood Moon](https://terraria.wiki.gg/wiki/Blood_Moon))
- **We:** get_state reports bloodMoon. The `play` prompt's night advice (shelter) doesn't mention it, and the
  instance-0 town defence assumes town NPCs help.
- **Do:** in the `play` prompt: under a Blood Moon don't start surface work, go underground or into a closed shelter,
  and block doors (a block in front of the door). Don't plan a sleep (item 10). Add it to `shelter`'s description: in a
  house, zombies open doors.

## 24. Breath, honey and shimmer [code] S-M

- **Players:** you drown in water and honey alike. A Gills Potion (Waterleaf + Coral, at a Bottle) or the Breathing
  Reed makes deep jungle water safe. 1.4.4 adds the **Shimmer** lake (an Aether pocket in the cavern layer): falling
  into it makes the player phase down through blocks.
- **We:** the bot drowned 4 times in the jungle (wt/drown4 investigated it). LiquidWalk/GameTileGrid know Shimmer as
  a liquid type.
- **Do:** (a) put a Gills Potion on the jungle-trip packing list (gear-plan C) and craft from Waterleaf (jungle/
  sand-rain herb) and Coral (beach). (b) Make the pathfinder/explore treat shimmer as a no-go cell (never enter, never
  dig into), and test it in a test-instance sky box with a shimmer pool. (c) get_state warns when the Shimmer buff is on.

## 25. Reforging at the Goblin Tinkerer [code] M (Hardmode payoff)

- **Players:** reforge every accessory to **Warding** (+4 defense; or Menacing +4% damage, Lucky +4% crit) and the main
  weapon to its best prefix (Unreal for bows, Rapid/Deadly). Five Warding accessories are +20 defense, more than an
  armour tier.
  ([Guide:Wall of Flesh strategies](https://terraria.wiki.gg/wiki/Guide:Wall_of_Flesh_strategies))
- **We:** the Tinkerer is planned for Rocket Boots and the Workshop only. There is no reforge tool.
- **Do:** after the Goblin Army: `reforge {item, until_prefix: ["Warding"], max_cost}`, the vanilla reforge UI path,
  repeated until the prefix or the budget is reached, with the result after each roll. It needs coins (item 2) and
  becomes valuable from Hardmode on (Twins, Plantera benchmarks would then run with +20 defense).

## Smaller notes

- **Star Cannon**: Minishark + 20 Meteorite Bars + 5 Fallen Stars. The wiki says it "can kill the Wall in seconds",
  but it fires Fallen Stars (star-night.sh collects ~dozens a night, a kill took ~600 in the Destroyer test). Only with
  a big star stock. Meteorite Bars also come from Shadow Chests (item 3).
- **Phoenix Blaster** (Handgun from a Locked Gold Chest + 10 Hellstone Bars) with Meteor Shot is the wiki's precise
  WoF gun. Our Musket has no balls: buy Musket Balls (Arms Dealer, needs coins) or use the bow.
- **Bezoar** (Hornets in the jungle) blocks Poison: Queen Bee's stingers poison.
- **Goblin Army in Classic** doesn't time out (already in hardmode-plan). The wiki doesn't contradict our "fight in
  town" plan. With the Nurse (item 9) it gets cheaper.
- **Witch Doctor** moves in after Queen Bee: he sells Imbuing Station flasks (melee only) and, in Hardmode, jungle
  items. He also counts as one of the jungle pylon's two NPCs (item 15).
- **Tool description typos** in `attack`'s boss text (mcp-server/src/tools.ts:475): "chkeck_biomep", "Jjungle Ggrass
  Seearounds" should be "check_biome" and "Jungle Grass Seeds around". It is the LLM-facing text, so worth fixing
  (S, code).

## Already matching the guides

These need no change: WoF bridge of blocks with Calming, kill_minions and the eyes first; Life Crystals first; Queen
Bee only in the Underground Jungle with piercing arrows; Destroyer first among the mechanical bosses with piercing
arrows; Fairy Wings from Pixie Dust; Plantera in a wide room; Golem from a raised platform; the Piggy Bank-aware `buy`;
Spelunker/Dangersense/Hunter as part of fair vision (Visibility.cs).
