// Generates the 167-wedge-pocket-real-* scenarios: the flooded pocket of instance 0 where the bot sat at (4291,744) in a
// 1-wide water slot beside a stone half block, rebuilt in a test world from
// mod/Core.Tests/Fixtures/RealTerrain/wedge_pocket_real.txt (real fair-vision tiles; unknown '?' as stone, a stone
// shell around it). Scenario (0,0) = fixture (4275,730).
// Seen in play: every task paused on "surfacing for air" for 60-130 s, resumed, sank again (306 s of surfacing in
// 10 min); move_to failed "unreachable: searched 1 nodes"; mine_area skipped the tiles as "not visible"; dig_shaft only
// paused on surfacing.
// Usage: node scripts/engine-test/gen-wedge-pocket-real.mjs      (rewrites the 167-wedge-pocket-real-* scenario files)
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const FIX = path.join(HERE, "../../mod/Core.Tests/Fixtures/RealTerrain/wedge_pocket_real.txt");
const rows = fs.readFileSync(FIX, "utf8").split("\n").filter((l) => l.length && !l.startsWith("# "));
const W = rows[0].length, H = rows.length, OX = 4275, OY = 730;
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

const BODY = P(4291, 744);
const why = "instance 0: the bot sat in a flooded pocket at (4291,744) (1-wide water slot beside a stone half block, air 3 rows up); every task paused on 'surfacing for air' 60-130 s, resumed and sank again (306 s of surfacing in 10 min, the user: 'the bot seems to be in a loop and is stuck'); move_to failed 'unreachable: searched 1 nodes'; mine_area skipped the tiles as 'not visible'; dig_shaft only paused on surfacing";
const UP_LEFT = P(4283, 733), RIGHT = P(4301, 737), DOWN = P(4300, 759);
const cases = [
  { file: "167-wedge-pocket-real-move-left", name: "flooded pocket (4291,744): move_to up-left onto the wall top (4283,733), full kit",
    items: KIT, steps: [{ method: "move_to", params: { ...UP_LEFT, tolerance: 1 }, timeout_s: 120 }], near: UP_LEFT },
  { file: "167-wedge-pocket-real-move-right", name: "flooded pocket (4291,744): move_to right onto the mound (4301,737), full kit",
    items: KIT, steps: [{ method: "move_to", params: { ...RIGHT, tolerance: 1 }, timeout_s: 120 }], near: RIGHT },
  { file: "167-wedge-pocket-real-move-down", name: "flooded pocket (4291,744): move_to down into the cave below (4300,759), full kit",
    items: KIT, steps: [{ method: "move_to", params: { ...DOWN, tolerance: 1 }, timeout_s: 150 }], near: DOWN },
  { file: "167-wedge-pocket-real-move-right-bare", name: "flooded pocket (4291,744): move_to right onto the mound (4301,737), no pickaxe, no blocks",
    items: [{ name: "Torch", count: 20 }], steps: [{ method: "move_to", params: { ...RIGHT, tolerance: 1 }, timeout_s: 120 }], near: RIGHT },
  { file: "167-wedge-pocket-real-mine-area", name: "flooded pocket (4291,744): mine_area of the stone right under and beside the body (dark, under water)",
    items: KIT, steps: [{ method: "mine_area", params: { x1: BODY.x, y1: BODY.y + 1, x2: BODY.x + 3, y2: BODY.y + 1 }, timeout_s: 90 }], mined: 4 },
  { file: "167-wedge-pocket-real-mine-area-dark", name: "flooded pocket (4291,744), map not revealed: mine_area of the stone under the body (touching it, dark, under water)",
    items: KIT, dark: true, steps: [{ method: "mine_area", params: { x1: BODY.x, y1: BODY.y + 1, x2: BODY.x + 2, y2: BODY.y + 1 }, timeout_s: 90 }] },
  // Water right under the shaft: dig_shaft refuses (it would flood the hole) and says so, at once and with the head
  // out (before: it only ever paused on "surfacing for air").
  { file: "167-wedge-pocket-real-dig-shaft", name: "flooded pocket (4291,744): dig_shaft down 8 rows from the body ends at once with the reason (water under it), head out",
    items: KIT, task: "failed", steps: [{ method: "dig_shaft", params: { to_y: BODY.y + 8 }, timeout_s: 150 }] },
];
const terr = terrain();
for (const c of cases) {
  const expect = { task: c.task ?? "succeeded", alive: true, recent_excludes: "searched 1 nodes" };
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
