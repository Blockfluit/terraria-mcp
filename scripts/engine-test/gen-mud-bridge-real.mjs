// Generates 294-mud-bridge-real.json: the mud bridge at the jungle edge east of instance 0's town rebuilt in a test
// world from mod/Core.Tests/Fixtures/RealTerrain/mud_bridge_real.txt (real fair-vision tiles; 't' Jungle thorns, '?' as
// mud). Scenario (0,0) = fixture (5830,565). Instance 0 there, 3 sessions: move_to east "path changed at Jump (5861,577)
// (repeatedly)" (a winged jump under the thorns hopped instead of flying: MudBridgeTests).
// Usage: node scripts/engine-test/gen-mud-bridge-real.mjs
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const FIX = path.join(HERE, "../../mod/Core.Tests/Fixtures/RealTerrain/mud_bridge_real.txt");
const rows = fs.readFileSync(FIX, "utf8").split("\n").filter((l) => l.length && !l.startsWith("# "));
const W = Math.max(...rows.map((r) => r.length)), H = rows.length, OX = 5830, OY = 565;
const P = (x, y) => ({ x: x - OX, y: y - OY });

function terrain() {
  const t = [
    { x1: -3, y1: -3, x2: W + 2, y2: H + 2, clear: true },
    { x1: -3, y1: H + 1, x2: W + 2, y2: H + 2, tile: "Obsidian" },
    { x1: -3, y1: -3, x2: -2, y2: H, tile: "Obsidian" },
    { x1: W + 1, y1: -3, x2: W + 2, y2: H, tile: "Obsidian" },
    { x1: -1, y1: H, x2: W, y2: H, tile: "Mud" },
    { x1: -1, y1: 0, x2: -1, y2: H - 1, tile: "Mud" },
    { x1: W, y1: 0, x2: W, y2: H - 1, tile: "Mud" },
  ];
  const kind = (c) => {
    switch (c) {
      case "#": return { tile: "Mud" };
      case "=": return { tile: "Platforms" };
      case "t": return { tile: "JungleThorns" };
      default: return null;
    }
  };
  for (let y = 0; y < H; y++) {
    let x = 0;
    while (x < W) {
      const c = rows[y][x] ?? ".";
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

// West ground -> over the bridge and down to the slab; back onto the bridge; mid-bridge -> the slab.
const legs = [P(5833, 579), P(5885, 589), P(5845, 577), P(5888, 589)];
const sc = {
  name: "real mud bridge under jungle thorns (east of town): move_to across with the real kit",
  why: "instance 0, 3 sessions: move_to east failed 'path changed at Jump (5861,577) (repeatedly)' (also Jump (5879,589), (5873,584))",
  anchor: { dx: 1700, y: 300 },
  terrain: terrain(),
  setup: {
    clear_hostiles: true, clear_items: true, no_spawns: true, forget_map: true, time: "noon",
    reveal_map: { x1: -1, y1: -1, x2: W, y2: H },
    x: legs[0].x, y: legs[0].y, clear_inventory: true, hardmode: true,
    wear: ["Titanium Helmet", "Titanium Breastplate", "Titanium Leggings", "Harpy Wings", "Hermes Boots", "Cloud in a Bottle", "Cross Necklace"],
    items: [{ name: "Picksaw" }, { name: "Mud Block", count: 50 }],
    life_max: 500, life: 500, clear_buffs: true, god: false,
  },
  settle_s: 1, print_metrics: true, print_result: true,
  steps: legs.slice(1).map((g) => ({ method: "move_to", params: { x: g.x, y: g.y }, timeout_s: 60 })),
  expect: { alive: true, task: "succeeded", life_min: 500 },
};
fs.writeFileSync(path.join(HERE, "scenarios", "294-mud-bridge-real.json"), JSON.stringify(sc) + "\n");
console.log(`294-mud-bridge-real.json: ${sc.terrain.length} terrain entries`);
