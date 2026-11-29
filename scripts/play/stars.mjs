// Star night: collect Fallen Stars on the surface at night, fairly (only what the player sees).
// Usage: node stars.mjs [--port N] [--x1 X --x2 X] [--leg 30] [--max-min 15] [--dry]
//   Without --x1/--x2 it stands where it is and waits (auto-defend on), picking up every star that lands in view.
//   With them it patrols the surface between x1 and x2 in legs of --leg tiles (move_to x only), looking after each
//   leg. Fallen Stars fall visibly at night (a glowing streak), land as items and vanish at dawn.
// Each round: find item "Fallen Star" (visible ones) -> pick_up_items name "Fallen Star" (walks there, max 40 tiles)
//   -> else wait 4 s or walk the next leg. Stops at dawn, after --max-min wall minutes, on death or a dead bridge.
// Bounded: every call has a deadline, the loop has a round cap; one bridge connection (the bridge serves one client).
// Prints one line per star picked up and a summary: "stars: N picked up (inventory M), rounds R, time ...".
import net from "node:net";
import fs from "node:fs";

const args = process.argv.slice(2);
const opt = (name, def) => { const i = args.indexOf(name); return i >= 0 ? args[i + 1] : def; };
const port = Number(opt("--port", process.env.TERRARIA_PORT || 7878));
const x1 = opt("--x1") != null ? Number(opt("--x1")) : null, x2 = opt("--x2") != null ? Number(opt("--x2")) : null;
const leg = Number(opt("--leg", 30));
const maxMin = Number(opt("--max-min", 15));
const route = fs.readFileSync("/proc/net/route", "utf8").split("\n").slice(1).map((l) => l.trim().split(/\s+/)).find((c) => c[1] === "00000000");
const host = process.env.TERRARIA_HOST?.trim() || [6, 4, 2, 0].map((i) => parseInt(route[2].slice(i, i + 2), 16)).join(".");

const t0 = Date.now();
setTimeout(() => { console.log("stars: wall deadline reached"); process.exit(4); }, (maxMin * 60 + 120) * 1000).unref();
process.stdout.on("error", () => process.exit(0));

const s = net.createConnection({ host, port });
s.setEncoding("utf8");
let buf = "", id = 0;
const pending = new Map();
s.on("data", (d) => {
  buf += d;
  let nl;
  while ((nl = buf.indexOf("\n")) >= 0) {
    const line = buf.slice(0, nl); buf = buf.slice(nl + 1);
    if (!line.trim()) continue;
    const m = JSON.parse(line);
    if (!m.event) pending.get(m.id)?.(m);
  }
});
s.on("close", () => { console.log("stars: bridge closed"); process.exit(3); });
s.on("error", () => { console.log("stars: bridge not reachable (game not running?)"); process.exit(3); });
const call = (method, params = {}, ms = 20000) => new Promise((res) => {
  const i = ++id;
  const t = setTimeout(() => { pending.delete(i); res({ error: { code: "timeout" } }); }, ms);
  pending.set(i, (m) => { clearTimeout(t); pending.delete(i); res(m); });
  s.write(JSON.stringify({ id: i, method, params }) + "\n");
});
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
// Start a task and poll until it ends (bounded by wall time).
async function task(method, params, wallS) {
  const r = await call(method, params);
  if (r.error) return { error: r.error };
  const end = Date.now() + wallS * 1000;
  for (;;) {
    const t = (await call("get_task")).result;
    if (!t?.current || t.current.status !== "running") return { report: t?.current ?? t?.lastFinished };
    if (Date.now() > end) { await call("cancel_task"); return { report: t.current, timedOut: true }; }
    await sleep(300);
  }
}
const starsHeld = async () => {
  const inv = (await call("get_inventory")).result;
  const all = [...(inv?.hotbar ?? []), ...(inv?.inventory ?? []), ...(inv?.ammo ?? [])]; // Fallen Stars are ammo too (Star Cannon)
  return all.filter((it) => it?.name === "Fallen Star").reduce((n, it) => n + (it.stack ?? 1), 0);
};

await new Promise((r) => s.on("connect", r));
const start = await starsHeld();
let picked = 0, rounds = 0, dir = x1 != null && x2 != null ? 1 : 0;
for (; rounds < 400; rounds++) {
  if (Date.now() - t0 > maxMin * 60000) { console.log("stars: --max-min reached"); break; }
  const st = (await call("get_state")).result;
  if (!st) { console.log("stars: get_state failed"); break; }
  if (st.life <= 0) { await sleep(3000); continue; }
  if (String(st.timeOfDay ?? "").startsWith("day")) { console.log(`stars: dawn (${st.timeOfDay})`); break; }
  const found = (await call("find", { category: "item", name: "Fallen Star", radius: 40 })).result;
  const list = found?.results ?? [];
  if (list.length) {
    const before = await starsHeld();
    const r = await task("pick_up_items", { radius: 40, name: "Fallen Star" }, 90);
    const got = (await starsHeld()) - before;
    picked += Math.max(0, got);
    console.log(`stars: ${list.length} in view at ${list.map((f) => `(${f.x},${f.y})`).join(" ")} -> picked ${got} (${r.report?.progress ?? r.error?.code ?? ""}) @ ${st.timeOfDay}`);
    continue;
  }
  if (dir !== 0) {
    // Next patrol leg along the surface (x only: move_to finds the ground), turning at the bounds.
    let nx = st.x + dir * leg;
    if (nx >= Math.max(x1, x2)) { nx = Math.max(x1, x2); dir = -1; }
    else if (nx <= Math.min(x1, x2)) { nx = Math.min(x1, x2); dir = 1; }
    const r = await task("move_to", { x: nx }, 60);
    if (r.error || r.report?.status !== "succeeded") { dir = -dir; await task("wait", { seconds: 3 }, 15); }
  } else {
    await task("wait", { seconds: 4 }, 15);
  }
}
const end = await starsHeld();
console.log(`stars: ${picked} picked up (inventory ${start} -> ${end}), rounds ${rounds}, ${((Date.now() - t0) / 1000).toFixed(0)} s wall`);
s.destroy();
process.exit(0);
