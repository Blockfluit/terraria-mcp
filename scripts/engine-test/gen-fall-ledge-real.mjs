// Generates the 141-fall-ledge-real-* scenarios: the cave ledge beside the roped shaft x4142-4143 of instance 0 rebuilt
// in a test world from mod/Core.Tests/Fixtures/RealTerrain/fall_ledge_real.txt (real fair-vision tiles, real ropes; a
// stone floor under row 1480 stands in for the unseen cave floor). Scenario (0,0) = fixture (4100,1420).
// Usage: node scripts/engine-test/gen-fall-ledge-real.mjs      (rewrites the 141-fall-ledge-real-* scenario files)
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const FIX = path.join(HERE, "../../mod/Core.Tests/Fixtures/RealTerrain/fall_ledge_real.txt");
const rows = fs.readFileSync(FIX, "utf8").split("\n").filter((l) => l.length && !l.startsWith("# "));
const W = rows[0].length, H = rows.length, OX = 4100, OY = 1420;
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
      case "(": return { tile: "Obsidian", shape: "\\" };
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
  // The real kit (play journal): Nightmare Pickaxe, ~739 Rope, a few platforms, stone, torches, Grappling Hook.
  items: [{ name: "Nightmare Pickaxe" }, { name: "Torch", count: 99 }, { name: "Rope", count: 300 }, { name: "Wood Platform", count: 2 },
    { name: "Stone Block", count: 500 }],
  life_max: 400, life: 400, clear_buffs: true, god: false, hook: "Grappling Hook",
});

const LEDGE = P(4143, 1449);
const trips = [
  { file: "141-fall-ledge-real-down", name: "real cave ledge beside a roped shaft: move_to from the ledge (4143,1449) down the shaft to (4143,1480), Grappling Hook equipped", start: LEDGE, goal: P(4143, 1480) },
  { file: "141-fall-ledge-real-cave", name: "real cave ledge beside a roped shaft: move_to from the ledge (4143,1449) down into the cave to (4134,1472), Grappling Hook equipped", start: LEDGE, goal: P(4134, 1472) },
  { file: "141-fall-ledge-real-right", name: "real cave ledge beside a roped shaft: move_to from (4146,1448) on the ledge down to (4150,1480), Grappling Hook equipped", start: P(4146, 1448), goal: P(4150, 1480) },
];
const why = "instance 0 (player session 15): descent town -> (4133,2176) took ~9 move_to calls; the grapple reflex ('grappling the bridge while falling off it') pulled the body back up each time move_to took the long drop at the cave ledge (4143,1449), and the walk retried the same drop";
const terr = terrain();
for (const tr of trips) {
  const sc = {
    name: tr.name, why,
    anchor: { dx: 1500, y: 300 },
    terrain: terr,
    setup: setup(tr.start),
    settle_s: 1, print_result: true, print_metrics: true,
    steps: [{ method: "move_to", params: { x: tr.goal.x, y: tr.goal.y, tolerance: 1 }, timeout_s: 180 }],
    // One call, no fall damage, and no fall rescue taking the controls from the walk.
    expect: { task: "succeeded", alive: true, life_min: 400, near: { x: tr.goal.x, y: tr.goal.y, tol: 2 }, recent_excludes: "reflex: grappling" },
  };
  fs.writeFileSync(path.join(HERE, "scenarios", tr.file + ".json"), JSON.stringify(sc) + "\n");
  console.log(`${tr.file}.json: ${terr.length} terrain entries`);
}
