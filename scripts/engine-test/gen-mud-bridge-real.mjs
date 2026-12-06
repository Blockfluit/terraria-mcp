// Generates the 294-*-real.json scenarios: thorny spots on the way east of instance 0's town rebuilt in a test world
// from mod/Core.Tests/Fixtures/RealTerrain/<fixture>.txt (real fair-vision tiles; 't' thorns). Scenario (0,0) =
// the fixture's origin. Instance 0 there: move_to "path changed at Jump (5861,577) (repeatedly)" on the mud bridge (a
// winged jump under the thorns hopped instead of flying), "Jump (5727,616)" beside a thorn over a mud pillar, "Jump
// (5085,549)" in a thorn field (MudBridgeTests).
// Usage: node scripts/engine-test/gen-mud-bridge-real.mjs
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));

function gen(file, fixture, name, why, dx, legsReal, thorn = "JungleThorns", lifeMin = 480) {
const text = fs.readFileSync(path.join(HERE, `../../mod/Core.Tests/Fixtures/RealTerrain/${fixture}.txt`), "utf8");
const [, OX, OY] = text.match(/x=(\d+) y=(\d+)/).map(Number);
const rows = text.split("\n").filter((l) => l.length && !l.startsWith("# "));
const W = Math.max(...rows.map((r) => r.length)), H = rows.length;
const P = ([x, y]) => ({ x: x - OX, y: y - OY });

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
      case "t": return { tile: thorn };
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

const legs = legsReal.map(P);
const sc = {
  name, why,
  anchor: { dx, y: 300 },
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
  expect: { alive: true, task: "succeeded", life_min: lifeMin },
};
fs.writeFileSync(path.join(HERE, "scenarios", file), JSON.stringify(sc) + "\n");
console.log(`${file}: ${sc.terrain.length} terrain entries`);
}

// West ground -> over the bridge and down to the slab; back onto the bridge; mid-bridge -> the slab.
gen("294-mud-bridge-real.json", "mud_bridge_real",
  "real mud bridge under jungle thorns (east of town): move_to across with the real kit",
  "instance 0, 3 sessions: move_to east failed 'path changed at Jump (5861,577) (repeatedly)' (also Jump (5879,589), (5873,584))",
  1700, [[5833, 579], [5885, 589], [5845, 577], [5888, 589]]);
// Beside a thorn over a mud pillar: east over it, back, east again.
gen("294-thorns-5727-real.json", "thorns_5727_real",
  "real thorns beside a mud pillar (jungle edge): move_to over it with the real kit",
  "instance 0: move_to east failed 'path changed at Jump (5727,616)' / '(5735,620)', standing at (5708,616)",
  1800, [[5708, 616], [5727, 616], [5708, 616], [5743, 618], [5708, 616]]);
// A thorn field under and beside a mud slab: down into the pocket, out east, back west.
gen("294-thorns-5085-real.json", "thorns_5085_real",
  "real thorn field under a mud slab (x5060-5090): move_to through it with the real kit",
  "instance 0: move_to failed 'path changed at Jump (5085,549)' in this thorn field",
  1900, [[5056, 541], [5085, 549], [5100, 543], [5085, 549], [5056, 541]]);
// Thorns are cheap for this kit (HotRisk.ThornsCheap: 1 a touch, the touched thorn breaks): walked through for a few
// life, hence life_min 480 (it was 500 while thorns were never touched).
// An underground Corruption cave over a floor of thorns: every move_to from (5293,627) failed "searched 2 nodes".
gen("294-cave-5293-real.json", "cave_5293_real",
  "real Corruption cave over a thorn floor: move_to out of it with the real kit",
  "instance 0: every move_to/explore from (5293,627) failed 'unreachable: searched 2 nodes' (Magic Mirror was the way out)",
  2000, [[5293, 627], [5280, 630], [5300, 627], [5285, 627]], "CorruptThorns");
// A Corruption thorn forest: east over the pillar, west into the thicket, east again.
gen("294-thorns-6074-real.json", "thorns_6074_real",
  "real Corruption thorn forest (x6060-6090): move_to through it with the real kit",
  "instance 0: move_to looped 'path changed at Jump (6074,541)'",
  2100, [[6074, 541], [6084, 545], [6062, 547], [6084, 545]], "CorruptThorns");
