// Main-thread load test for a TEST instance (never 7878): builds sky scenes with dev_setup and drives realistic play
// (get_state every ~0.7 s alongside move_to / attack / wait / dig_shaft / explore / craft / place, get_map / find over
// large radii), then prints the mod's per-name timings (get_perf, worst first).
// Usage: node scripts/perf/load.mjs --port 7879 [--phases drops,crowd,cave,shaft,observe] [--reset]
// Hard deadline: 15 min; every call has its own 60 s deadline.
import net from "node:net";
import fs from "node:fs";

const argv = process.argv.slice(2);
const arg = (n, d) => { const i = argv.indexOf(n); return i >= 0 ? argv[i + 1] : d; };
const port = Number(arg("--port", "0"));
if (!(port > 7878 && port < 65536)) { console.log("ERROR --port must be a test instance's port (not 7878)"); process.exit(2); }
const phases = arg("--phases", "town,drops,crowd,cave,shaft,observe").split(",");
const route = fs.readFileSync("/proc/net/route", "utf8").split("\n").slice(1).map(l => l.trim().split(/\s+/)).find(c => c[1] === "00000000");
const host = process.env.TERRARIA_HOST?.trim() || [6, 4, 2, 0].map(i => parseInt(route[2].slice(i, i + 2), 16)).join(".");
setTimeout(() => { console.log("ERROR overall deadline"); process.exit(3); }, 15 * 60 * 1000).unref();

const s = net.createConnection({ host, port });
let buf = "", id = 0; const pending = new Map();
s.setEncoding("utf8");
s.on("close", () => { console.log("ERROR connection closed"); process.exit(2); });
s.on("error", e => { console.log("ERROR " + e.message); process.exit(2); });
s.on("data", d => { buf += d; let nl; while ((nl = buf.indexOf("\n")) >= 0) { const line = buf.slice(0, nl); buf = buf.slice(nl + 1); if (!line.trim()) continue; const m = JSON.parse(line); if (!m.event) pending.get(m.id)?.(m); } });
await new Promise(r => s.on("connect", r));
const rtt = {};
const call = (method, params = {}) => new Promise((res, rej) => {
  const i = ++id, t0 = Date.now();
  const to = setTimeout(() => rej(new Error("timeout " + method)), 60000);
  pending.set(i, m => { clearTimeout(to); pending.delete(i); const ms = Date.now() - t0; (rtt[method] ??= []).push(ms); res(m); });
  s.write(JSON.stringify({ id: i, method, params }) + "\n");
});
const sleep = ms => new Promise(r => setTimeout(r, ms));
const ok = async (method, params) => { const r = await call(method, params); if (r.error) console.log(`  ${method}: ${r.error.code} ${r.error.message}`); return r.result; };

// get_state pinger, like an agent polling between actions.
let pinging = false;
const pinger = async () => { while (pinging) { await call("get_state"); await sleep(700); } };
const withPings = async fn => { pinging = true; const p = pinger(); try { await fn(); } finally { pinging = false; await p; } };
const waitTask = async (maxS) => {
  const end = Date.now() + maxS * 1000;
  for (;;) {
    const t = (await call("get_task")).result;
    if (!t?.current || t.current.status !== "running") return t?.current ?? t?.lastFinished;
    if (Date.now() > end) { await call("cancel_task"); return { timeout: true, progress: t.current.progress }; }
    await sleep(500);
  }
};
const run = async (method, params, maxS = 60) => {
  const r = await ok(method, params);
  if (!r) return;
  const done = await waitTask(maxS);
  console.log(`  ${method}: ${done?.status ?? (done?.timeout ? "timeout" : "?")} ${String(done?.reason ?? done?.progress ?? "").slice(0, 140)}`);
};

const st0 = (await call("get_state")).result;
await ok("request_control");
await ok("set_reflexes", { auto_defend: true, pause_when_idle: false });
// Scenes far up in the sky above the start (they never touch the copy's own terrain).
const X = st0.x - 100, Y = Math.max(120, st0.y - 160);
const box = (x1, y1, x2, y2, tile) => ({ x1: X + x1, y1: Y + y1, x2: X + x2, y2: Y + y2, ...(tile === "clear" ? { clear: true } : tile.startsWith("liq:") ? { liquid: tile.slice(4) } : { tile }) });
const at = (dx, dy) => ({ x: X + dx, y: Y + dy });
const kit = [{ name: "Wooden Bow", count: 1 }, { name: "Wooden Arrow", count: 999 }, { name: "Copper Pickaxe", count: 1 },
  { name: "Torch", count: 99 }, { name: "Wood Platform", count: 300 }, { name: "Stone Block", count: 500 }, { name: "Wood", count: 200 },
  { name: "Copper Shortsword", count: 1 }, { name: "Rope", count: 200 }];
const arena = async (extra = {}) => ok("dev_setup", {
  ...at(10, -1), clear_hostiles: true, clear_items: true, no_spawns: true, god: true, time: "noon", items: kit, clear_inventory: true,
  place_tiles: [box(-10, -60, 230, 40, "clear"), box(-10, 0, 230, 4, "Stone")], ...extra,
});
const perf = async (label) => {
  const r = (await call("get_perf", { reset: true, top: 25 })).result;
  if (!r) { console.log(`== ${label}: (no get_perf in this build) ==`); return; }
  console.log(`== ${label}: worst main-thread work (ms) ==`);
  for (const row of r.rows) console.log(`  ${row.name.padEnd(34)} n=${String(row.count).padStart(7)} avg=${row.avgMs.toFixed(3).padStart(8)} max=${row.maxMs.toFixed(2).padStart(8)} slow=${row.slow}${row.maxDetails ? "  [" + String(row.maxDetails).slice(0, 160) + "]" : ""}`);
};

// Warm up the JIT on every path first, so first-call compiles don't count.
await call("get_state"); await call("get_map", { radius: 30 }); await call("get_entities"); await call("find", { category: "ore" });
await call("get_perf", { reset: true });

if (phases.includes("town")) {
  // Where the copy's player stands (spawn: town NPCs about): only get_state/get_entities, nothing explored.
  await withPings(async () => { await run("wait", { seconds: 20 }, 30); });
  await perf("town (idle at the start spot, get_state pings)");
}

if (phases.includes("drops")) {
  // 40 drops on a floor with pits, pillars and a lava pool: route checks with failing (unreachable) searches.
  const drops = [];
  const names = ["Gold Coin", "Iron Ore", "Lens", "Gel", "Wood", "Healing Potion", "Silver Bar", "Copper Ore", "Fallen Star", "Torch"];
  for (let i = 0; i < 40; i++) drops.push({ name: names[i % names.length], count: 1 + (i % 5), ...at(20 + i * 4, i % 3 === 0 ? -12 : -1) });
  await arena({
    drop_items: drops,
    place_tiles: [box(-10, -60, 230, 40, "clear"), box(-10, 0, 230, 4, "Stone"),
      ...Array.from({ length: 13 }, (_, k) => box(20 + k * 12, -11, 21 + k * 12, -1, "Stone")),   // pillars with drops on top
      box(60, 0, 75, 12, "clear"), box(59, 13, 76, 14, "Stone"), box(60, 6, 75, 12, "liq:lava"),  // lava pit
      box(120, 0, 130, 30, "clear"), box(119, 31, 131, 32, "Stone")],                              // deep pit, no way back
  });
  await sleep(1500);
  await withPings(async () => { await run("wait", { seconds: 15 }, 25); });
  await perf("drops (40 drops, pits/pillars/lava; idle + get_state pings)");
  await withPings(async () => { await run("move_to", at(55, -1), 60); });
  await perf("drops: move_to across them with pings");
}

if (phases.includes("pickup")) {
  // pick_up_items with max_detour_s (one route check per candidate) and the auto-pickup reflex during a walk.
  const drops = [];
  for (let i = 0; i < 30; i++) drops.push({ name: ["Gold Coin", "Iron Ore", "Lens", "Silver Bar"][i % 4], count: 2, ...at(16 + i * 3, i % 4 === 0 ? -12 : -1) });
  const pickupScene = () => arena({ drop_items: drops, place_tiles: [box(-10, -60, 230, 40, "clear"), box(-10, 0, 230, 4, "Stone"),
    ...Array.from({ length: 8 }, (_, k) => box(16 + k * 12, -11, 17 + k * 12, -1, "Stone")), box(60, 0, 75, 12, "clear"), box(59, 13, 76, 14, "Stone")] });
  await pickupScene();
  await sleep(1000);
  await withPings(async () => { await run("pick_up_items", { max_detour_s: 8, radius: 40 }, 60); });
  await perf("pickup: pick_up_items max_detour_s 8 over 30 drops");
  await pickupScene();
  await ok("set_reflexes", { auto_pickup: { enabled: true, radius: 20, max_detour_s: 6, min_value: 0 } });
  await withPings(async () => { await run("move_to", at(58, -1), 60); });
  await ok("set_reflexes", { auto_pickup: { enabled: false } });
  await perf("pickup: auto-pickup reflex during move_to");
}

if (phases.includes("crowd")) {
  await arena({ spawn: Array.from({ length: 14 }, (_, k) => ({ npc: ["Goblin Peon", "Goblin Thief", "Goblin Warrior", "Goblin Archer", "Goblin Sorcerer"][k % 5], ...at(60 + k * 5, -2) })) });
  await withPings(async () => { await run("attack", { target: "all", radius: 40 }, 60); });
  await perf("crowd: attack all vs 14 goblins");
  await arena({ spawn: Array.from({ length: 10 }, (_, k) => ({ npc: ["Zombie", "Demon Eye", "Goblin Archer"][k % 3], ...at(40 + k * 8, -3) })) });
  await withPings(async () => { await run("wait", { seconds: 25 }, 35); });
  await perf("crowd: auto-defend during wait");
}

if (phases.includes("cave")) {
  // A 220x60 stone block with winding unlit tunnels, lava pools and water: long move_to with fog and replans.
  await ok("dev_setup", { place_tiles: [box(-10, -60, 230, 70, "clear")] });
  await ok("dev_setup", { place_tiles: [box(-10, -60, 230, -1, "clear")] });
  const tiles = [box(-10, 0, 230, 60, "Stone")];
  for (let k = 0; k < 10; k++) tiles.push(box(k * 22, 5 + (k % 3) * 15, k * 22 + 26, 9 + (k % 3) * 15, "clear"));
  for (let k = 0; k < 10; k++) tiles.push(box(k * 22 + 20, 5, k * 22 + 23, 40, "clear"));
  for (let k = 0; k < 5; k++) tiles.push(box(k * 44 + 8, 33, k * 44 + 16, 36, "liq:lava"));
  for (let k = 0; k < 5; k++) tiles.push(box(k * 44 + 30, 8, k * 44 + 36, 9, "liq:water"));
  await ok("dev_setup", { ...at(2, 8), clear_hostiles: true, clear_items: true, no_spawns: true, god: true, items: kit, clear_inventory: true, forget_map: true, place_tiles: tiles,
    reveal_map: { x1: X - 10, y1: Y - 5, x2: X + 230, y2: Y + 60 } });
  await withPings(async () => { await run("move_to", at(210, 38), 90); });
  await perf("cave: move_to 210 tiles through unlit tunnels/lava");
  await withPings(async () => { await run("explore", { direction: "right", distance: 80 }, 60); });
  await perf("cave: explore right");
  await withPings(async () => { await run("explore_caves", { radius: 80, max_seconds: 40 }, 60); });
  await perf("cave: explore_caves");
}

if (phases.includes("shaft")) {
  await ok("dev_setup", { place_tiles: [box(-10, -60, 230, 70, "clear")] });
  await ok("dev_setup", { ...at(20, -1), clear_hostiles: true, clear_items: true, no_spawns: true, god: true, items: kit, clear_inventory: true,
    place_tiles: [box(-10, 0, 230, 60, "Stone"), box(30, 20, 60, 30, "clear"), box(31, 28, 59, 30, "liq:lava")] });
  await withPings(async () => { await run("dig_shaft", { to_y: Y + 50 }, 90); });
  await perf("shaft: dig_shaft 50 down (lava cave on the way)");
  await withPings(async () => { await run("explore", { direction: "down", distance: 40 }, 60); });
  await perf("shaft: explore down");
  await withPings(async () => {
    await run("craft", { item: "Work Bench" }, 20);
    const me = (await call("get_state")).result;
    await run("place", { item: "Work Bench", x: me.x + 3, y: me.y }, 20);
    await run("craft", { item: "Wooden Chair", count: 2 }, 20);
  });
  await perf("shaft: craft/place");
}

if (phases.includes("real")) {
  // The copy's own terrain from the start spot (timings only: nothing about where things are is printed or kept).
  await ok("dev_setup", { x: st0.x, y: st0.y, clear_hostiles: true, god: true, items: kit, clear_inventory: true });
  await withPings(async () => { await run("dig_shaft", { to_y: st0.y + 120 }, 120); });
  await perf("real: dig_shaft 120 down from the start spot");
  await withPings(async () => { await run("explore_caves", { radius: 80, max_seconds: 60 }, 90); });
  await perf("real: explore_caves 60 s");
  await withPings(async () => { await run("explore", { direction: "down", distance: 60 }, 90); });
  await perf("real: explore down");
  await withPings(async () => { await run("move_to", { x: st0.x, y: st0.y }, 120); });
  await perf("real: move_to back up to the start");
}

if (phases.includes("observe")) {
  for (const r of [30, 60, 100]) { await call("get_map", { radius: r }); await call("get_entities", { radius: r }); }
  for (const c of ["ore", "item", "chest", "npc", "tile"]) await call("find", { category: c, radius: 200 });
  await perf("observe: get_map / get_entities / find over large radii");
}

console.log("round trips (ms, max/avg):", Object.fromEntries(Object.entries(rtt).map(([k, v]) => [k, `${Math.max(...v)}/${Math.round(v.reduce((a, b) => a + b, 0) / v.length)} n=${v.length}`])));
await ok("cancel_task");
s.removeAllListeners("close"); s.destroy();
process.exit(0);
