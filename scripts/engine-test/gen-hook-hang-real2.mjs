// Generates the 166-hook-chimney-real-* scenarios: the Hardmode cavern of instance 0 where two move_to calls failed
// "path changed at HookHang (4404,1390) (repeatedly)" (19 hooks thrown from the floor slope at (4400,1399) up a 2-wide
// chimney), rebuilt from mod/Core.Tests/Fixtures/RealTerrain/hook_hang_real2.txt (real fair-vision tiles; '?' as
// stone, '*' cobweb, '~' water). Scenario (0,0) = fixture (4370,1360-PAD).
// Usage: node scripts/engine-test/gen-hook-hang-real2.mjs      (rewrites the 166-hook-chimney-real-* scenario files)
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const FIX = path.join(HERE, "../../mod/Core.Tests/Fixtures/RealTerrain/hook_hang_real2.txt");
const PAD = 0;
const fix = fs.readFileSync(FIX, "utf8").split("\n").filter((l) => l.length && !l.startsWith("# "));
const rows = [...Array(PAD).fill(".".repeat(fix[0].length)), ...fix];
const W = rows[0].length, H = rows.length, OX = 4370, OY = 1360 - PAD;
const P = (x, y) => ({ x: x - OX, y: y - OY });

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
      case "=": return { tile: "Platforms" };
      case "X": return { tile: "Obsidian" };
      case "*": return { tile: "Cobweb" };
      case "~": return { liquid: "water" };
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
  reveal_map: { x1: -1, y1: -1, x2: W, y2: H },
  x: start.x, y: start.y, clear_inventory: true,
  // The real kit at the time (instance 0, Hardmode): Orichalcum Pickaxe, Hermes Boots, Grappling Hook, 1 platform left.
  items: [{ name: "Orichalcum Pickaxe" }, { name: "Torch", count: 99 }, { name: "Wood Platform", count: 1 }, { name: "Rope", count: 100 }],
  wear: ["Hermes Boots"],
  life_max: 400, life: 400, clear_buffs: true, god: false, hook: "Grappling Hook",
});

const trips = [
  { file: "166-hook-chimney-real-slope", name: "real Hardmode cavern: move_to from the floor slope (4400,1399) up the 2-wide chimney to (4384,1366), Grappling Hook", start: P(4400, 1399), goal: P(4384, 1366) },
  { file: "166-hook-chimney-real-room", name: "real Hardmode cavern: move_to from (4390,1406) up the 2-wide chimney to (4384,1366), Grappling Hook", start: P(4390, 1406), goal: P(4384, 1366) },
];
const why = "instance 0: plan steps move_to (4384,1366) and (4330,1270) both failed 'path changed at HookHang (4404,1390) (repeatedly)', 19 hooks thrown";
const terr = terrain();
for (const tr of trips) {
  const params = { x: tr.goal.x, y: tr.goal.y, tolerance: 1 };
  if (tr.nohook) params.allow_hook = false;
  const sc = {
    name: tr.name, why,
    anchor: { dx: 1700, y: 300 },
    terrain: terr,
    // Dark: only the goal's surroundings are on the map (seen before), the rest is lit by the walk's own torches.
    setup: tr.dark ? { ...setup(tr.start), reveal_map: { x1: tr.goal.x - 4, y1: tr.goal.y - 3, x2: tr.goal.x + 4, y2: tr.goal.y + 1 } } : setup(tr.start),
    settle_s: 1, print_result: true, print_metrics: true,
    steps: [{ method: "move_to", params, timeout_s: 120 }],
    expect: { task: "succeeded", alive: true, near: { x: tr.goal.x, y: tr.goal.y, tol: 2 } },
  };
  fs.writeFileSync(path.join(HERE, "scenarios", tr.file + ".json"), JSON.stringify(sc) + "\n");
  console.log(`${tr.file}.json: ${terr.length} terrain entries`);
}
