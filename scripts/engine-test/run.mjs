// Engine test runner: plays scenario files against real tModLoader TEST instances (never instance 0: every scenario
// starts with dev_setup, which the mod refuses outside a test instance). See docs/FAST-DEV.md.
// Usage: node scripts/engine-test/run.mjs --ports 7879[,7880...] [--filter substr] [--json] [files...]
//   files default to scripts/engine-test/scenarios/*.json; with several ports, scenarios run in parallel (one per port).
// Host: TERRARIA_HOST, else the WSL default gateway (as call.mjs). Exit code 0 = all passed, 1 = a failure, 2 = usage.
import net from "node:net";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { checkMetrics, checkPerf, formatPerf, formatPlay, checkReply, terrainBatches, translate, anchorFor, check, validate, metricsOf, formatMetrics, buildItemsOf, expandRuns, benchRow, summarize, summaryTable, itemGains, collectRecent, steerDecide } from "./lib.mjs";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const argv = process.argv.slice(2);
const opt = (name) => { const i = argv.indexOf(name); if (i < 0) return undefined; const v = argv[i + 1]; argv.splice(i, 2); return v; };
const flag = (name) => { const i = argv.indexOf(name); if (i < 0) return false; argv.splice(i, 1); return true; };
const ports = (opt("--ports") ?? process.env.TERRARIA_PORT ?? "").split(",").filter(Boolean).map(Number);
const filter = opt("--filter");
const asJson = flag("--json");
if (!ports.length || ports.some((p) => !(p > 1024 && p < 65536))) { console.error("usage: run.mjs --ports 7879[,7880] [--filter s] [files...]"); process.exit(2); }
if (ports.includes(7878)) { console.error("refusing port 7878: that is the user's main game (instance 0)"); process.exit(2); }

function host() {
  if (process.env.TERRARIA_HOST?.trim()) return process.env.TERRARIA_HOST.trim();
  const route = fs.readFileSync("/proc/net/route", "utf8").split("\n").slice(1).map((l) => l.trim().split(/\s+/)).find((c) => c[1] === "00000000");
  return [6, 4, 2, 0].map((i) => parseInt(route[2].slice(i, i + 2), 16)).join(".");
}

class Bridge {
  constructor(port) { this.port = port; this.id = 0; this.pending = new Map(); this.buf = ""; }
  connect() {
    return new Promise((resolve, reject) => {
      const s = (this.sock = net.createConnection({ host: host(), port: this.port }));
      const t = setTimeout(() => { s.destroy(); reject(new Error(`port ${this.port}: not connected`)); }, 5000);
      s.setEncoding("utf8");
      s.on("connect", () => { clearTimeout(t); resolve(); });
      s.on("error", (e) => { clearTimeout(t); reject(e); });
      s.on("close", () => { for (const r of this.pending.values()) r({ error: { code: "closed", message: "connection closed by the game" } }); this.pending.clear(); });
      s.on("data", (d) => {
        this.buf += d;
        let nl;
        while ((nl = this.buf.indexOf("\n")) >= 0) {
          const line = this.buf.slice(0, nl); this.buf = this.buf.slice(nl + 1);
          if (!line.trim()) continue;
          const m = JSON.parse(line);
          if (m.id !== undefined) { this.pending.get(m.id)?.(m); this.pending.delete(m.id); }
          else if (m.event && this.trace) this.trace.push({ wall: Date.now(), ...m });
        }
      });
    });
  }
  call(method, params = {}, timeoutMs = 15000) {
    if (this.sock.destroyed) return Promise.resolve({ error: { code: "closed", message: "connection closed (another client replaced it?)" } });
    return new Promise((resolve) => {
      const id = ++this.id;
      const t = setTimeout(() => { this.pending.delete(id); resolve({ error: { code: "timeout", message: `${method}: no reply in ${timeoutMs} ms` } }); }, timeoutMs);
      // Every get_state / observe reply drains the recent events: keep them for the scenario's expectations.
      this.pending.set(id, (m) => { clearTimeout(t); collectRecent((this.recentSink ?? this).recent, method, m.result); resolve(m); });
      this.sock.write(JSON.stringify({ id, method, params }) + "\n");
    });
  }
  async ok(method, params) {
    const r = await this.call(method, params);
    if (r.error) throw new Error(`${method}: ${r.error.code}: ${r.error.message}`);
    return r.result;
  }
  close() { this.sock?.destroy(); }
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

/** A read-only client polling `method` every `every_s` wall seconds until stop(). */
function startProbe(port, { method = "get_state", params = {}, every_s = 0.2 }, main) {
  const pb = new Bridge(port), st = { calls: 0, errors: [], running: true };
  pb.recentSink = main; // its reads drain the recent events too: they count for the main run
  const loop = (async () => {
    try { await pb.connect(); } catch (e) { st.errors.push(`connect: ${e.message ?? e}`); return; }
    const h = await pb.call("hello", { role: "read" });
    if (h.error) { st.errors.push(`hello: ${h.error.message}`); return; }
    while (st.running) {
      const r = await pb.call(method, params, 5000);
      st.calls++;
      if (r.error && r.error.code !== "timeout") { st.errors.push(`${method}: ${r.error.code}: ${r.error.message}`); if (r.error.code === "closed") return; }
      await sleep(every_s * 1000);
    }
  })();
  return { get calls() { return st.calls; }, get errors() { return st.errors; }, stop: async () => { st.running = false; await loop; pb.close(); } };
}

/** Wait `gameSeconds` of GAME time (60 updates each), polling; also stops early when `until()` is true. Wall cap. */
async function waitGame(b, gameSeconds, until) {
  const start = (await b.ok("dev_status")).fastDev.gameUpdateCount;
  const wallEnd = Date.now() + gameSeconds * 1000 * 2 + 30000; // never slower than half speed + 30 s
  for (;;) {
    if (until && (await until())) return "done";
    if (Date.now() > wallEnd) return "wall_timeout";
    // A poll that times out (the game paused for a moment at max speed) is retried; a closed connection is fatal.
    const st = await b.call("dev_status");
    if (st.error) { if (st.error.code === "closed") throw new Error("dev_status: connection closed"); await sleep(100); continue; }
    const now = st.result.fastDev.gameUpdateCount;
    if (b.sample) await b.sample(now);
    if (now - start >= gameSeconds * 60) return "elapsed";
    if (Date.now() > wallEnd) return "wall_timeout";
    await sleep(100);
  }
}

/** "steer" on an attack step with run_s: a simulated LLM (steerDecide) wakes every every_s [lo, hi] game s (or sooner
 * when wake_on: a decision is due, as a wait_for_task wake would), reads the task and state, thinks think_s [lo, hi]
 * game s while the attack runs on, then re-issues attack (a new task replaces the old at once) and/or drinks an
 * Endurance Potion (use_item cancels the attack; drink_gap: game s of no attack after it, e.g. [3, 8] = one more think
 * cycle, 0 = run_plan [use_item, attack]; drink_free: the buff is refreshed by dev_setup, the attack goes on = a re-drink
 * inside the attack task, the upper bound). Ends when the attack ends or run_s passes. */
async function steer(b, step, done) {
  const cfg = step.steer, rnd = (v) => (Array.isArray(v) ? v[0] + Math.random() * (v[1] - v[0]) : v ?? 0);
  const tick = async () => (await b.ok("dev_status")).fastDev.gameUpdateCount;
  const t0 = await tick(), mem = {}, log = [];
  let params = { ...step.params };
  const observe = async () => {
    const [task, st] = [(await b.call("get_task")).result, (await b.call("get_state")).result];
    return { t: ((await tick()) - t0) / 60, progress: task?.current?.progress ?? "", lifePct: st ? st.life / st.lifeMax : 1, sick: !!st?.buffs?.includes("Potion Sickness") };
  };
  for (;;) {
    const t = ((await tick()) - t0) / 60;
    if (t >= step.run_s) break;
    // The LLM picks wait_for_task's timeout so it wakes in time for the re-drink.
    let span = rnd(cfg.every_s ?? [20, 30]);
    if (cfg.endurance_at !== undefined && !mem.drunk) span = Math.min(span, Math.max(1, cfg.endurance_at - rnd(cfg.think_s) - t));
    const due = async () => { if (await done()) return true; const d = steerDecide(cfg, await observe(), { ...mem }, params); return !!d.params; };
    await waitGame(b, Math.min(span, step.run_s - t), cfg.wake_on ? due : done);
    if (await done()) break;
    await waitGame(b, rnd(cfg.think_s), done); // reading the wake's reply while the bot fights on
    if (await done()) break;
    const obs = await observe(), d = steerDecide(cfg, obs, mem, params);
    if (d.drink && cfg.drink_free) { await b.call("dev_setup", { keep_task: true, buffs: [{ name: "Endurance", seconds: 240 }] }); log.push(`${Math.round(obs.t)}s Endurance refreshed (no task change)`); d.drink = false; }
    if (d.drink) {
      await b.call("use_item", { item: "Endurance Potion" });
      await waitGame(b, 5, done); // use_item replaced the attack: done = the drink finished
      if (cfg.drink_gap) await waitGame(b, rnd(cfg.drink_gap));
      log.push(`${Math.round(obs.t)}s drink`);
    }
    if (d.params) { log.push(`${Math.round(obs.t)}s ${Object.entries(d.params).filter(([k, v]) => params[k] !== v).map(([k, v]) => `${k}=${v}`).join(" ")}`); params = d.params; }
    if (d.drink || d.params) {
      // Refused (e.g. not_visible after the drink gap): the LLM reads the error and tries again a think cycle later.
      let r = await b.call("attack", params);
      for (let k = 0; r.error && k < 5 && (await b.ok("get_state")).life > 0; k++) {
        log.push(`attack refused: ${r.error.code}`);
        await waitGame(b, rnd(cfg.think_s));
        r = await b.call("attack", params);
      }
      if (r.error) { log.push(`attack refused: ${r.error.code}, gave up`); break; }
    }
  }
  const fightS = Math.round(((await tick()) - t0) / 60);
  console.log(`  steer: ${log.join(", ") || "no action"} (fight ${fightS} s)`);
  return { fightS, log };
}

async function runScenario(b, sc) {
  const t0 = Date.now();
  const status = await b.ok("dev_status");
  if (!status.fastDev?.testInstance) throw new Error(`port ${b.port} is not a test instance: ${status.fastDev?.testInstanceReason}`);
  if (!status.world) throw new Error(`port ${b.port}: not in a world`);
  const a = anchorFor(status.world, sc.anchor);
  const T = (v) => translate(v, a.x, a.y);
  if (process.env.ENGINE_TRACE) b.trace = [];
  const ctl = await b.ok("request_control");
  if (ctl.driver !== "ai") throw new Error(`request_control refused: ${JSON.stringify(ctl)}`);
  await b.call("cancel_task");
  // A benchmark run may have ended in a death: wait (game time) for the respawn before building the next scene.
  for (let i = 0; i < 60 && (await b.ok("get_state")).life <= 0; i++) await waitGame(b, 1);
  // Clear the last run's items and hostiles before touching the terrain: a Guide Voodoo Doll left on a bridge the
  // terrain then removes falls into the lava and summons the Wall of Flesh into the next run (seen in benchmark 46).
  await b.call("dev_setup", { clear_items: true, clear_hostiles: true });
  // Big terrain first (any size; cut into dev_setup-sized batches), then the scene itself.
  for (const batch of terrainBatches(T(sc.terrain ?? []))) {
    const r = await b.ok("dev_setup", { place_tiles: batch });
    if (r.tilesFailed?.length) throw new Error(`terrain: dev_setup could not place: ${r.tilesFailed.join("; ")}`);
  }
  // screen: what fair vision assumes (default: this instance's window, which instance.sh copies from instance 0's config).
  const setup = await b.ok("dev_setup", T({ time: "noon", clear_hostiles: true, clear_items: true, clear_buffs: true, screen: "window", sync_jobs: false, ...sc.setup }));
  if (setup.viewTilesAcross) console.log(`  view: ${setup.viewTilesAcross} tiles across`);
  if (sc.setup?.cultist_ritual) console.log(`  ritual: ${JSON.stringify(setup.ritual)}`);
  if (setup.tilesFailed?.length) throw new Error(`dev_setup could not place: ${setup.tilesFailed.join("; ")}`);
  // secondsAgo changes between reads: a death is identified by what, where and when.
  const deathKey = (d) => `${d.text}|${d.x}|${d.y}|${d.time}`;
  const deathsBefore = ((await b.ok("get_state")).lastDeaths ?? []).map(deathKey);
  // That read drained the events of the setup: from here on every read's recent events are collected (collectRecent).
  b.recent = [];
  await waitGame(b, sc.settle_s ?? 1); // liquids settle, lighting catches up, the player lands

  // "expect.min_breath_pct" (or ENGINE_TRACE): sample breath and position while the steps run (get_state per poll):
  // the lowest breath seen, and a path trace in the trace file.
  // "expect.x_range" too: the lowest and highest x the player stood at (anchor-relative).
  const track = { minPct: 100, at: null, path: [], minX: null, maxX: null };
  if (sc.expect?.min_breath_pct !== undefined || sc.expect?.x_range || process.env.ENGINE_TRACE)
    b.sample = async (tick) => {
      const r = await b.call("get_state");
      if (r.error) return;
      const s = r.result, pct = s.breath ? (100 * s.breath.now) / s.breath.max : 100;
      if (pct < track.minPct) { track.minPct = pct; track.at = { x: s.x - a.x, y: s.y - a.y }; }
      track.minX = Math.min(track.minX ?? Infinity, s.x - a.x);
      track.maxX = Math.max(track.maxX ?? -Infinity, s.x - a.x);
      const last = track.path[track.path.length - 1];
      if (!last || last.x !== s.x - a.x || last.y !== s.y - a.y || last.b !== Math.round(pct))
        if (track.path.length < 4000) track.path.push({ t: tick, x: s.x - a.x, y: s.y - a.y, b: Math.round(pct), ...(s.boss?.[0] ? { boss: s.boss[0].life } : {}),
          ...(process.env.ENGINE_TRACE_TASK ? { task: (await b.call("get_task")).result?.current?.progress } : {}) });
    };
  let report = null, attackReport = null;
  const invBefore = sc.report || sc.bench_items ? await b.ok("get_inventory") : null;
  const itemsBefore = sc.report ? buildItemsOf(invBefore) : null;
  const notes = []; // benchmark: steps whose task didn't succeed (e.g. a shelter that failed), shown on the BENCH line
  const startUpdate = (await b.ok("dev_status")).fastDev.gameUpdateCount;
  await b.call("get_metrics", { reset: true }); // play metrics of the steps only (docs/FAST-DEV.md)
  if (sc.expect?.perf || sc.print_perf) await b.call("get_perf", { reset: true }); // game-thread ms of the steps only
  // "probe": a second, read-only client (hello role "read") calls a read method every every_s wall seconds during the
  // steps, as a call.mjs poll would next to the playing MCP server: it must neither fail nor disturb the steps.
  const probe = sc.probe ? startProbe(b.port, sc.probe, b) : null;
  try {
  for (const [i, raw] of sc.steps.entries()) {
    const step = T(raw);
    // "think_s": game seconds of nothing before the step, like an LLM thinking between two tool calls.
    if (step.think_s) await waitGame(b, step.think_s);
    if (step.await === "plan_step" || step.await === "plan_paused" || step.await === "task_done") {
      // Runner-side waits on a run_plan: until step N runs, the plan pauses, or nothing runs any more (then the
      // report is the last task's / plan's, as after a task step).
      const until = async () => {
        const r = await b.call(step.await === "task_done" ? "get_task" : "get_plan");
        if (r.error?.code === "closed") throw new Error("connection closed");
        if (r.error) return false;
        if (step.await === "task_done") return !r.result.current || r.result.current.status !== "running";
        const pl = r.result.plan;
        if (step.await === "plan_paused") return pl?.state === "paused";
        return pl?.state === "running" && pl.current === step.step && pl.steps[step.step - 1]?.status === "running";
      };
      const how = await waitGame(b, step.timeout_s ?? 60, until);
      if (how !== "done") return { failures: [`step ${i} await ${step.await}${step.step ? " " + step.step : ""}: not within ${step.timeout_s ?? 60} game s`] };
      if (step.await === "task_done") { const t = await b.ok("get_task"); report = t.current ?? t.lastFinished; }
      if (step.await === "plan_paused") { const t = await b.ok("get_task"); report = t.lastFinished; }
      continue;
    }
    if (step.await === "plan_wake") {
      // wait_for_task {wake} as the MCP server does it: get_task {wake, since} until the wake fires on the running plan
      // (e.g. steps_left:1) or nothing runs any more. since = the marks of the first poll.
      let since;
      let woke = null;
      const until = async () => {
        const r = await b.call("get_task", since ? { wake: step.wake, since } : { wake: step.wake });
        if (r.error?.code === "closed") throw new Error("connection closed");
        if (r.error) throw new Error(`get_task wake: ${r.error.code}: ${r.error.message}`);
        since ??= r.result.wake?.marks ?? undefined;
        if (r.result.wake?.early) { woke = r.result.wake.why; return true; }
        return !r.result.current || r.result.current.status !== "running";
      };
      const how = await waitGame(b, step.timeout_s ?? 60, until);
      if (how !== "done") return { failures: [`step ${i} await plan_wake ${step.wake}: not within ${step.timeout_s ?? 60} game s`] };
      if (step.expect_early && !woke) return { failures: [`step ${i} await plan_wake ${step.wake}: the plan ended before the wake fired`] };
      if (step.print_reply) console.log(`  step ${i} plan_wake ${step.wake}: ${woke ?? "task done"}`);
      continue;
    }
    if (step.await) {
      // Runner-side wait, no bridge action: e.g. until a summoned boss comes into view (it spawns off screen).
      const seen = async () => { if (step.await !== "boss_visible") return false; const r = await b.call("get_state"); if (r.error?.code === "closed") throw new Error("get_state: connection closed"); return !r.error && (r.result.boss ?? []).some((x) => x.x !== undefined); };
      const how = await waitGame(b, step.timeout_s ?? 30, seen);
      if (step.await === "time") continue; // just let the game run (a task started with "wait": false goes on)
      if (how !== "done") return { failures: [`step ${i} await ${step.await}: not within ${step.timeout_s ?? 30} game s`] };
      continue;
    }
    const r = await b.call(step.method, step.params ?? {});
    if (b.trace) b.trace.push({ wall: Date.now(), event: "step", i, method: step.method, reply: r.error ?? r.result });
    // A benchmark run that ended in a death stops here (the remaining steps can't run while dead); it is counted.
    if (r.error && sc.benchmark && ((await b.call("get_state")).result?.life ?? 1) <= 0) break;
    if (r.error) {
      if (step.expect_error && r.error.code === step.expect_error) {
        // "expect_error_contains": the refusal must also say this (a string or a list of strings).
        const want = [step.expect_error_contains ?? []].flat();
        const missing = want.filter((w) => !String(r.error.message ?? "").includes(w));
        if (step.print_reply) console.log(`  step ${i} ${step.method}: ${r.error.code}: ${r.error.message}`);
        if (missing.length) return { failures: [`step ${i} ${step.method}: error lacks ${missing.map((m) => JSON.stringify(m)).join(", ")}: ${r.error.message}`] };
        continue;
      }
      // "may_fail": a refusal is part of the scene (e.g. a bucket pour that made no Obsidian: "nothing to mine there").
      if (step.may_fail) { notes.push(`${step.method}: ${r.error.code}: ${r.error.message}`); continue; }
      return { failures: [`step ${i} ${step.method}: ${r.error.code}: ${r.error.message}`], wallS: (Date.now() - t0) / 1000 };
    }
    if (step.expect_error) return { failures: [`step ${i} ${step.method}: expected error ${step.expect_error}`] };
    // "expect_reply": check the bridge reply itself (read-only commands such as check_biome); "print_reply" shows it.
    if (step.print_reply) console.log(`  step ${i} ${step.method}: ${JSON.stringify(r.result)}`);
    if (step.expect_reply) {
      const bad = checkReply(step.expect_reply, r.result);
      if (bad.length) {
        if (!sc.benchmark) return { failures: bad.map((m) => `step ${i} ${step.method}: ${m}`), wallS: (Date.now() - t0) / 1000 };
        notes.push(`step ${i} ${step.method}: ${bad.join(", ")}`);
      }
    }
    if (step.wait === false) continue;
    // A poll that times out (the game paused for a moment at max speed) just counts as "not done yet".
    const done = async () => { const r = await b.call("get_task"); if (r.error?.code === "closed") throw new Error("get_task: connection closed"); return !r.error && (!r.result.current || r.result.current.status !== "running"); };
    if (step.run_s) {
      // Run for a fixed game time (e.g. survive a boss for 30 s), then stop the task.
      const steered = step.steer ? await steer(b, step, done) : null;
      const how = steered ? "done" : await waitGame(b, step.run_s, step.stop_when_done ? done : undefined);
      if (how === "wall_timeout") return { failures: [`step ${i} ${step.method}: wall-clock timeout`] };
      const t = await b.ok("get_task");
      report = t.current ?? t.lastFinished;
      // Steered: the last attack covers only its own stretch; time is the whole fight, damage/potions from dev_status.god.
      if (steered && report?.result) report = { ...report, result: { ...report.result, durationS: steered.fightS, damageTaken: undefined, potionsUsed: undefined } };
      await b.call("cancel_task");
      if (step.method === "attack") attackReport = report;
      // A benchmark run whose player died stops; "stop_if_succeeded": the goal of a repeated step is reached.
      if (sc.benchmark && report?.reason === "player_died") break;
      if (step.stop_if_succeeded && report?.status === "succeeded") break;
    } else {
      const how = await waitGame(b, step.timeout_s ?? 120, done);
      const t = await b.ok("get_task");
      report = t.current ?? t.lastFinished;
      if (step.method === "attack") attackReport = report;
      if (sc.benchmark && r.result?.started && report && report.status !== "succeeded") notes.push(`${report.name} ${report.status}: ${report.reason ?? ""}`);
      if (how !== "done") {
        await b.call("cancel_task");
        return { failures: [`step ${i} ${step.method}: still running after ${step.timeout_s ?? 120} game s (${report?.progress ?? ""})`], report };
      }
      // A benchmark run whose player died during a step stops there too (the rest would run on the respawned body).
      if (sc.benchmark && r.result?.started && report?.reason === "player_died") break;
      // "stop_unless_succeeded": a step the rest depends on (a bridge piece, the walk to the summon spot): if its task
      // didn't succeed the run stops here (noted on the BENCH line), e.g. never throw the doll from the wrong place.
      if (step.stop_unless_succeeded && r.result?.started && report?.status !== "succeeded") {
        notes.push(`stopped at step ${i} (${step.method} ${report?.status ?? "?"})`);
        if (!sc.benchmark) return { failures: [`step ${i} ${step.method}: ${report?.status}: ${report?.reason ?? ""}`], report };
        break;
      }
    }
  }
  } finally { b.sample = null; if (probe) await probe.stop(); }
  if (probe && (probe.errors.length || b.sock.destroyed)) return { failures: [`probe: ${probe.calls} calls, errors: ${probe.errors.slice(0, 3).join("; ")}${b.sock.destroyed ? "; the main connection was closed" : ""}`], report };
  if (probe) console.log(`  probe: ${probe.calls} ${sc.probe.method ?? "get_state"} calls by a read-only client, none failed`);
  const state = await b.ok("get_state");
  const inventory = await b.ok("get_inventory");
  const before = new Set(deathsBefore);
  const deathsAfter = (state.lastDeaths ?? []).filter((d) => !before.has(deathKey(d))).length;
  const play = (await b.call("get_metrics", { window: "session" })).result;
  const perf = sc.expect?.perf || sc.print_perf ? (await b.call("get_perf", { top: 300 })).result : null;
  const endStatus = await b.ok("dev_status");
  // "expect.god": dev_status.god counters of the run ({"burningTicks": 0, "lavaTicks": "<=5"}; reset by the setup's `god`).
  const recentEvents = b.recent; b.recent = null;
  const failures = [...check(T(sc.expect), { report, state, inventory, deathsBefore: 0, deathsAfter, recentEvents, minBreathPct: track.minPct, minBreathAt: track.at, minX: track.minX, maxX: track.maxX }), ...checkMetrics(sc.expect, play),
    ...checkPerf(sc.expect, perf), ...checkReply(sc.expect?.god ?? {}, endStatus.god ?? {}).map((m) => `god.${m}`)];
  let playLine = sc.report || sc.print_metrics || sc.expect?.metrics || sc.expect?.no_flags ? formatPlay(play) : "";
  if (perf) playLine += `${playLine ? "\n  " : ""}perf: ${formatPerf(perf, [].concat(sc.print_perf && sc.print_perf !== true ? sc.print_perf : ["task:", "update.total", "update.jit"]))}`;
  const gameS = (endStatus.fastDev.gameUpdateCount - startUpdate) / 60;
  // Benchmarks ("report": true): what god mode counted and the bosses' life left (docs/FAST-DEV.md).
  const metrics = sc.report ? { ...metricsOf(endStatus.god, state.boss), task: report ? `${report.name} ${report.status}${report.reason ? `: ${report.reason}` : ""}` : undefined,
    used: itemsBefore ? ((after) => ({ platforms: itemsBefore.platforms - after.platforms, blocks: itemsBefore.blocks - after.blocks }))(buildItemsOf(inventory)) : undefined } : undefined;
  // ENGINE_TRACE=<dir>: every bridge event of the run plus the death and the last hits, one JSON file per run (debugging).
  if (b.trace) {
    const dir = process.env.ENGINE_TRACE;
    fs.mkdirSync(dir, { recursive: true });
    const name = `${(sc.label ?? sc.name).replace(/[^a-z0-9]+/gi, "-").slice(0, 60)}-${Date.now()}.json`;
    fs.writeFileSync(path.join(dir, name), JSON.stringify({ name: sc.name, label: sc.label, deathsAfter, at: { x: state.x - a.x, y: state.y - a.y },
      lastDeaths: state.lastDeaths, god: endStatus.god, report, anchor: a, minBreathPct: track.minPct, minBreathAt: track.at, path: track.path, events: b.trace }, null, 1));
    b.trace = [];
  }
  if (sc.report && endStatus.god?.on) await b.call("dev_setup", { god: false });
  await b.call("cancel_task");
  // no_spawns, hardmode, invasion and the downed flags are per-scenario settings: never let them leak into the next scenario.
  await b.call("dev_setup", { clear_hostiles: true, ...(sc.setup?.no_spawns ? { no_spawns: false } : {}),
    ...(sc.setup?.hardmode ? { hardmode: false } : {}), ...(sc.setup?.invasion ? { invasion: "none" } : {}),
    ...(sc.setup?.downed_plantera ? { downed_plantera: false } : {}), ...(sc.setup?.downed_golem ? { downed_golem: false } : {}),
    ...(sc.setup?.downed ? { downed: Object.fromEntries(Object.keys(sc.setup.downed).map((k) => [k, false])) } : {}),
    ...(sc.setup?.lunar_event || sc.setup?.pillar_shields ? { lunar_event: false } : {}) });
  return { failures, report, wallS: (Date.now() - t0) / 1000, gameS, at: { x: state.x, y: state.y }, metrics, playLine,
    bench: sc.benchmark ? { ...benchRow(sc.label, { report: sc.bench_from_attack && attackReport ? attackReport : report, state, deathsBefore: 0, deathsAfter, gameS, god: endStatus.god,
      items: sc.bench_items ? itemGains(sc.bench_items, invBefore, inventory) : undefined, invasion: !!sc.setup?.invasion && sc.setup.invasion !== "none", allKills: !!sc.bench_all_kills }), notes } : undefined };
}

const files = argv.length ? argv : fs.readdirSync(path.join(HERE, "scenarios")).filter((f) => f.endsWith(".json")).sort().map((f) => path.join(HERE, "scenarios", f));
const scenarios = files.map((f) => ({ file: f, ...JSON.parse(fs.readFileSync(f, "utf8")) }));
for (const s of scenarios) { const p = validate(s); if (p.length) { console.error(`${s.file}: ${p.join("; ")}`); process.exit(2); } }

// Benchmark scenarios expand into one run per variant × repeat; --filter matches the file, the name or a variant label.
// Summary rows are keyed by scenario + variant, so equal labels in different scenarios stay apart.
const queue = scenarios
  .flatMap((s) => expandRuns(s).map((r) => ({ ...r.scenario, label: r.label === s.name ? s.name : r.label ? `${s.name} / ${r.label}` : null,
    name: r.label ? `${s.name} [${r.label} #${r.rep}]` : s.name })))
  .filter((s) => !filter || s.name.includes(filter) || s.file.includes(filter));
const results = [];
// Hard deadline for the whole run: nothing may hang a session.
const totalCap = queue.reduce((n, s) => n + (s.steps.reduce((m, st) => m + (st.run_s ?? st.timeout_s ?? 120), 0) * 2 + 60), 0) * 1000;
setTimeout(() => { console.log("ERROR engine-test: overall deadline passed"); process.exit(3); }, totalCap).unref();

await Promise.all(ports.map(async (port) => {
  let b = new Bridge(port);
  try { await b.connect(); } catch (e) { console.log(`port ${port}: ${e.message ?? e} (its scenarios go to the other ports)`); return; }
  try {
    while (queue.length) {
      const sc = queue.shift();
      let r;
      try { r = await runScenario(b, sc); } catch (e) { r = { failures: [String(e.message ?? e)] }; }
      if (b.trace?.length) {
        // A run that failed before its end (the trace is written there): dump what it saw.
        const st = (await b.call("get_state")).result;
        fs.mkdirSync(process.env.ENGINE_TRACE, { recursive: true });
        fs.writeFileSync(path.join(process.env.ENGINE_TRACE, `FAILED-${(sc.label ?? sc.name).replace(/[^a-z0-9]+/gi, "-").slice(0, 50)}-${Date.now()}.json`),
          JSON.stringify({ name: sc.name, label: sc.label, failures: r.failures, state: st, events: b.trace }, null, 1));
        b.trace = [];
      }
      if (sc.benchmark && r.bench) r.failures = []; // benchmarks measure; they don't pass or fail
      if (b.sock.destroyed) {
        // The bridge serves one client: another connection (call.mjs, instance.sh status) drops ours. That scenario
        // failed; reconnect for the next one.
        b.close();
        b = new Bridge(port);
        try { await b.connect(); } catch (e) { console.log(`port ${port}: reconnect failed: ${e.message ?? e}`); results.push({ name: sc.name, port, ...r }); return; }
      }
      results.push({ name: sc.name, port, ...r });
      if (!asJson && r.bench) console.log(`BENCH ${sc.name}: ${r.bench.killed ? "killed" : r.bench.bossLeftPct != null ? `boss ${r.bench.bossLeftPct}% left` : "no boss"}${r.bench.died ? ", DIED" : ""}, ${r.bench.timeS ?? "?"} s, damage ${r.bench.damage}${r.bench.hits != null ? ` (${r.bench.hits} hits)` : ""}${r.bench.life != null ? `, life ${r.bench.life}` : ""}, potions ${r.bench.potions}, dodges ${r.bench.dodges}${r.bench.kills != null ? `, kills ${r.bench.kills}` : ""}${r.bench.damageDealt != null ? `, dealt ${r.bench.damageDealt}` : ""}${r.bench.uptime != null ? `, uptime ${(r.bench.uptime * 100).toFixed(0)}%` : ""}${r.bench.arrowHits ? `, arrow hits ${r.bench.arrowHits}` : ""}${r.bench.travelled != null ? `, travelled ${r.bench.travelled} tiles` : ""}${r.bench.outOfSightS != null ? `, out of sight ${r.bench.outOfSightS} s` : ""}${r.bench.ammoLeft != null ? `, ammo left ${r.bench.ammoLeft}` : ""}${r.bench.enragedS ? `, ENRAGED ${r.bench.enragedS} s` : ""}${r.bench.shieldLeft != null ? `, shield ${r.bench.shieldLeft} kills left` : ""}${r.bench.invasionLeftPct != null ? `, invasion ${r.bench.invasionLeftPct}% left` : ""}${r.bench.invasionLeftPct != null ? `, invasion ${r.bench.invasionLeftPct}% left` : ""}${r.bench.items ? `, gained ${Object.entries(r.bench.items).map(([n, v]) => `${v} ${n}`).join(", ")}` : ""}${r.bench.hitsBy ? ` [hit by: ${r.bench.hitsBy}]` : ""}${r.bench.damageBy ? ` [damage by: ${r.bench.damageBy}]` : ""}${r.bench.underFire ? ` [under fire: ${r.bench.underFire}]` : ""}${r.bench.killTimes ? ` [seen→dead: ${r.bench.killTimes}]` : ""}${r.bench.shotsNear ? ` [shots hit/near: ${r.bench.shotsNear}]` : ""}${r.bench.lavaEntries ? ` [lava entries ${r.bench.lavaEntries}]` : ""}${r.bench.projKinds ? ` [projectiles: ${r.bench.projKinds}]` : ""}${r.bench.hitCtx ? ` [hits while: ${r.bench.hitCtx}]` : ""}${r.bench.arrows ? ` [arrows: ${r.bench.arrows}]` : ""}${r.bench.notes?.length ? ` {${r.bench.notes.join("; ")}}` : ""}${r.bench.reason ? ` (${r.bench.reason})` : ""}${r.metrics ? "\n  metrics: " + formatMetrics(r.metrics) : ""}${r.playLine ? "\n  play: " + r.playLine : ""}`);
      if (!asJson && r.bench && sc.print_result && r.report?.result) console.log(`  result: ${JSON.stringify(r.report.result)}`);
      else if (!asJson) console.log(`${r.failures.length ? "FAIL" : "PASS"} ${sc.name} (port ${port}, ${r.wallS?.toFixed(1) ?? "?"} s wall, ${r.gameS?.toFixed(1) ?? "?"} s game)${r.failures.length ? "\n  - " + r.failures.join("\n  - ") : ""}${r.metrics ? "\n  metrics: " + formatMetrics(r.metrics) : ""}${sc.print_result && r.report?.result ? "\n  result: " + JSON.stringify(r.report.result) : ""}${r.playLine ? "\n  play: " + r.playLine : ""}`);
    }
  } finally { b.close(); }
}));

for (const s of queue) results.push({ name: s.name, failures: ["not run: no instance reachable"] });
const failed = results.filter((r) => r.failures.length);
const benchRows = results.filter((r) => r.bench).map((r) => r.bench);
const benchSummary = benchRows.length ? summarize(benchRows) : null;
if (benchSummary && !asJson) console.log("\n" + summaryTable(benchSummary) + "\n");
if (asJson) console.log(JSON.stringify({ passed: results.length - failed.length, failed: failed.length, results, benchSummary }, null, 2));
else console.log(`engine-test: ${results.length - failed.length} passed, ${failed.length} failed`);
process.exit(failed.length ? 1 : 0);
