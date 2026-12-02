// Generates 205-jungle-falljump-real.json: the Underground Jungle caves near Plantera's Bulb of instance 0 rebuilt in a
// test world from mod/Core.Tests/Fixtures/RealTerrain/jungle_falljump.txt (real fair-vision tiles; '?' as mud), walked
// leg after leg with the real kit (Harpy Wings, Hermes Boots, Cloud in a Bottle). Scenario (0,0) = fixture (5990,995).
// Instance 0 there: "move_to: 41 full stops mid-path (38.7 per minute of walking; mostly Fall→Jump 18, Fall 12)".
// Usage: node scripts/engine-test/gen-jungle-falljump.mjs
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const FIX = path.join(HERE, "../../mod/Core.Tests/Fixtures/RealTerrain/jungle_falljump.txt");
const rows = fs.readFileSync(FIX, "utf8").split("\n").filter((l) => l.length && !l.startsWith("# "));
const W = Math.max(...rows.map((r) => r.length)), H = rows.length, OX = 5990, OY = 995;
const P = (x, y) => ({ x: x - OX, y: y - OY });

function terrain() {
  const t = [
    { x1: -3, y1: -3, x2: W + 2, y2: H + 2, clear: true },
    { x1: -3, y1: -3, x2: W + 2, y2: -2, tile: "Obsidian" },
    { x1: -3, y1: H + 1, x2: W + 2, y2: H + 2, tile: "Obsidian" },
    { x1: -3, y1: -1, x2: -2, y2: H, tile: "Obsidian" },
    { x1: W + 1, y1: -1, x2: W + 2, y2: H, tile: "Obsidian" },
    { x1: -1, y1: -1, x2: W, y2: -1, tile: "Mud" },
    { x1: -1, y1: H, x2: W, y2: H, tile: "Mud" },
    { x1: -1, y1: 0, x2: -1, y2: H - 1, tile: "Mud" },
    { x1: W, y1: 0, x2: W, y2: H - 1, tile: "Mud" },
    { x1: -1, y1: -1, x2: W, y2: H, wall: "MudUnsafe" },
  ];
  const kind = (c) => {
    switch (c) {
      case "#": case "?": case "P": return { tile: "Mud" };
      case "=": return { tile: "Platforms" };
      case "*": return { tile: "Cobweb" };
      case "~": return { liquid: "water" };
      case "^": return { tile: "JungleThorns" };
      case "X": return { tile: "Obsidian" };
      case "/": case "\\": case "_": case "r": case "q": return { tile: "Mud", shape: c };
      default: return null; // '.', ',': cleared already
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

// Legs between far apart stands across the caves (the sim's JungleFallJumpTests walks the same capture).
const legs = [P(6059, 1023), P(5993, 1010), P(6024, 1039), P(6064, 1033), P(6018, 1038), P(6049, 1020), P(5995, 1016), P(6062, 1029)];
const sc = {
  name: "real jungle caves (Plantera's Bulb area): 7 move_to legs with the real kit, full stops per minute of walking",
  why: "instance 0: 'move_to: 41 full stops mid-path (38.7 per minute of walking; mostly Fall→Jump 18, Fall 12)' in these caves",
  anchor: { dx: 1500, y: 300 },
  terrain: terrain(),
  setup: {
    clear_hostiles: true, clear_items: true, no_spawns: true, forget_map: true, time: "noon",
    reveal_map: { x1: -1, y1: -1, x2: W, y2: H },
    x: legs[0].x, y: legs[0].y, clear_inventory: true, hardmode: true,
    wear: ["Titanium Helmet", "Titanium Breastplate", "Titanium Leggings", "Harpy Wings", "Hermes Boots", "Cloud in a Bottle", "Star Cloak", "Cross Necklace"],
    items: [{ name: "Pickaxe Axe" }, { name: "Torch", count: 99 }, { name: "Rope", count: 300 }, { name: "Wood Platform", count: 60 },
      { name: "Mud Block", count: 200 }],
    life_max: 420, life: 420, clear_buffs: true, god: true, hook: "Dual Hook",
  },
  settle_s: 1, print_metrics: true, print_result: true,
  steps: legs.slice(1).map((g) => ({ method: "move_to", params: { x: g.x, y: g.y, tolerance: 1 }, timeout_s: 90 })),
  expect: { alive: true },
};
fs.writeFileSync(path.join(HERE, "scenarios", "205-jungle-falljump-real.json"), JSON.stringify(sc) + "\n");
console.log(`205-jungle-falljump-real.json: ${sc.terrain.length} terrain entries`);
