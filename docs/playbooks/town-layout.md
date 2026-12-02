# Town layout — one large house instead of huts everywhere (style guide)

A style guide, not a rule the game needs: build the town as **one large building with many rooms** (an apartment
block) instead of scattering single huts across the surface. It looks like a real base, keeps NPCs, stations and
chests in one place, is easier to defend (invasions, mechanical bosses at night) and leaves the land around it free.

## The shape
- **One block of rooms on a grid:** rooms side by side and stacked in floors, sharing walls, floors and ceilings.
  A good unit: rooms 10 wide × 6 tall outer (the vanilla minimum of 60 tiles, frame included — `build_house`'s default
  size), so a 3-wide × 3-high block holds 9 NPCs in a 28 × 16 footprint.
- **One material for the whole frame** (Stone Brick, Gray Brick, a wood type — not a patchwork of dirt, stone and wood),
  one background wall type inside, one roof line on top (a sloped or stepped roof of a contrasting block looks finished).
- **Floors between storeys are solid blocks** inside each room; vertical travel goes through **one central stair/shaft**:
  a 2–3-wide column with platforms every 4–5 rows (or a rope), with each room's door opening onto it. No ladders hanging
  outside.
- **Doors face the shaft or the street**, never straight into a neighbouring room's door (`build_house` keeps 2 free
  columns before a neighbour's door — leave that gap as the corridor).
- **Ground floor = the public floor:** crafting stations in one hall (anvils, forges, Bottle/Alchemy Table, Loom,
  Sawmill), chests in a row along one wall, the spawn bed in its own room. NPC rooms above.
- **Lighting and windows:** one light per room (a torch or a matching lamp), glass windows in the outer walls for looks.

## Each room must still be a valid house (vanilla 1.4.4)
- Closed frame of solid blocks with background walls (no gaps; platforms count only as entry, not as wall),
  at least 60 tiles in total, at most 750.
- An entry: a door (or platform/trapdoor) in the frame.
- A light source, a "flat surface" (table, work bench…) and a "comfort" item (chair, bed…).
- Not in an evil biome (Corruption/Crimson spread kills housing — keep the town away from it or block it).
- `check_housing` after each room: it says which rooms are valid and who can move in.

## Building it with the tools
1. Pick a flat stretch outside the spawn protection (20 tiles around the spawn points; `place`/`mine` refuse inside it)
   and away from existing streets.
2. Lay the ground floor row first: `build_platforms {x1, x2, y, item: "Stone Brick"}` (or blocks) for the full width.
3. Rooms one by one with `build_house {x, y, door}`, left to right on each storey, the next storey's floor on the row
   above the previous ceiling (`build_house` reuses blocks already there, so shared walls cost nothing extra).
4. The central shaft: mine a 2–3-wide column through the storeys' floors and put platforms every 4–5 rows
   (`build_platforms` per row) — keep it inside the building's outline.
5. Roof and windows last (`place`), then `check_housing`.

## Who lives together (NPC happiness, 1.4.4)
Happiness changes shop prices (and only that, plus pylon sales). The rules (terraria.wiki.gg, NPCs → Happiness and each
NPC's "Living preferences"):
- **Crowding:** each NPC beyond 3 others within 25 tiles of its home raises its prices (×1.05 each); at most 2 others
  within 25 tiles (and ≤3 within 25–120) gives a solitude bonus (×0.95).
- **Neighbours within 25 tiles** and **its biome** count too: Loved ×0.88, Liked ×0.94, Disliked ×1.06, Hated ×1.12
  (multiplied together, capped).
So keep the one-building style, but build it as **wings of at most 4 NPCs, each wing ~25+ tiles from the next**
(joined by a corridor or bridge), and put friends together:

| Wing | NPCs | Why |
|---|---|---|
| A (forest) | Guide, Merchant, Clothier, Zoologist | Guide likes Clothier and Zoologist; Guide, Merchant and Zoologist like the Forest; no hates among them |
| B | Nurse, Arms Dealer, Dye Trader (+ Stylist later) | Nurse and Arms Dealer love each other; Dye Trader likes the Arms Dealer; Stylist loves the Dye Trader |
| C | Dryad, Painter, Demolitionist (+ Witch Doctor later) | Painter loves the Dryad; the Witch Doctor likes the Dryad; nobody here hates another |
| D (later) | Goblin Tinkerer, Mechanic, Wizard, Party Girl | Goblin and Mechanic love each other; Party Girl loves the Wizard |

Keep apart (hates): Guide–Painter, Merchant–Angler, Nurse–Zoologist, Arms Dealer–Demolitionist,
Zoologist–Arms Dealer, Clothier–Mechanic, Goblin Tinkerer–Stylist, Wizard–Cyborg, Witch Doctor–Truffle.
Biomes: this town is Forest (good for wing A); the Arms Dealer and Dye Trader like the Desert (east of town), the
Dryad and Painter like the Jungle — a wing nearer those helps but is optional. The Truffle needs a Glowing Mushroom
biome house of its own. The Guide's own happiness has no effect.
