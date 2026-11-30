// Hellevator flow benchmark (test instances only): builds the scene of a flow file (default hellevator-column.json)
// and plays docs/playbooks/hellevator.md the way the LLM would: dig_column in one call, and on each stop the decision
// the playbook gives (drain / wall_liquid / drops:"rope" / lava_margin), then the descent from the top (move_to).
// Old mode (--old): dig_shaft (rope all the way) on the same scene, then the same descent.
// Usage: node scripts/engine-test/flows/hellevator.mjs --port 7883 [--old] [--runs N] [flow.json]
// A flow file may give "params" (dig_column options the playbook passes from the first call, e.g. liquid:"caisson",
// drops:"rope") and "side_entry" {x,y} (a second descent that enters the column from a side tunnel).
// Prints one BENCH line per run: straightness (columns the body used outside x..x+w-1, sampled every 250 ms), calls,
// game seconds digging / descending, damage, rope / torches / blocks / buckets used, and the finished column's scan
// (dev_dump: tiles left inside it, rope pieces = "segments" of rope; one open column from top to bottom = 1 segment).
import net from "node:net";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { anchorFor, terrainBatches, translate, countItem } from "../lib.mjs";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const argv = process.argv.slice(2);
const opt = (n, d) => { const i = argv.indexOf(n); if (i < 0) return d; const v = argv[i + 1]; argv.splice(i, 2); return v; };
const flag = (n) => { const i = argv.indexOf(n); if (i < 0) return false; argv.splice(i, 1); return true; };
const port = Number(opt("--port", "0"));
const runs = Number(opt("--runs", "1"));
const old = flag("--old");
const noDescent = flag("--no-descent");
const descentOnly = flag("--descent-only"); // the column from the last run is still there: only the descent
if (!(port > 7878)) { console.error("usage: hellevator.mjs --port 7879.. [--old] [--runs N] [flow.json]"); process.exit(2); }
const flow = JSON.parse(fs.readFileSync(argv[0] ?? path.join(HERE, "hellevator-column.json"), "utf8"));
setTimeout(() => { console.log("ERROR hellevator flow: overall deadline"); process.exit(3); }, runs * 3600 * 1000).unref();

function host() {
  if (process.env.TERRARIA_HOST?.trim()) return process.env.TERRARIA_HOST.trim();
  const route = fs.readFileSync("/proc/net/route", "utf8").split("\n").slice(1).map((l) => l.trim().split(/\s+/)).find((c) => c[1] === "00000000");
  return [6, 4, 2, 0].map((i) => parseInt(route[2].slice(i, i + 2), 16)).join(".");
}
const sock = net.createConnection({ host: host(), port });
let buf = "", id = 0;
const pending = new Map();
sock.setEncoding("utf8");
sock.on("data", (d) => { buf += d; let nl; while ((nl = buf.indexOf("\n")) >= 0) { const l = buf.slice(0, nl); buf = buf.slice(nl + 1); if (!l.trim()) continue; const m = JSON.parse(l); if (m.id !== undefined) { pending.get(m.id)?.(m); pending.delete(m.id); } } });
await new Promise((r, j) => { sock.on("connect", r); sock.on("error", j); });
const call = (method, params = {}, ms = 20000) => new Promise((resolve) => {
  const i = ++id; const t = setTimeout(() => { pending.delete(i); resolve({ error: { code: "timeout" } }); }, ms);
  pending.set(i, (m) => { clearTimeout(t); resolve(m); }); sock.write(JSON.stringify({ id: i, method, params }) + "\n");
});
const ok = async (m, p) => { const r = await call(m, p, m === "dev_setup" ? 90000 : 20000); if (r.error) throw new Error(`${m}: ${r.error.code}: ${r.error.message}`); return r.result; };
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const gameTick = async () => (await ok("dev_status")).fastDev.gameUpdateCount;

const status = await ok("dev_status");
if (!status.fastDev?.testInstance) { console.error("not a test instance"); process.exit(2); }
const a = anchorFor(status.world, flow.anchor);
const T = (v) => translate(v, a.x, a.y);
const col = { x: flow.column.x + a.x, w: flow.column.width, top: flow.column.top + a.y, toY: flow.column.to_y + a.y };

let lastLife, hurts = [], drainMin = Infinity, drainMax = -Infinity, calls = 0, outside = new Set(), samples = 0, minX = Infinity, maxX = -Infinity;
/** Start an action and wait for its task, sampling the body's columns (straightness) every 250 ms. */
async function act(method, params, maxGameS = 900, track = true) {
  calls++;
  const r = await call(method, params);
  if (r.error) return { status: "error", reason: `${r.error.code}: ${r.error.message}` };
  const wallEnd = Date.now() + maxGameS * 1000 + 60000;
  for (;;) {
    const s = (await call("get_state")).result;
    if (s && lastLife !== undefined && s.life < lastLife) hurts.push(`${lastLife - s.life}@y${s.y - a.y} (${method})`);
    if (s) lastLife = s.life;
    if (s && !track) { drainMin = Math.min(drainMin, s.x); drainMax = Math.max(drainMax, s.x + 1); }
    if (s && track) { samples++; minX = Math.min(minX, s.x); maxX = Math.max(maxX, s.x + 1); for (const x of [s.x, s.x + 1]) if (x < col.x || x > col.x + col.w - 1) outside.add(x); }
    const t = (await call("get_task")).result;
    if (t && (!t.current || t.current.status !== "running")) return t.current ?? t.lastFinished;
    if (Date.now() > wallEnd) { await call("cancel_task"); return { status: "timeout" }; }
    await sleep(250);
  }
}

async function setupScene() {
  // A run that ended in a death: wait for the respawn (real time, bounded).
  for (let i = 0; i < 120 && (await ok("get_state")).life <= 0; i++) await sleep(500);
  await ok("request_control");
  await call("cancel_task");
  await call("dev_setup", { clear_items: true, clear_hostiles: true });
  for (const batch of terrainBatches(T(flow.terrain))) {
    const r = await ok("dev_setup", { place_tiles: batch });
    if (r.tilesFailed?.length) throw new Error("terrain: " + r.tilesFailed.slice(0, 3).join("; "));
  }
  await ok("dev_setup", T({ ...flow.setup }));
  const t0 = await gameTick();
  while ((await gameTick()) - t0 < 120) await sleep(100);
}

const items = (inv) => Object.fromEntries(["Rope", "Torch", "Stone Block", "Empty Bucket", "Water Bucket", "Lava Bucket", "Wood Platform", "Recall Potion"].map((n) => [n, countItem(inv, n)]));

async function runOnce(n) {
  hurts = []; lastLife = undefined; drainMin = Infinity; drainMax = -Infinity; calls = 0; outside = new Set(); samples = 0; minX = Infinity; maxX = -Infinity;
  if (!descentOnly) await setupScene();
  const inv0 = items(await ok("get_inventory"));
  const god0 = (await ok("dev_status")).god;
  const life0 = (await ok("get_state")).life;
  const t0 = await gameTick();
  const decisions = [];
  let last, drainS = 0;
  if (descentOnly) last = { status: "skipped" };
  else if (old) {
    last = await act("dig_shaft", { to_y: col.toY }, 1800);
  } else {
    // The playbook: dig_column, and on each stop the decision it describes.
    const base = { x: col.x, width: col.w, to_y: col.toY, rope_bottom: 12, torches_every: 25, ...(flow.params ?? {}) };
    let extra = {};
    for (let i = 0; i < 30; i++) {
      last = await act("dig_column", { ...base, ...extra }, 1800);
      const st = last?.result?.stopped;
      if (last?.status !== "succeeded") { decisions.push(`dig_column ${last?.status}: ${last?.reason}`); break; }
      if (!st) break;
      extra = {};
      let d;
      if (st.kind === "liquid") {
        const inCol = st.x >= col.x && st.x <= col.x + col.w - 1;
        if (flow.params?.liquid === "caisson") { decisions.push(`stop liquid although caisson: ${st.detail} -> ${st.next}`); break; }
        if (st.liquidOpenEdge || (!inCol && (st.liquidTiles ?? 0) >= 10)) { d = "wall_liquid"; extra = { wall_liquid: true }; }
        else {
          d = `drain ${st.liquidTiles} tiles`;
          const td = await gameTick();
          const dr = await act("drain", { x: st.x, y: st.y, column_x: col.x, column_width: col.w }, 900, false);
          drainS += ((await gameTick()) - td) / 60;
          d += ` -> ${dr?.status} ${dr?.result ? `${dr.result.method} drained ${dr.result.drained}/${dr.result.tilesBefore} in ${dr.result.seconds?.toFixed(1)} s${dr.result.noChannel ? ` (no channel: ${dr.result.noChannel})` : ""}` : dr?.reason ?? ""}`;
          if (dr?.status !== "succeeded") { decisions.push(d); break; }
        }
      } else if (st.kind === "lava") {
        const touching = st.x === col.x - 1 || st.x === col.x + col.w;
        if (!touching && !String(st.detail).includes("in the column")) { d = "lava_margin 1"; extra = { lava_margin: 1 }; }
        else {
          const dr = await act("drain", { x: st.x, y: st.y, method: "bucket" }, 900, false);
          d = `drain lava -> ${dr?.status} ${dr?.result ? `drained ${dr.result.drained}/${dr.result.tilesBefore}` : dr?.reason ?? ""}`;
          if (dr?.status !== "succeeded") { decisions.push(d); break; }
        }
      } else if (st.kind === "drop") { d = "drops rope"; extra = { drops: "rope" }; }
      else { decisions.push(`stop ${st.kind}: ${st.detail}`); break; }
      decisions.push(`${st.kind}@${st.y - a.y}: ${d}`);
    }
  }
  const digS = ((await gameTick()) - t0) / 60;
  const s1 = await ok("get_state");
  const reached = descentOnly || s1.y >= col.toY - 1;
  const inv1 = items(await ok("get_inventory"));
  const god1 = (await ok("dev_status")).god;
  const used = Object.fromEntries(Object.keys(inv0).map((k) => [k, inv0[k] - inv1[k]]).filter(([, v]) => v !== 0));
  const digOut = [...outside].sort((p, q) => p - q);
  const digCols = `${minX - col.x}..${maxX - col.x}`;
  // The finished column as it is (dev_dump: test instance): anything solid or a platform inside it stops a fall.
  let scan = "";
  if (reached) {
    let left = 0, water = 0, open = 0;
    const leftAt = [];
    for (let y0 = col.top - 2; y0 <= col.toY; y0 += 400) {
      const d = await ok("dev_dump", { x1: col.x, y1: y0, x2: col.x + col.w - 1, y2: Math.min(col.toY, y0 + 399) });
      d.rows.forEach((r, i) => {
        for (const ch of r) {
          if (ch === ".") open++; // air, rope, torches
          else if (ch === "~" || ch === ",") water++;
          else { left++; if (leftAt.length < 6) leftAt.push(`${ch}@${y0 + i - a.y}`); }
        }
      });
    }
    scan = `column scan: ${left} tiles left inside${leftAt.length ? ` (${leftAt.join(" ")})` : ""}, water cells ${water}; shaft segments 1 (x ${col.x - a.x}..${col.x - a.x + col.w - 1}, y ${col.top}..${col.toY})`;
  }
  // Descent: back to the top (dev teleport: test instance), then move_to the bottom like a later trip.
  let desc = "";
  const descend = async (from, label) => {
    outside = new Set(); minX = Infinity; maxX = -Infinity;
    await ok("dev_setup", { x: from.x, y: from.y, life: 400 });
    const tw = await gameTick(); while ((await gameTick()) - tw < 60) await sleep(100);
    const lifeTop = (await ok("get_state")).life;
    const dmg0 = (await ok("dev_status")).god.damageTaken;
    await call("get_metrics", { reset: true });
    const inv = items(await ok("get_inventory"));
    const td = await gameTick();
    const mv = await act("move_to", { x: col.x, y: col.toY }, 300);
    const descS = ((await gameTick()) - td) / 60;
    const s2 = await ok("get_state");
    const inv2 = items(await ok("get_inventory"));
    const notes = (s2.recentEvents ?? []).filter((e) => /shaft fall/.test(e));
    return `${label} ${mv?.status} ${descS.toFixed(1)} s, damage ${(await ok("dev_status")).god.damageTaken - dmg0} (life ${lifeTop}->${s2.life}), at y ${s2.y - a.y}, cols ${minX - col.x}..${maxX - col.x}, platforms placed ${inv["Wood Platform"] - inv2["Wood Platform"]}${mv?.status !== "succeeded" ? ` (${mv?.reason})` : ""}${notes.length ? ` [${notes.join("; ")}]` : ""}, shaftFalls ${mv?.result?.shaftFalls ?? "?"}`;
  };
  if (reached && !noDescent && flow.side_entry) desc = (await descend({ x: flow.side_entry.x + a.x, y: flow.side_entry.y + a.y }, "descent from the side tunnel")) + "\n  ";
  if (reached && !noDescent) {
    outside = new Set(); minX = Infinity; maxX = -Infinity;
    await ok("dev_setup", { x: col.x - 3, y: col.top, life: 400 }); // standing beside the mouth
    const tw = await gameTick(); while ((await gameTick()) - tw < 60) await sleep(100);
    const lifeTop = (await ok("get_state")).life;
    const dmg0 = (await ok("dev_status")).god.damageTaken;
    const td = await gameTick();
    const mv = await act("move_to", { x: col.x, y: col.toY }, 300);
    const descS = ((await gameTick()) - td) / 60;
    const s2 = await ok("get_state");
    const notes = (s2.recentEvents ?? []).filter((e) => /shaft fall/.test(e));
    desc += `descent ${mv?.status} ${descS.toFixed(1)} s, damage ${(await ok("dev_status")).god.damageTaken - dmg0} (life ${lifeTop}->${s2.life}), at y ${s2.y - a.y}, cols ${minX - col.x}..${maxX - col.x}${mv?.status !== "succeeded" ? ` (${mv?.reason})` : ""}${notes.length ? ` [${notes.join("; ")}]` : ""}, shaftFalls ${mv?.result?.shaftFalls ?? "?"}`;
  }
  console.log(`BENCH ${old ? "dig_shaft(rope)" : "dig_column+playbook"} #${n}: ${last?.status}${reached ? " reached" : ` NOT reached (at y ${s1.y - a.y})`}, dig ${digS.toFixed(1)} game s (drain ${drainS.toFixed(1)} s), calls ${calls}, body cols ${digCols} (outside x..x+${col.w - 1}: ${digOut.length ? digOut.map((x) => x - col.x).join(",") : "none"}; drain walks: ${drainMin === Infinity ? "-" : `${drainMin - col.x}..${drainMax - col.x}`}), damage ${god1.damageTaken - god0.damageTaken} (life ${life0}->${s1.life}${hurts.length ? `; hits ${hurts.join(", ")}` : ""}), used ${JSON.stringify(used)}\n  decisions: ${decisions.join(" | ") || "-"}\n  result: ${JSON.stringify(last?.result ?? last?.reason)}\n  ${scan}\n  ${desc}`);
}

try { for (let i = 1; i <= runs; i++) await runOnce(i); }
catch (e) { console.log("ERROR " + (e.message ?? e)); }
finally { await call("cancel_task"); await call("dev_setup", { no_spawns: false, clear_hostiles: true }); sock.destroy(); }
