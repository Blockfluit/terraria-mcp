// Generates the 168-jungle-lake-real-* scenarios: the jungle lake of instance 0 where the bot (no Flippers) swam at
// about (6000,1265) with its breath at 181-200 of 200 while the surfacing reflex paused every task (move_to,
// explore_caves, place, use_item Magic Mirror) for minutes, its walk out "unreachable: no progress". Rebuilt from
// mod/Core.Tests/Fixtures/RealTerrain/jungle_lake_real.txt (real fair-vision tiles; unknown '?' as stone, thorns '^' left
// out). Scenario (0,0) = fixture (5975,1245).
// Usage: node scripts/engine-test/gen-jungle-lake-real.mjs      (rewrites the 168-jungle-lake-real-* scenario files)
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const FIX = path.join(HERE, "../../mod/Core.Tests/Fixtures/RealTerrain/jungle_lake_real.txt");
const rows = fs.readFileSync(FIX, "utf8").split("\n").filter((l) => l.length && !l.startsWith("# "));
const W = rows[0].length, H = rows.length, OX = 5975, OY = 1245;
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
      case ".": return null; // cleared already
      case "=": return { tile: "Platforms" };
      case "~": case ",": return { liquid: "water" };
      case "/": case "\\": case "_": case "r": case "q": return { tile: "Stone", shape: c };
      default: return null;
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

const KIT = [{ name: "Nightmare Pickaxe" }, { name: "Torch", count: 99 }, { name: "Wood Platform", count: 50 },
  { name: "Stone Block", count: 300 }, { name: "Healing Potion", count: 3 }, { name: "Rope", count: 100 }];
const setup = (start, items) => ({
  clear_hostiles: true, clear_items: true, no_spawns: true, forget_map: true, time: "midnight",
  reveal_map: { x1: -1, y1: -1, x2: W, y2: H },
  x: start.x, y: start.y, clear_inventory: true, items,
  life_max: 400, life: 400, clear_buffs: true, god: false,
});

const BODY = P(6000, 1265);
const why = "instance 0: the bot (no Flippers) swam in a jungle lake at about (6000,1265), breath 181-200 of 200; the surfacing reflex paused every task (move_to, explore_caves, place, use_item Magic Mirror) for minutes, its walk out to (5993,1265) 'unreachable: no progress' (476 s of surfacing in 10 min)";
const LEDGE = P(5988, 1252);
const MIRROR = [...KIT, { name: "Magic Mirror" }];
const cases = [
  { file: "168-jungle-lake-real-move-ledge", name: "jungle lake (6000,1265), no Flippers: move_to the ledge (5988,1252), full kit",
    items: KIT, steps: [{ method: "move_to", params: { ...LEDGE, tolerance: 1 }, timeout_s: 120 }], near: LEDGE },
  { file: "168-jungle-lake-real-move-ledge-bare", name: "jungle lake (6000,1265), no Flippers: move_to the ledge (5988,1252), no pickaxe, no blocks",
    items: [{ name: "Torch", count: 20 }], steps: [{ method: "move_to", params: { ...LEDGE, tolerance: 1 }, timeout_s: 120 }], task: "failed" }, // ends with the breath reason (was: paused for good)
  { file: "168-jungle-lake-real-mirror", name: "jungle lake (6000,1265), no Flippers: use_item Magic Mirror is never paused by surfacing",
    items: MIRROR, steps: [{ method: "use_item", params: { item: "Magic Mirror" }, timeout_s: 20 }] },
  { file: "168-jungle-lake-real-mirror-while-surfacing", name: "jungle lake (6000,1265), no Flippers: use_item Magic Mirror after 5 s in the water (surfacing running) is not paused",
    items: MIRROR, steps: [{ method: "wait", params: { seconds: 5 }, timeout_s: 15 }, { method: "use_item", params: { item: "Magic Mirror" }, timeout_s: 10 }] },
];
const terr = terrain();
for (const c of cases) {
  const expect = { alive: true, recent_excludes: "searched 1 nodes" };
  if (c.task !== "any") expect.task = c.task ?? "succeeded";
  // Walks end standing in air; a short mine/dig may end while the breath is still refilling (3 per tick).
  if (c.near) Object.assign(expect, { near: { x: c.near.x, y: c.near.y, tol: 2 }, breath_full: true });
  const sc = {
    name: c.name, why, anchor: { dx: 1500, y: 300 }, terrain: terr,
    setup: c.dark ? { ...setup(BODY, c.items), reveal_map: undefined } : setup(BODY, c.items), settle_s: 2, print_result: true, print_metrics: true,
    steps: c.steps, expect,
  };
  fs.writeFileSync(path.join(HERE, "scenarios", c.file + ".json"), JSON.stringify(sc) + "\n");
  console.log(`${c.file}.json: ${terr.length} terrain entries`);
}
