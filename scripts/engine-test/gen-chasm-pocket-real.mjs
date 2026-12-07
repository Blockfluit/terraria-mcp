// Generates the 306-chasm-pocket-real-* scenarios: the flooded pocket of instance 0 (2026-12-07) where the bot sat at
// (5658,732) under one rock tile (5658,729), the pool beside and above it, the only water way up a 1-wide slot; rebuilt
// in a test world from mod/Core.Tests/Fixtures/RealTerrain/chasm_5658_real.txt (real fair-vision tiles; unknown '?' as
// stone, a stone shell around it). Scenario (0,0) = fixture (5630,710).
// Seen in play: breath 0, every walk out failed "unreachable: searched 1 nodes" (~10 times), the dig-up fallback refused
// the rock (water beside/above it); a Recall Potion at 59/500 life saved the bot.
// Usage: node scripts/engine-test/gen-chasm-pocket-real.mjs      (rewrites the 306-chasm-pocket-real-* scenario files)
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const FIX = path.join(HERE, "../../mod/Core.Tests/Fixtures/RealTerrain/chasm_5658_real.txt");
const rows = fs.readFileSync(FIX, "utf8").split("\n").filter((l) => l.length && !l.startsWith("# "));
const W = rows[0].length, H = rows.length, OX = 5630, OY = 710;
const P = (x, y) => ({ x: x - OX, y: y - OY });

/** place_tiles entries: everything cleared, a thin obsidian shell, stone walls, then each row's runs of one glyph. */
function terrain() {
  const t = [
    { x1: -3, y1: -3, x2: W + 2, y2: H + 2, clear: true },
    { x1: -3, y1: -3, x2: W + 2, y2: -2, tile: "Obsidian" },
    { x1: -3, y1: H + 1, x2: W + 2, y2: H + 2, tile: "Obsidian" },
    { x1: -3, y1: -1, x2: -2, y2: H, tile: "Obsidian" },
    { x1: W + 1, y1: -1, x2: W + 2, y2: H, tile: "Obsidian" },
    { x1: -1, y1: H, x2: W, y2: H, tile: "Stone" },
    { x1: -1, y1: 0, x2: -1, y2: H - 1, tile: "Stone" },
    { x1: W, y1: 0, x2: W, y2: H - 1, tile: "Stone" },
    { x1: -1, y1: -1, x2: W, y2: H, wall: "Stone" },
  ];
  const kind = (c) => {
    switch (c) {
      case "#": case "?": case "P": return { tile: "Stone" };
      case "~": return { liquid: "water" };
      default: return null; // air: cleared already
    }
  };
  for (let y = 0; y < H; y++) {
    let x = 0;
    while (x < W) {
      const c = rows[y][x];
      const k = kind(c);
      if (!k) { x++; continue; }
      let x2 = x;
      while (x2 + 1 < W && rows[y][x2 + 1] === c) x2++;
      t.push({ x1: x, y1: y, x2, y2: y, ...k });
      x = x2 + 1;
    }
  }
  return t;
}

// The real kit (Beetle armour, Harpy Wings, Picksaw, 500 life), no Recall Potion: the reflexes alone must get out.
const KIT = [{ name: "Picksaw" }, { name: "Dirt Block", count: 200 }, { name: "Torch", count: 50 }];
const PLATFORMS = { name: "Ebonwood Platform", count: 50 };
const WEAR = ["Beetle Helmet", "Beetle Shell", "Beetle Leggings", "Harpy Wings"];
const setup = (start, items = KIT) => ({
  clear_hostiles: true, clear_items: true, no_spawns: true, forget_map: true, time: "midnight", hardmode: true,
  reveal_map: { x1: -1, y1: -1, x2: W, y2: H },
  x: start.x, y: start.y, clear_inventory: true, wear: WEAR, items,
  life_max: 500, life: 500, clear_buffs: true, god: false,
});

const BODY = P(5658, 732), GOAL = P(5660, 751);
const why = "instance 0 (2026-12-07): move_to (5660,751) left the bot in a flooded pocket at (5658,732) under one rock tile, the pool beside and above it; breath 0, surface_escape failed 'unreachable: searched 1 nodes' ~10 times, the dig-up fallback refused the rock (water beside/above), a Recall Potion at 59/500 life saved it";
const cases = [
  { file: "306-chasm-pocket-real-idle", name: "flooded chasm pocket (5658,732), idle: the surfacing reflex digs the rock over the head and gets out",
    steps: [{ method: "wait", params: { seconds: 40 }, timeout_s: 60 }], expect: { breath_full: true } },
  // The pool's chamber has no dry floor: with platforms the walk builds out over the water and digs west to the shaft.
  { file: "306-chasm-pocket-real-move-to", name: "flooded chasm pocket (5658,732): move_to the cave floor (5660,751) with platforms gets out and arrives",
    items: [...KIT, PLATFORMS], steps: [{ method: "move_to", params: { ...GOAL }, timeout_s: 150 }], expect: { task: "succeeded", near: { ...GOAL, tol: 2 } } },
  // Blocks only (no block on a water surface unless seal_liquid): the walk may fail, but the reflexes keep the player alive.
  { file: "306-chasm-pocket-real-move-to-blocks", name: "flooded chasm pocket (5658,732): move_to the cave floor (5660,751) with blocks only never drowns",
    steps: [{ method: "move_to", params: { ...GOAL }, timeout_s: 150 }], expect: { breath_full: true } },
];
const terr = terrain();
for (const c of cases) {
  const sc = {
    name: c.name, why, anchor: { dx: 1500, y: 300 }, terrain: terr, setup: setup(BODY, c.items), settle_s: 2, print_result: true,
    print_metrics: true, steps: c.steps, expect: { alive: true, life_min: 400, ...c.expect },
  };
  fs.writeFileSync(path.join(HERE, "scenarios", c.file + ".json"), JSON.stringify(sc) + "\n");
  console.log(`${c.file}.json: ${terr.length} terrain entries`);
}
