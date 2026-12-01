// Generates the 159-explore-wobble-* scenarios: dark branching cave mazes (a closed stone box with an obsidian shell,
// underground) with ledges, small drops, sloped steps and water pockets, to measure explore_caves' route switches,
// replans and full stops per minute of walking (instance 0, Hardmode ore hunting: "74 route switches / 443 replans,
// 56 full stops (21 per minute of walking)" in one explore_caves session).
// Usage: node scripts/engine-test/gen-explore-wobble.mjs      (rewrites the 159-explore-wobble-* scenario files)
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const W = 180, H = 100;

function rng(seed) {
  let a = seed >>> 0;
  return () => { a |= 0; a = (a + 0x6d2b79f5) | 0; let t = Math.imul(a ^ (a >>> 15), 1 | a); t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296; };
}

/** A maze: corridors (3-5 high) between rooms on a jittered grid, each corridor a run of flat steps that go up or down
 * 1-4 tiles (ledges; a one-tile step gets a slope), some links are vertical drops (4-9 deep), basins hold water. */
function maze(seed, { water = 4, cols = 6, rows = 4, extraLinks = 4 } = {}) {
  const r = rng(seed), ri = (a, b) => a + Math.floor(r() * (b - a + 1));
  const air = Array.from({ length: H }, () => new Array(W).fill(false));
  const slope = new Map(); // "x,y" -> shape of the floor tile
  const inside = (x, y) => x >= 3 && x < W - 3 && y >= 3 && y < H - 3;
  const open = (x1, y1, x2, y2) => {
    for (let y = Math.min(y1, y2); y <= Math.max(y1, y2); y++)
      for (let x = Math.min(x1, x2); x <= Math.max(x1, x2); x++) if (inside(x, y)) air[y][x] = true;
  };
  // Rooms: floor row f (the row the feet stand on is f, solid under it), 4-7 high, 6-12 wide.
  const cw = Math.floor((W - 12) / cols), rh = Math.floor((H - 14) / rows);
  const rooms = [];
  for (let j = 0; j < rows; j++)
    for (let i = 0; i < cols; i++) {
      const w = ri(6, 12), h = ri(4, 7);
      const x = 6 + i * cw + ri(0, cw - w - 2), f = 10 + j * rh + ri(h, rh - 2);
      open(x, f - h + 1, x + w - 1, f);
      rooms.push({ i, j, x, w, f, h });
    }
  const at = (i, j) => rooms[j * cols + i];
  // A corridor of steps from room a's side to room b's side; height 3-4 above each step's floor.
  const corridor = (a, b) => {
    const left = a.x < b.x ? a : b, right = a.x < b.x ? b : a;
    let x = left.x + left.w, f = left.f;
    const end = right.x - 1;
    while (x <= end) {
      const run = Math.min(end - x + 1, ri(3, 8));
      const remain = right.f - f, stepsLeft = Math.max(1, Math.ceil((end - x + 1) / 5));
      let dy = Math.round(remain / stepsLeft) + ri(-1, 1);
      dy = Math.max(-4, Math.min(4, dy));
      if (x + run > end) dy = remain; // last run meets the room
      const hh = ri(3, 4);
      open(x, f - hh + 1, x + run - 1, f);
      x += run;
      if (x > end) break;
      const nf = f + dy;
      // The step: open the wall between the two runs high enough for both.
      open(x, Math.min(f, nf) - ri(3, 4) + 1, x, Math.max(f, nf));
      if (Math.abs(dy) === 1) slope.set(`${x},${Math.max(f, nf)}`, dy < 0 ? "/" : "\\");
      f = nf;
    }
  };
  // A vertical drop (2 wide) from room a down into room b below it.
  const drop = (a, b) => {
    const x = Math.max(a.x, Math.min(a.x + a.w - 3, b.x + Math.floor(b.w / 2)));
    open(x, a.f, x + 1, b.f - b.h + 1);
    if (x < b.x || x + 1 > b.x + b.w - 1) open(Math.min(x, b.x), b.f - 3, Math.max(x + 1, b.x), b.f);
  };
  // Spanning tree over the grid (random), then extra links for loops.
  const seen = new Set([0]);
  const edges = [];
  while (seen.size < rooms.length) {
    const from = [...seen][ri(0, seen.size - 1)];
    const a = rooms[from];
    const nb = [[1, 0], [-1, 0], [0, 1], [0, -1]].map(([di, dj]) => [a.i + di, a.j + dj])
      .filter(([i, j]) => i >= 0 && i < cols && j >= 0 && j < rows && !seen.has(j * cols + i));
    if (!nb.length) continue;
    const [i, j] = nb[ri(0, nb.length - 1)];
    seen.add(j * cols + i);
    edges.push([a, at(i, j)]);
  }
  for (let k = 0; k < extraLinks; k++) {
    const a = rooms[ri(0, rooms.length - 1)];
    const nb = [[1, 0], [0, 1]].map(([di, dj]) => [a.i + di, a.j + dj]).filter(([i, j]) => i < cols && j < rows);
    if (nb.length) { const [i, j] = nb[ri(0, nb.length - 1)]; edges.push([a, at(i, j)]); }
  }
  for (const [a, b] of edges) {
    if (a.j === b.j) corridor(a, b);
    else drop(a.j < b.j ? a : b, a.j < b.j ? b : a);
  }
  // Water pockets: the lowest open cells of a few rooms (2 rows deep).
  const waterCells = [];
  for (let k = 0; k < water; k++) {
    const rm = rooms[ri(cols, rooms.length - 1)];
    for (let y = rm.f - 1; y <= rm.f; y++) for (let x = rm.x; x < rm.x + rm.w; x++) if (air[y][x] && !air[y + 1][x]) waterCells.push([x, y]);
    for (let x = rm.x; x < rm.x + rm.w; x++) if (air[rm.f][x] && air[rm.f - 1][x]) waterCells.push([x, rm.f - 1]);
  }
  const t = [];
  const box = (x1, y1, x2, y2, extra) => t.push({ x1, y1, x2, y2, ...extra });
  box(-6, -6, W + 5, H + 5, { clear: true });
  box(-3, -3, W + 2, H + 2, { tile: "Obsidian" });
  box(0, 0, W - 1, H - 1, { tile: "Stone" });
  for (let i = 0; i < 10; i++) { const x = ri(0, W - 30), y = ri(0, H - 12); box(x, y, x + ri(12, 28), y + ri(4, 10), { tile: i % 2 ? "Dirt" : "Mud" }); }
  for (let y = 0; y < H; y++)
    for (let x = 0; x < W; x++) {
      if (!air[y][x]) continue;
      let e = x;
      while (e + 1 < W && air[y][e + 1]) e++;
      box(x, y, e, y, { clear: true });
      x = e;
    }
  // Sloped one-tile steps: the floor tile of the lower run, shaped as a ramp (only where it is still solid).
  for (const [k, shape] of slope) {
    const [x, y] = k.split(",").map(Number);
    if (inside(x, y + 1) && !air[y + 1][x] && air[y][x]) box(x, y + 1, x, y + 1, { tile: "Stone", shape });
  }
  const wset = new Set();
  for (const [x, y] of waterCells) { const k = `${x},${y}`; if (!wset.has(k)) { wset.add(k); box(x, y, x, y, { liquid: "water" }); } }
  const s = rooms[Math.floor(cols / 2)];
  return { terrain: t, start: { x: s.x + 2, y: s.f } };
}

const kit = [{ name: "Nightmare Pickaxe" }, { name: "Torch", count: 300 }, { name: "Wood Platform", count: 200 }, { name: "Platinum Broadsword" }, { name: "Musket" }, { name: "Musket Ball", count: 300 }];

function scenario(file, name, seed, opts, setup, extra = {}) {
  const c = maze(seed, opts);
  const sc = {
    name,
    why: "instance 0 (Hardmode ore hunting): one explore_caves session had 74 route switches / 443 replans and 56 full stops (21 per minute of walking); the walk's target and route should hold until reached or proven bad",
    anchor: { dx: -1100, below_surface: 60 }, terrain: c.terrain,
    setup: { clear_hostiles: true, clear_items: true, time: "noon", x: c.start.x, y: c.start.y, clear_inventory: true, life_max: 400, life: 400,
      forget_map: true, items: kit, wear: ["Hermes Boots", "Cloud in a Bottle", "Shackle"], hardmode: true, god: true, no_spawns: true, sync_jobs: true, ...setup },
    settle_s: 2,
    steps: [{ method: "set_reflexes", params: { auto_defend: true, trash_when_full: [] }, wait: false },
      { method: "explore_caves", params: { max_seconds: 120, stop_on: [], radius: 100 }, timeout_s: 200 }],
    report: true, print_metrics: true, print_perf: ["task:", "caves."],
    expect: { alive: true }, ...extra,
  };
  fs.writeFileSync(path.join(HERE, "scenarios", file), JSON.stringify(sc) + "\n");
  console.log(`${file}: ${c.terrain.length} terrain entries`);
}

scenario("159-explore-wobble-maze-a.json", "explore_caves in a dark ledge-and-drop maze (seed 3): few route switches and full stops", 3, {});
scenario("159-explore-wobble-maze-b.json", "explore_caves in a dark ledge-and-drop maze with more water and loops (seed 21)", 21, { water: 7, extraLinks: 8 });
scenario("159-explore-wobble-maze-c.json", "explore_caves in a dense small-room maze with natural spawns (seed 44)", 44, { cols: 8, rows: 5, extraLinks: 6 },
  { no_spawns: false });

// ---- real cave terrain: a crop of mod/Core.Tests/Fixtures/RealTerrain/west_caves.txt (fair-vision tiles captured in
// instance 0: real slopes, half blocks, platforms and water pockets everywhere), unseen at the start (forget_map).
function realCrop(fixture, cx, cy, cw, ch) {
  const rows = fs.readFileSync(path.join(HERE, "../../mod/Core.Tests/Fixtures/RealTerrain", fixture + ".txt"), "utf8")
    .split("\n").filter((l) => l.length && !l.startsWith("#")).slice(cy, cy + ch).map((l) => l.slice(cx, cx + cw));
  const t = [{ x1: -6, y1: -6, x2: cw + 5, y2: ch + 5, clear: true }, { x1: -3, y1: -3, x2: cw + 2, y2: ch + 2, tile: "Obsidian" },
    { x1: -1, y1: -1, x2: cw, y2: ch, tile: "Stone" }];
  const kind = (c) => {
    switch (c) {
      case "#": case "P": case "|": case "^": return { tile: "Stone" };
      case "=": return { tile: "Platforms" };
      case "~": return { liquid: "water" };
      case "/": case "\\": case "_": case "r": case "q": return { tile: "Stone", shape: c };
      default: return null;
    }
  };
  // Air runs cleared out of the stone block, then the shaped tiles and water.
  for (let y = 0; y < ch; y++) {
    const row = rows[y];
    for (let x = 0; x < cw; x++) {
      const c = row[x];
      if (c === "#" || c === "P" || c === "|" || c === "^") continue;
      let x2 = x;
      while (x2 + 1 < cw && !"#P|^".includes(row[x2 + 1])) x2++;
      t.push({ x1: x, y1: y, x2, y2: y, clear: true });
      x = x2;
    }
  }
  for (let y = 0; y < ch; y++) {
    const row = rows[y];
    for (let x = 0; x < cw; x++) {
      const c = row[x], k = kind(c);
      if (!k || k.tile === "Stone" && !k.shape) continue;
      let x2 = x;
      while (x2 + 1 < cw && row[x2 + 1] === c) x2++;
      t.push({ x1: x, y1: y, x2, y2: y, ...k });
      x = x2;
    }
  }
  return { terrain: t, rows };
}

function realScenario(file, name, crop, start, setup = {}) {
  const c = realCrop(...crop);
  const sc = {
    name,
    why: "instance 0 (Hardmode ore hunting): one explore_caves session had 74 route switches / 443 replans and 56 full stops (21 per minute of walking); real cave shapes (slopes, half blocks, water pockets) from a fair-vision capture",
    anchor: { dx: -1100, below_surface: 60 }, terrain: c.terrain,
    setup: { clear_hostiles: true, clear_items: true, time: "noon", x: start.x, y: start.y, clear_inventory: true, life_max: 400, life: 400,
      forget_map: true, items: kit, wear: ["Hermes Boots", "Cloud in a Bottle", "Shackle"], hardmode: true, god: true, no_spawns: true, sync_jobs: true, ...setup },
    settle_s: 2,
    steps: [{ method: "set_reflexes", params: { auto_defend: true, trash_when_full: [] }, wait: false },
      { method: "explore_caves", params: { max_seconds: 120, stop_on: [], radius: 100 }, timeout_s: 200 }],
    report: true, print_metrics: true, print_perf: ["task:", "caves."],
    expect: { alive: true },
  };
  fs.writeFileSync(path.join(HERE, "scenarios", file), JSON.stringify(sc) + "\n");
  console.log(`${file}: ${c.terrain.length} terrain entries`);
  return c.rows;
}

/** A dry standable stand (2x3 air, solid flat floor) nearest the middle of a crop. */
function standNear(crop) {
  const { rows } = realCrop(...crop);
  const [, , cw, ch] = crop.slice(1);
  const solid = (c) => "#P|^=".includes(c);
  let best = null;
  for (let y = 3; y < ch - 1; y++)
    for (let x = 1; x < cw - 2; x++) {
      const ok = [0, 1].every((dx) => [0, 1, 2].every((dy) => rows[y - dy][x + dx] === ".") && solid(rows[y + 1][x + dx]));
      if (!ok) continue;
      const d = Math.abs(x - cw / 2) + Math.abs(y - ch / 2);
      if (!best || d < best.d) best = { x, y, d };
    }
  return { x: best.x, y: best.y };
}

for (const [file, name, crop] of [
  ["159-explore-wobble-real-west-a.json", "explore_caves in real cave terrain (west_caves crop 0,0 200x120: slopes, half blocks, water pockets)", ["west_caves", 0, 0, 200, 120]],
  ["159-explore-wobble-real-west-b.json", "explore_caves in real cave terrain (west_caves crop 100,90 200x120)", ["west_caves", 100, 90, 200, 120]],
]) realScenario(file, name, crop, standNear(crop));

// ---- stop_on "ore:<names>" and avoid when the call starts inside the biome --------------------------------------------
// A stone box (Lihzahrd shell: no pickaxe here digs out) with one long corridor (rows 18-20) and rooms off it; the
// right half Mushroom Grass (a Glowing Mushroom biome, which the biome order puts before the copy world's own).
function corridorBox({ mushroom = false, ores = [], pit = true } = {}) {
  const t = [{ x1: -6, y1: -6, x2: 126, y2: 46, clear: true }, { x1: -3, y1: -3, x2: 123, y2: 43, tile: "LihzahrdBrick" }, { x1: 0, y1: 0, x2: 120, y2: 40, tile: "Stone" }];
  if (mushroom) t.push({ x1: 62, y1: 0, x2: 120, y2: 40, tile: "MushroomGrass" });
  t.push({ x1: 4, y1: 18, x2: 116, y2: 20, clear: true }, { x1: 4, y1: 8, x2: 18, y2: 20, clear: true }, { x1: 100, y1: 8, x2: 116, y2: 20, clear: true });
  if (pit) t.push({ x1: 30, y1: 21, x2: 33, y2: 32, clear: true }, { x1: 20, y1: 30, x2: 45, y2: 33, clear: true });
  for (const o of ores) t.push({ x1: o.x, y1: o.y, x2: o.x + 1, y2: o.y, tile: o.tile });
  return t;
}
function smallScenario(file, name, why, tiles, start, params, expect) {
  const sc = { name, why, anchor: { dx: -1100, below_surface: 60 }, terrain: tiles,
    setup: { clear_hostiles: true, clear_items: true, time: "noon", x: start.x, y: start.y, clear_inventory: true, life_max: 400, life: 400, forget_map: true,
      no_spawns: true, god: true, hardmode: true, items: kit, sync_jobs: true },
    settle_s: 2, steps: [{ method: "explore_caves", params: { radius: 100, max_seconds: 90, ...params }, timeout_s: 160 }],
    print_result: true, print_metrics: true, expect };
  fs.writeFileSync(path.join(HERE, "scenarios", file), JSON.stringify(sc) + "\n");
  console.log(`${file}: ${tiles.length} terrain entries`);
}
smallScenario("159-explore-wobble-ore-filter.json", "explore_caves stop_on [\"ore:Cobalt\"] passes Copper and Tin veins and stops at the Cobalt one",
  "instance 0 (Hardmode ore hunting): stop_on [\"ore\"] stopped on every Copper/Iron/Tungsten vein",
  corridorBox({ ores: [{ x: 58, y: 17, tile: "Copper" }, { x: 64, y: 21, tile: "Tin" }, { x: 96, y: 17, tile: "Cobalt" }], pit: false }), { x: 40, y: 20 },
  { stop_on: ["ore:Cobalt"] }, { task: "succeeded", alive: true, reason_contains: "Cobalt" });
smallScenario("159-explore-wobble-avoid-inside.json", "explore_caves avoid [\"glowing_mushroom\"] started inside the mushroom half: leads out and explores the stone half",
  "instance 0: avoid [\"glowing_mushroom\"] was refused because the bot stood inside that biome; it should lead out instead",
  corridorBox({ mushroom: true }), { x: 100, y: 20 },
  { stop_on: [], avoid: ["glowing_mushroom"] }, { alive: true, result: { "avoided.length": ">=1" }, near: { x: 30, y: 20, tol: 31 } });

// ---- passing fire: hostiles ahead in the corridor while explore_caves walks (instance 0: "explore_caves: attack uptime
// 0% (hittable 553 ticks)": its walks never shot; move_to shoots at auto-defend's target while walking by default).
{
  const sc = { name: "explore_caves with Skeletons across a chasm (they can't reach: auto-defend doesn't stop the walk), Musket: its walks shoot in passing",
    why: "instance 0: 'explore_caves: attack uptime 0% (hittable 553 ticks)': the walks of explore_caves had passing fire off",
    anchor: { dx: -1100, below_surface: 60 }, terrain: [...corridorBox({ pit: false }), { x1: 46, y1: 18, x2: 57, y2: 38, clear: true }],
    setup: { clear_hostiles: true, clear_items: true, time: "noon", x: 20, y: 20, clear_inventory: true, life_max: 400, life: 400, forget_map: true,
      no_spawns: true, god: true, hardmode: false, items: kit, sync_jobs: true,
      spawn: [{ npc: "Skeleton", x: 62, y: 20 }, { npc: "Skeleton", x: 68, y: 20 }, { npc: "Skeleton", x: 74, y: 20 }] },
    settle_s: 1,
    steps: [{ method: "set_reflexes", params: { auto_defend: true, weapon: "Musket", ammo: "Musket Ball", trash_when_full: [] }, wait: false },
      { method: "explore_caves", params: { radius: 100, max_seconds: 60, stop_on: [], max_platforms: 0 }, timeout_s: 120 }],
    print_result: true, print_metrics: true, report: true, bench_all_kills: true,
    // engine, 2 runs each: passing fire off 0% uptime (hittable, never shot) -> on 79-84%
    expect: { alive: true, metrics: { "explore_caves.uptimePct": ">=40" } } };
  fs.writeFileSync(path.join(HERE, "scenarios", "159-explore-wobble-passing-fire.json"), JSON.stringify(sc) + "\n");
  console.log("159-explore-wobble-passing-fire.json");
}
