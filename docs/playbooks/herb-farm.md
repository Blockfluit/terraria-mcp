# Herb farm (Daybloom and other potion herbs)

Wild herbs run out (only 5 Daybloom were found between x3200 and x4250), but every potion plan needs them: the
Destroyer plan alone needs about 5 Daybloom per fight (Ironskin, Regeneration, Archery). Grow them instead. Facts are
from terraria.wiki.gg (Daybloom, Herbs, Planter Boxes, Clay Pot), kept to what holds in the game this bot runs:
tModLoader is built on Terraria 1.4.4.9, so changes the wiki lists for 1.4.5+ don't apply.

## Facts that matter
- **Seeds come from blooming herbs:** harvesting a *blooming* Daybloom gives 1 Daybloom + 1–3 Daybloom Seeds; a mature
  but not blooming one gives only the herb; a sprout gives nothing. So harvest only when it blooms, and you get more
  seeds back than you planted.
- **Daybloom blooms by day** (4:30 AM–7:29 PM) and grows faster by day. Other herbs: Moonglow at night (jungle grass),
  Blinkroot at random (dirt/mud), Waterleaf in rain (sand), Fireblossom 3:45–7:30 PM (ash), Deathweed on a Blood Moon or
  full moon at night (corrupt soil), Shiverthorn at random (snow/ice).
- **Planter Boxes:** the Dryad sells them (1 silver; selling them at any time is a 1.4.5 change, so in this game check
  her shop with `talk_to_npc` — craft them at a Sawmill otherwise, see list_recipes). Any herb seed grows in any Planter Box or Clay Pot
  (Clay Pot = 5 Clay Block at a Furnace); the box type is cosmetic. Boxes work anywhere, no grass or biome needed.
- **Harvesting from a box needs a pickaxe** (swinging a weapon doesn't cut potted herbs). Replant by hand after
  harvesting (`place` the seed again). Staff of Regrowth: 1–2 herbs + 1–5 seeds from a blooming herb (its auto-replant
  is a 1.4.5 change, not in this game).
- Growth is random (about 2% per tile update, doubled by day for Daybloom): plant early, harvest a game day later.

## The farm, step by step
1. Seeds: harvest any wild blooming Daybloom you pass by day (keeps 1–3 seeds); `find {category: "plant"}` shows
   visible herbs; `find {category: "plant", name: "blooming"}` only the blooming ones (cut only those). Start with whatever seeds you have.
2. Buy 10–20 Planter Boxes from the Dryad (`buy`).
3. Pick a spot in town outside the protected NPC houses (`mine` and `place` refuse protected tiles), lit, safe from
   flooding: a straight row on solid ground or a platform row.
4. Place the boxes in a row (`place {item: "Daybloom Planter Box", x, y}` per tile, or one `run_plan` of place steps).
5. Plant: `place {item: "Daybloom Seeds", x, y}` onto each box tile (the seed goes on top of the box).
6. Note the farm's row in the journal. Next game day: when they bloom (by day), `mine` each herb tile with the pickaxe,
   collect the herbs and seeds, then `place` a seed on each box again.
7. Repeat each game day while doing other things nearby. Ten boxes give about 10 Daybloom and 10–30 seeds a harvest.

Other herbs the same way (Moonglow for Night Owl/Spelunker, Blinkroot for Swiftness/Spelunker, Waterleaf for Gills/
Obsidian Skin, Fireblossom for Obsidian Skin/Inferno, Deathweed for Battle/Wrath, Shiverthorn for Warmth): mind each one's bloom condition before harvesting.
