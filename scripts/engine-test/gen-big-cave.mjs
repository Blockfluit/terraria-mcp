// Generates the explore_caves "big cave" scenarios (88-caves-big-*.json): a closed 200x110 stone/dirt box (obsidian
// shell) underground with seeded worm caves, cobweb pockets, pots, chests, Life Crystals and ore veins.
// Usage: node scripts/engine-test/gen-big-cave.mjs      (rewrites the 88-caves-big-* scenario files)
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const W = 200, H = 110;

function rng(seed) {
  let a = seed >>> 0;
  return () => { a |= 0; a = (a + 0x6d2b79f5) | 0; let t = Math.imul(a ^ (a >>> 15), 1 | a); t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296; };
}

/** The scene's tiles: `terrain` (place_tiles entries, box-relative) and the start stand. */
function cave(seed, { webs = 40, pots = 40, chests = 8, crystals = 2, ores = 12, gemWall = false } = {}) {
  const r = rng(seed), ri = (a, b) => a + Math.floor(r() * (b - a + 1));
  const air = Array.from({ length: H }, () => new Array(W).fill(false));
  const inside = (x, y) => x >= 2 && x < W - 2 && y >= 2 && y < H - 2;
  const disc = (cx, cy, rad) => {
    for (let y = Math.floor(cy - rad); y <= cy + rad; y++)
      for (let x = Math.floor(cx - rad * 1.4); x <= cx + rad * 1.4; x++)
        if (inside(x, y) && ((x - cx) / 1.4) ** 2 + (y - cy) ** 2 <= rad * rad) air[y][x] = true;
  };
  // The start room, then worms that branch off earlier worms (one connected system, with dead ends and loops).
  const sx = 100, sy = 18;
  for (let y = sy - 4; y <= sy; y++) for (let x = sx - 7; x <= sx + 8; x++) air[y][x] = true;
  const seeds = [[sx, sy - 2]];
  for (let w = 0; w < 26; w++) {
    let [x, y] = seeds[ri(0, seeds.length - 1)];
    let ang = r() * Math.PI * 2, rad = 1.6 + r() * 1.6;
    const len = ri(40, 110);
    for (let i = 0; i < len; i++) {
      ang += (r() - 0.5) * 0.7;
      // Mostly sideways, slowly down: caves, not shafts.
      x += Math.cos(ang) * 1.3;
      y += Math.sin(ang) * 0.7 + 0.08;
      if (!inside(Math.round(x), Math.round(y))) { ang += Math.PI / 2; x = Math.min(W - 6, Math.max(5, x)); y = Math.min(H - 6, Math.max(5, y)); }
      rad = Math.min(3.6, Math.max(1.5, rad + (r() - 0.5) * 0.5));
      disc(x, y, rad);
      if (i % 25 === 12) seeds.push([Math.round(x), Math.round(y)]);
      if (r() < 0.02) disc(x, y, 4.5 + r() * 2); // a chamber
    }
  }
  const t = [];
  const box = (x1, y1, x2, y2, extra) => t.push({ x1, y1, x2, y2, ...extra });
  box(-6, -6, W + 5, H + 5, { clear: true });
  box(-3, -3, W + 2, H + 2, { tile: "Obsidian" });
  box(0, 0, W - 1, H - 1, { tile: "Stone" });
  // Dirt and mud bands (dug walls then drop a mix of junk blocks).
  for (let i = 0; i < 14; i++) {
    const x = ri(0, W - 30), y = ri(0, H - 12);
    box(x, y, x + ri(12, 28), y + ri(4, 10), { tile: i % 2 ? "Dirt" : "Mud" });
  }
  // Ore blobs in the rock.
  const oreCells = new Set();
  for (let i = 0; i < ores; i++) {
    const x = ri(6, W - 8), y = ri(6, H - 8), name = ["Iron", "Gold", "Silver", "Copper"][i % 4];
    for (let k = 0; k < 9; k++) {
      const ox = x + ri(-2, 2), oy = y + ri(-1, 1);
      if (!air[oy][ox]) { box(ox, oy, ox, oy, { tile: name }); oreCells.add(`${ox},${oy}`); }
    }
  }
  // The caves themselves: one clear run per row segment.
  for (let y = 0; y < H; y++)
    for (let x = 0; x < W; x++) {
      if (!air[y][x]) continue;
      let e = x;
      while (e + 1 < W && air[y][e + 1]) e++;
      box(x, y, e, y, { clear: true });
      x = e;
    }
  // Floors: air with rock under it.
  const used = Array.from({ length: H }, () => new Array(W).fill(false));
  const floors = [];
  for (let y = 3; y < H - 1; y++)
    for (let x = 2; x < W - 3; x++)
      if (air[y][x] && air[y][x + 1] && air[y - 1][x] && air[y - 1][x + 1] && !air[y + 1][x] && !air[y + 1][x + 1]
          && !oreCells.has(`${x},${y + 1}`) && !oreCells.has(`${x + 1},${y + 1}`) && Math.abs(x - sx) + Math.abs(y - sy) > 14)
        floors.push([x, y]);
  const take = () => {
    for (let n = 0; n < 200 && floors.length; n++) {
      const [x, y] = floors[ri(0, floors.length - 1)];
      let free = true;
      for (let dy = -2; dy <= 0 && free; dy++) for (let dx = -1; dx <= 2; dx++) if (used[y + dy][x + dx]) { free = false; break; }
      if (!free) continue;
      for (let dy = -1; dy <= 0; dy++) for (let dx = 0; dx <= 1; dx++) used[y + dy][x + dx] = true;
      return [x, y];
    }
    return null;
  };
  for (let i = 0; i < chests; i++) { const p = take(); if (p) box(p[0], p[1], p[0], p[1], { tile: "Containers" }); }
  for (let i = 0; i < crystals; i++) { const p = take(); if (p) box(p[0], p[1], p[0], p[1], { tile: "Heart" }); }
  for (let i = 0; i < pots; i++) { const p = take(); if (p) box(p[0], p[1], p[0], p[1], { tile: "Pots" }); }
  // Cobweb pockets: blobs filling the open cells around a point (as world gen hangs them in caves).
  for (let i = 0; i < webs; i++) {
    const cx = ri(4, W - 5), cy = ri(4, H - 5), rad = 2 + r() * 2.5;
    if (Math.abs(cx - sx) + Math.abs(cy - sy) < 12) continue;
    for (let y = Math.floor(cy - rad); y <= cy + rad; y++)
      for (let x = Math.floor(cx - rad); x <= cx + rad; x++)
        if (inside(x, y) && air[y][x] && !used[y][x] && (x - cx) ** 2 + (y - cy) ** 2 <= rad * rad && r() < 0.8)
          box(x, y, x, y, { tile: "Cobweb" });
  }
  // A gem vein across the start room's exit to the right (the walk digs through it: a valuable drop).
  if (gemWall) for (let y = sy - 4; y <= sy; y++) box(sx + 9, y, sx + 10, y, { tile: "Sapphire" });
  return { terrain: t, start: { x: sx, y: sy } };
}

const filler = (n) => Array.from({ length: n }, () => ({ name: "Acorn", count: 5 }));
const kit = [{ name: "Nightmare Pickaxe" }, { name: "Torch", count: 300 }, { name: "Wood Platform", count: 200 }, { name: "Platinum Broadsword" }];

function scenario(file, name, why, seed, opts, setup, params, expect, extra = {}) {
  const c = cave(seed, opts);
  const sc = {
    name, why, anchor: { dx: -1100, below_surface: 60 }, terrain: c.terrain,
    setup: { clear_hostiles: true, clear_items: true, time: "noon", x: c.start.x, y: c.start.y, clear_inventory: true, life_max: 400, life: 400,
      forget_map: true, ...setup },
    settle_s: 2,
    steps: [{ method: "set_reflexes", params: { auto_defend: true, trash_when_full: [] }, wait: false },
      ...(setup.items.length > 30 ? [{ method: "dev_setup", params: { items: filler(10) }, wait: false }] : []), // 50 slots taken (40 items a call)
      { method: "explore_caves", params, timeout_s: (params.max_seconds ?? 120) + 60 }],
    report: true, print_result: true, print_metrics: true,
    print_perf: ["task:", "caves.", "move.", "update.total", "update.jit", "update.gc_pause"],
    expect, ...extra,
  };
  fs.writeFileSync(path.join(HERE, "scenarios", file), JSON.stringify(sc) + "\n");
  console.log(`${file}: ${c.terrain.length} terrain entries`);
}

// 1. Performance under load: natural spawns, pots, chests, crystals, ores; a free inventory; god mode (measures).
scenario("88-caves-big-perf.json", "explore_caves in a big cave system (webs, pots, chests, crystals, ores): game-thread ms per tick",
  "instance 0: task:explore_caves was the slow part of the update (255 [perf] slow lines in 10 min, ticks of 34-63 ms): before: 22-46 slow ticks per run, every decision 12-22 ms; now a decision copies 2000 tiles a tick and searches off the game thread (a loaded PC still shows a stray slow tick, so the limits leave room)",
  7, {}, { items: kit, god: true, no_spawns: true },
  { max_seconds: 150, stop_on: [], radius: 100, collect_pots: true },
  { alive: true, perf: { "caves.decide.slow": "<=2", "caves.survey_step.slow": "<=2", "task:explore_caves.slow": "<=10" },
    metrics: { "explore_caves.webTicks": "<=400", "explore_caves.oscillations": "<=0" } });

// 2. A full inventory and only junk to dig up: nothing noted as left behind, webs cut, no oscillation.
scenario("88-caves-big-full-junk.json", "explore_caves in a big cave with a full inventory: dug junk and cobwebs are left without noise",
  "instance 0: 'explore_caves: 32 item(s) left on the ground (inventory full)' and 45-416 web ticks per 10 min: ignore_junk (default on) leaves Stone/Dirt/Mud/Cobweb silently; webs are cut on every walk",
  11, { pots: 0, chests: 0, crystals: 0, ores: 0 }, { items: [...kit, ...filler(36)], no_spawns: true, god: true },
  { max_seconds: 120, stop_on: [], radius: 100 },
  { alive: true, metrics: { "explore_caves.droppedFull": "<=0", "explore_caves.webTicks": "<=400", "explore_caves.oscillations": "<=0" },
    no_flags: ["left on the ground", "oscillation"] });

// 3. A full inventory and ore veins everywhere: the first ore a walk digs through pauses it with the cheapest stacks.
scenario("88-caves-full-valuable-pause.json", "explore_caves with a full inventory digs through an ore vein: pauses naming the ore and the cheapest stacks",
  "instance 0: ~16 Platinum Ore were left behind while the inventory was full of junk: a valuable drop that doesn't fit stops the call, the LLM decides what to free (trash_when_full empty: nothing is trashed)",
  11, { pots: 0, chests: 0, crystals: 0, webs: 0, ores: 160 }, { items: [...kit, ...filler(36)], no_spawns: true, god: true },
  { max_seconds: 300, stop_on: [], radius: 100 },
  { task: "failed", alive: true, reason_contains: "cheapest stacks" });

// ---- cobweb pockets on plain walks (88-web-*) -----------------------------------------------------------------------
// A 3-high corridor with two dense pockets (every cell a cobweb, 8 and 9 tiles long), as cave webs hang.
function webCorridor({ pit = false } = {}) {
  const t = [{ x1: -14, y1: -16, x2: 84, y2: 16, clear: true }, { x1: -12, y1: 0, x2: 80, y2: 12, tile: "Stone" },
    { x1: -12, y1: -8, x2: 80, y2: -4, tile: "Stone" }, { x1: -12, y1: -3, x2: -12, y2: -1, tile: "Stone" }, { x1: 80, y1: -3, x2: 80, y2: -1, tile: "Stone" },
    { x1: 20, y1: -3, x2: 27, y2: -1, tile: "Cobweb" }, { x1: 40, y1: -3, x2: 48, y2: -1, tile: "Cobweb" }];
  if (pit) t.push({ x1: 56, y1: 0, x2: 61, y2: 7, clear: true }, { x1: 56, y1: 2, x2: 61, y2: 7, tile: "Cobweb" });
  return t;
}
function webScenario(file, name, why, tiles, setup, steps, expect) {
  const sc = { name, why, anchor: { dx: -1300 }, setup: { place_tiles: tiles, clear_inventory: true, life: 100, clear_hostiles: true, clear_items: true, no_spawns: true, ...setup },
    settle_s: 2, steps, print_metrics: true, expect };
  fs.writeFileSync(path.join(HERE, "scenarios", file), JSON.stringify(sc) + "\n");
}
const pick = [{ name: "Copper Pickaxe" }];
webScenario("88-web-dense-move-to.json", "move_to through two dense cobweb pockets with a pickaxe: cut ahead, hardly any wading",
  "instance 0: 'move_to: 89 ticks wading through cobwebs': dense pockets (every cell a web) were entered before they were cut",
  webCorridor(), { x: 2, y: -1, items: pick },
  [{ method: "move_to", params: { x: 54, y: -1, allow_dig: false, allow_build: false }, timeout_s: 120 }],
  { task: "succeeded", alive: true, metrics: { "move_to.webTicks": "<=40" } });
webScenario("88-web-start-inside-torch-held.json", "move_to starting inside a cobweb pocket with a torch in hand: takes the pickaxe and cuts its way out",
  "webs around the body when a walk starts, another item in hand",
  webCorridor(), { x: 23, y: -1, items: [{ name: "Torch", count: 20 }, ...pick] },
  [{ method: "move_to", params: { x: 54, y: -1, allow_dig: false, allow_build: false }, timeout_s: 120 }],
  { task: "succeeded", alive: true, metrics: { "move_to.webTicks": "<=70" } });
webScenario("88-web-fall-into-pit.json", "move_to down into a pit full of cobwebs: arrives, the wading stays bounded",
  "webs entered by a fall: a swing cuts one web under the feet and takes about as long as sinking through its row (16 ticks at the web's 1 px/tick), so a web-hung drop is waded whatever is cut (measured 167-195 ticks for 6 rows, before and after); the guard is against it getting worse",
  webCorridor({ pit: true }), { x: 2, y: -1, items: pick },
  [{ method: "move_to", params: { x: 58, y: 7, allow_dig: false, allow_build: true }, timeout_s: 120 }],
  { task: "succeeded", alive: true, metrics: { "move_to.webTicks": "<=230" } });
webScenario("88-web-pick-up-items.json", "pick_up_items of drops lying inside cobweb pockets: the walks cut the webs",
  "instance 0: 'pick_up_items: 33 ticks wading through cobwebs'",
  webCorridor(), { x: 2, y: -1, items: pick, drop_items: [{ name: "Lens", count: 1, x: 24, y: -1 }, { name: "Gel", count: 3, x: 41, y: -1 }] },
  [{ method: "pick_up_items", params: { radius: 40 }, timeout_s: 120 }],
  { task: "succeeded", alive: true, metrics: { "pick_up_items.webTicks": "<=50" } });

// ---- traps, damage limit, avoided biome (88-caves-*) -----------------------------------------------------------------
// A start room with a corridor to the right whose floor holds a wired pressure plate over Explosives (the only
// unexplored way on), and optionally a second corridor to the left.
function trapCave({ alternative, desert = false }) {
  const t = [{ x1: -6, y1: -6, x2: 126, y2: 46, clear: true }, { x1: -3, y1: -3, x2: 123, y2: 43, tile: "Obsidian" }, { x1: 0, y1: 0, x2: 120, y2: 40, tile: "Stone" },
    { x1: 54, y1: 16, x2: 66, y2: 20, clear: true },                                  // start room (floor row 21)
    { x1: 67, y1: 18, x2: 100, y2: 20, clear: true }, { x1: 100, y1: 10, x2: 116, y2: 20, clear: true }, // right corridor and chamber
    { x1: 100, y1: 21, x2: 104, y2: 34, clear: true }, { x1: 86, y1: 30, x2: 104, y2: 34, clear: true }];
  if (alternative) t.push({ x1: 20, y1: 18, x2: 53, y2: 20, clear: true }, { x1: 6, y1: 8, x2: 22, y2: 20, clear: true }, { x1: 6, y1: 21, x2: 10, y2: 34, clear: true });
  if (!desert) t.push({ x1: 80, y1: 22, x2: 81, y2: 22, clear: true }, { x1: 80, y1: 22, x2: 81, y2: 22, tile: "Explosives", wire: true }, { x1: 80, y1: 21, x2: 80, y2: 21, wire: true },
    { x1: 80, y1: 20, x2: 80, y2: 20, tile: "PressurePlates", wire: true });
  else t.push({ x1: 70, y1: 0, x2: 120, y2: 40, wall: "Sandstone" }, { x1: 67, y1: 21, x2: 120, y2: 40, tile: "Sandstone" }, { x1: 67, y1: 0, x2: 120, y2: 9, tile: "Sandstone" },
    { x1: 100, y1: 21, x2: 104, y2: 34, clear: true }, { x1: 86, y1: 30, x2: 104, y2: 34, clear: true }, { x1: 70, y1: 0, x2: 120, y2: 40, wall: "Sandstone" });
  return t;
}
function caveScenario(file, name, why, tiles, setup, params, expect, extra = {}) {
  const sc = { name, why, anchor: { dx: -1100, below_surface: 60 }, terrain: tiles,
    setup: { clear_hostiles: true, clear_items: true, time: "noon", x: 60, y: 20, clear_inventory: true, life_max: 400, life: 400, forget_map: true, no_spawns: true, god: false,
      items: kit, ...setup },
    settle_s: 2, steps: [{ method: "explore_caves", params: { stop_on: [], radius: 80, ...params }, timeout_s: (params.max_seconds ?? 60) + 60 }],
    print_result: true, print_metrics: true, expect, ...extra };
  fs.writeFileSync(path.join(HERE, "scenarios", file), JSON.stringify(sc) + "\n");
}
caveScenario("88-caves-trap-only-way.json", "explore_caves past a pressure plate wired to Explosives in the only corridor: alive, the trap is reported",
  "instance 0: an Explosives trap killed the bot from 390/400 in one hit during explore_caves (no trap awareness): the plate is never stepped on, stands keep out of the blast, result.hazards lists both",
  trapCave({ alternative: false }), {}, { max_seconds: 60 },
  { alive: true, life_min: 390, result: { "hazards.length": ">=3" } });
caveScenario("88-caves-trap-alternative.json", "explore_caves with a trapped corridor and a free one: alive, explores, the trap is reported",
  "the same trap with another way on: the exploration goes on without setting it off",
  trapCave({ alternative: true }), {}, { max_seconds: 60 },
  { alive: true, life_min: 390, result: { "hazards.length": ">=3", revealedTiles: ">=300" } });
caveScenario("88-caves-max-damage.json", "explore_caves under attack without a weapon: stops at max_damage with the numbers",
  "instance 0: explore_caves wandered on through an Underground Desert taking 365 damage in 3 minutes: a damage limit per call (default 40% of max life) ends it with a clear reason",
  trapCave({ alternative: true, desert: false }).filter((e) => e.tile !== "Explosives" && e.tile !== "PressurePlates" && !e.wire),
  { items: [{ name: "Copper Pickaxe" }, { name: "Torch", count: 50 }], no_spawns: true,
    spawn: [{ npc: "Zombie", x: 56, y: 20 }, { npc: "Zombie", x: 64, y: 20 }, { npc: "Zombie", x: 58, y: 20 }, { npc: "Zombie", x: 62, y: 20 }] },
  { max_seconds: 120, max_damage: 60 },
  { task: "failed", alive: true, reason_contains: "max_damage 60", life_min: 250 },
  { steps: [{ method: "set_reflexes", params: { auto_defend: false }, wait: false }, { method: "explore_caves", params: { stop_on: [], radius: 80, max_seconds: 120, max_damage: 60 }, timeout_s: 180 }] });
