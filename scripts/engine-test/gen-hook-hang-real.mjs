// Generates the 165-hook-hang-real-* scenarios: the cave at the Underworld roof of instance 0 where move_to looped on
// "HookHang ... the throw from this hang wouldn't hold" (hanging at (4001,2147) in the 2-wide shaft x4000-4001), rebuilt
// in a test world from mod/Core.Tests/Fixtures/RealTerrain/hook_hang_real.txt (real fair-vision tiles; unknown '?' as
// stone; PAD rows of open air above the fixture's top row). Scenario (0,0) = fixture (3980,2125-PAD).
// Usage: node scripts/engine-test/gen-hook-hang-real.mjs      (rewrites the 165-hook-hang-real-* scenario files)
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const FIX = path.join(HERE, "../../mod/Core.Tests/Fixtures/RealTerrain/hook_hang_real.txt");
const PAD = 6;
const fix = fs.readFileSync(FIX, "utf8").split("\n").filter((l) => l.length && !l.startsWith("# "));
const rows = [...Array(PAD).fill(".".repeat(fix[0].length)), ...fix];
const W = rows[0].length, H = rows.length, OX = 3980, OY = 2125 - PAD;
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
  // The real kit at the time (instance 0, Hardmode): Orichalcum Pickaxe, Hermes Boots, Grappling Hook, a few platforms.
  items: [{ name: "Orichalcum Pickaxe" }, { name: "Torch", count: 99 }, { name: "Wood Platform", count: 20 }, { name: "Rope", count: 100 }],
  wear: ["Hermes Boots"],
  life_max: 400, life: 400, clear_buffs: true, god: false, hook: "Grappling Hook",
});

const trips = [
  { file: "165-hook-hang-real-shaft", name: "real Underworld-roof cave: move_to from (4003,2150) under the 2-wide shaft x4000-4001 up to (3985,2127), Grappling Hook", start: P(4003, 2150), goal: P(3985, 2127) },
  { file: "165-hook-hang-real-room", name: "real Underworld-roof cave: move_to from (4030,2136) in the room down and up the 2-wide shaft to (3985,2127), Grappling Hook", start: P(4030, 2136), goal: P(3985, 2127) },
  { file: "165-hook-hang-real-start", name: "real Underworld-roof cave: move_to from the real start (4048,2150) to (3985,2127) above the shaft, Grappling Hook", start: P(4048, 2150), goal: P(3985, 2127) },
  { file: "165-hook-hang-real-dark-shaft", name: "real Underworld-roof cave, unlit, only the goal seen before: move_to from (4003,2150) up the 2-wide shaft to (3985,2127), Grappling Hook", start: P(4003, 2150), goal: P(3985, 2127), dark: true },
  { file: "165-hook-hang-real-dark-room", name: "real Underworld-roof cave, unlit, only the goal seen before: move_to from (4030,2136) down and up the 2-wide shaft to (3985,2127), Grappling Hook", start: P(4030, 2136), goal: P(3985, 2127), dark: true },
  { file: "165-hook-hang-real-dark-start", name: "real Underworld-roof cave, unlit, only the goal seen before: move_to from the real start (4048,2150) to (3985,2127), Grappling Hook", start: P(4048, 2150), goal: P(3985, 2127), dark: true },
  { file: "165-hook-hang-real-nohook", name: "real Underworld-roof cave: move_to {allow_hook:false} from (4003,2150) up the 2-wide shaft to (3985,2127)", start: P(4003, 2150), goal: P(3985, 2127), nohook: true },
];
const why = "instance 0: move_to from (4048,2150) looped 'HookHang ... the throw from this hang wouldn't hold' hanging at (4001,2147); with allow_hook:false 'unreachable: no progress'";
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
