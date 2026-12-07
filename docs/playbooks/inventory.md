# Inventory management

A full inventory has been the most common waste in real play: drops left lying (63–130 items per 10 minutes on long
trips), boss loot almost lost, tasks pausing on "inventory full", town chests full. Keep space on purpose instead of
trashing in a hurry.

## Targets
- **≥10 free slots when leaving town**, ≥5 at all times on a trip. Check `freeSlots` in `observe`.
- Coins never take a slot problem: they stack in the coin slots.

## The carry list (what stays in the pack on trips)
Weapon(s) + their ammo (ammo slots), pickaxe, Magic Mirror / Recall, healing potions, the trip's buff potions, rope,
torches, ~100–200 Stone Block or platforms, the item the trip is for (e.g. an empty slot block for ore). Everything else
lives in town.

## Standing auto-trash list (set it once per session)
`set_reflexes {trash_when_full: [...]}` with the junk that is never worth a slot: Dirt Block, Mud Block, Silt Block,
Slush Block, Ash Block, Sand Block (unless making glass), Sandstone Block, Hardened Sand Block, Ebonstone Block, Clay
Block, Gel (unless you craft torches), Vine, Rotten Chunk (unless a summon needs it), Copper/Tin/Lead/Iron ore
once you have better bars, banners, Tombstones, Wooden Arrow over 999.
Never list: ores and bars you still craft with (Iron/Lead: chests need 2 bars each), Cobweb (Dangersense), Solar Tablet Fragments (Solar Tablet), Hallowed/Soul items, potions, herbs and seeds, boss summons, Life
Fruit, the Guide Voodoo Doll. While a task runs, listed junk is trashed (largest stack first) whenever fewer than 5 slots are free, and digging tasks trash freshly dug junk that takes a new slot at 5 free or fewer and keep dug junk stacks to 250 (Cobweb 100: enough for Dangersense and Silk), so the pack stays at ≥5 free without trashing by hand.

## When the pack is full anyway
- The "inventory full, not picked up" note lists each item left with its **value and rarity, most valuable first**, and
  the cheapest stacks you carry. Drop the cheapest (`drop_item {item, trash: true}`) and `pick_up_items` the valuable.
- Never let boss loot, Souls, bars, Life Fruit or chest loot lie: make room first, then pick up.

## Town storage (one storage room)
- A row of chests in one room (see town-layout.md), one theme per chest: **ores/bars**, **blocks/building**,
  **potions/herbs/bottles**, **boss materials/souls**, **ammo/weapons**, **junk to sell**.
- Back in town: `chest_deposit` with `quick_stack: true` into each chest (fills existing stacks even when a chest is full;
  the reply says what didn't fit), then deposit the rest by theme.
- **A chest is full → make more chests** (Chest = Wood + Iron/Lead Bar at a Work Bench; check `list_recipes`) before the
  next trip; don't trash good items for lack of chests.
- **Sell** what you won't use (spare duplicate accessories, vanity, golden furniture, gems, Cutlasses, banners) to any NPC
  with `sell` — coins buy arrows and potions. Never sell crafting ingredients you brew or craft with (Lenses → Archery
  Potions, herbs, Gel, Cobweb, Mushrooms, Cactus) or a useful one-of accessory (Discount Card: cheaper shops for good).

## Before every trip
1. Deposit everything not on the carry list (quick stack first).
2. Sell the junk chest's contents now and then.
3. Re-check `trash_when_full`, then leave with ≥10 free slots.
