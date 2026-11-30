// Generates the 129-ropeshaft-real-* scenarios: the old segmented shafts of instance 0 at x4110.. y1400.. rebuilt in a
// test world from mod/Core.Tests/Fixtures/RealTerrain/rope_shaft_real.txt (rows 1400-1520 real fair-vision tiles with
// inferred ropes, the rest reconstructed; see the fixture's header). Scenario (0,0) = fixture (4110,1400).
// Usage: node scripts/engine-test/gen-rope-shaft-real.mjs      (rewrites the 129-ropeshaft-real-* scenario files)
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const FIX = path.join(HERE, "../../mod/Core.Tests/Fixtures/RealTerrain/rope_shaft_real.txt");
const rows = fs.readFileSync(FIX, "utf8").split("\n").filter((l) => l.length && !l.startsWith("# "));
const W = rows[0].length, H = rows.length, OX = 4110, OY = 1400;
const P = (x, y) => ({ x: x - OX, y: y - OY });

/** place_tiles entries: everything cleared (cheap), a thin obsidian shell, stone walls, then every tile set once: each
 * row's runs of stone and of the other glyphs (a solid fill that is then cleared again took 20-60 s per run). */
function terrain() {
  const t = [
    { x1: -3, y1: -3, x2: W + 2, y2: H + 2, clear: true },
    { x1: -3, y1: -3, x2: W + 2, y2: -2, tile: "Obsidian" },
    { x1: -3, y1: H + 1, x2: W + 2, y2: H + 2, tile: "Obsidian" },
    { x1: -3, y1: -1, x2: -2, y2: H, tile: "Obsidian" },
    { x1: W + 1, y1: -1, x2: W + 2, y2: H, tile: "Obsidian" },
    { x1: -1, y1: -1, x2: W, y2: -1, tile: "Stone" },
    { x1: -1, y1: H, x2: W, y2: H, tile: "Stone" },
    { x1: -1, y1: 0, x2: -1, y2: H - 1, tile: "Stone" },
    { x1: W, y1: 0, x2: W, y2: H - 1, tile: "Stone" },
    { x1: -1, y1: -1, x2: W, y2: H, wall: "Stone" },
  ];
  const kind = (c) => {
    switch (c) {
      case "#": case "?": case "P": return { tile: "Stone" };
      case ".": case ",": return null; // cleared already
      case "=": return { tile: "Platforms" };
      case "!": return { tile: "Rope" };
      case "*": return { tile: "Cobweb" };
      case "~": return { liquid: "water" };
      case "X": return { tile: "Obsidian" };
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

const setup = (start) => ({
  clear_hostiles: true, clear_items: true, no_spawns: true, forget_map: true, time: "noon",
  // Known from earlier trips (the real bot had ridden these shafts): the whole area is on the map.
  reveal_map: { x1: -1, y1: -1, x2: W, y2: H },
  x: start.x, y: start.y, clear_inventory: true,
  // The real kit (play journal): Nightmare Pickaxe, ~739 Rope, ~76 platforms, stone, torches.
  items: [{ name: "Nightmare Pickaxe" }, { name: "Torch", count: 99 }, { name: "Rope", count: 300 }, { name: "Wood Platform", count: 76 },
    { name: "Stone Block", count: 500 }],
  life_max: 400, life: 400, clear_buffs: true, god: false,
});

const TOP = P(4141, 1418), BOTTOM = P(4133, 2176);
const trips = [
  { file: "129-ropeshaft-real-top-down-up", name: "real segmented rope shafts: from the shaft top (4141,1418) down to (4133,2176) and back up", start: TOP, legs: [BOTTOM, TOP] },
  { file: "129-ropeshaft-real-waypoint-down", name: "real segmented rope shafts: from the rope shaft waypoint (4138,1577) down to (4133,2176)", start: P(4138, 1577), legs: [BOTTOM] },
  { file: "129-ropeshaft-real-stack-down", name: "real segmented rope shafts: from the platform stack (4135,1508) down to (4133,2176)", start: P(4135, 1508), legs: [BOTTOM] },
  { file: "129-ropeshaft-real-bottom-up", name: "real segmented rope shafts: from (4133,2176) up to the shaft top (4141,1418)", start: BOTTOM, legs: [TOP] },
];
const why = "instance 0 (old shafts x4134-4144, y1418-2176): 'couldn't grab the rope in column 4142' from (4141,1418) five times; the rope shaft ride column 4137 -> (4136,1668) re-chosen 9 times in 11 minutes; 125-179 full stops (DropThrough 84-106) on a platform stack; a 3-row rope gap at row 1697 stalled the descent";
const terr = terrain();
for (const tr of trips) {
  const last = tr.legs[tr.legs.length - 1];
  const sc = {
    name: tr.name, why,
    anchor: { dx: 1500, y: 300 },
    terrain: terr,
    setup: setup(tr.start),
    settle_s: 1, print_result: true, print_metrics: true,
    steps: tr.legs.map((g, i) => ({ method: "move_to", params: { x: g.x, y: g.y, tolerance: 1 }, timeout_s: 600, ...(i < tr.legs.length - 1 ? { stop_unless_succeeded: true } : {}) })),
    // 0 fall damage (life stays full), no failed walk, and no stop on every row of the platform stack (instance 0
    // counted 125-179 full stops mid-path there).
    expect: { task: "succeeded", alive: true, life_min: 400, near: { x: last.x, y: last.y, tol: 2 }, metrics: { "move_to.stops": "<=8" } },
  };
  fs.writeFileSync(path.join(HERE, "scenarios", tr.file + ".json"), JSON.stringify(sc) + "\n");
  console.log(`${tr.file}.json: ${terr.length} terrain entries`);
}
