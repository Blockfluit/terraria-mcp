// Pure helpers of the engine test runner (run.mjs): coordinate translation, expectation checks. Tested by lib.test.mjs.

const X_KEYS = new Set(["x", "x1", "x2", "x_min", "x_max"]); // x_min..y_max: explore bounds
const Y_KEYS = new Set(["y", "y1", "y2", "to_y", "from_y", "y_min", "y_max"]);

/** Deep copy of `v` with every numeric x/x1/x2 shifted by ax and y/y1/y2 by ay (scenario coords are anchor-relative). */
export function translate(v, ax, ay) {
  if (Array.isArray(v)) return v.map((e) => translate(e, ax, ay));
  if (v && typeof v === "object") {
    const out = {};
    for (const [k, e] of Object.entries(v)) {
      if (typeof e === "number" && X_KEYS.has(k)) out[k] = e + ax;
      else if (typeof e === "number" && Y_KEYS.has(k)) out[k] = e + ay;
      else out[k] = translate(e, ax, ay);
    }
    return out;
  }
  return v;
}

/** The anchor (absolute tile of scenario (0,0)): above the spawn's sky, clear of terrain, below the space layer. */
export function anchorFor(world, anchor = {}) {
  const dx = anchor.dx ?? 300;
  // below_surface: N tiles under the surface layer's bottom (underground biomes, e.g. a Queen Bee fight that must not
  // enrage); the scenario clears its own box, so the terrain there doesn't matter.
  // above_bottom: N tiles above the world's bottom row (the Underworld: the Wall of Flesh only spawns there).
  const y = anchor.y ?? (anchor.above_bottom !== undefined ? Math.round(world.maxTilesY - anchor.above_bottom)
    : anchor.below_surface !== undefined ? Math.round(world.worldSurface + anchor.below_surface)
    : Math.round(world.worldSurface * 0.45));
  return { x: world.spawnX + dx, y };
}

/** Total stack of items named `name` (case-insensitive) across every slot list of a get_inventory result. */
export function countItem(inv, name) {
  const want = name.toLowerCase();
  let n = 0;
  for (const v of Object.values(inv ?? {})) {
    if (!Array.isArray(v)) continue;
    for (const s of v) if (s && typeof s.name === "string" && s.name.toLowerCase() === want) n += s.stack ?? 1;
  }
  return n;
}

/** Name of the item in inventory slot `slot` of a get_inventory result, or undefined when empty. */
export function slotItem(inv, slot) {
  for (const v of Object.values(inv ?? {})) {
    if (!Array.isArray(v)) continue;
    for (const s of v) if (s && s.slot === slot && typeof s.name === "string") return s.name;
  }
  return undefined;
}

/** Build items a walk can place, from a get_inventory result: {platforms (any "... Platform"), blocks (the cheap blocks
 * walks build with: dirt, mud, stone, ash, clay, wood)}. A report scenario's metrics show how many it used. */
export function buildItemsOf(inv) {
  const blocks = ["dirt block", "mud block", "stone block", "ash block", "clay block", "wood"];
  let platforms = 0, b = 0;
  for (const v of Object.values(inv ?? {})) {
    if (!Array.isArray(v)) continue;
    for (const s of v) {
      if (!s || typeof s.name !== "string") continue;
      const n = s.name.toLowerCase();
      if (n.endsWith(" platform")) platforms += s.stack ?? 1;
      else if (blocks.includes(n)) b += s.stack ?? 1;
    }
  }
  return { platforms, blocks: b };
}

/** ">=1", "<=0", "==3", ">2", "<5" or a bare number (= equality) against n. */
export function compare(spec, n) {
  if (typeof spec === "number") return n === spec;
  const m = /^\s*(>=|<=|==|>|<)?\s*(-?\d+(?:\.\d+)?)\s*$/.exec(String(spec));
  if (!m) throw new Error(`bad comparison '${spec}'`);
  const v = Number(m[2]);
  switch (m[1] ?? "==") {
    case ">=": return n >= v;
    case "<=": return n <= v;
    case ">": return n > v;
    case "<": return n < v;
    default: return n === v;
  }
}

/**
 * Failures of a step's `expect_reply` against the bridge reply: keys are dotted paths ("arena.allEnough",
 * "here.jungleTiles"); a boolean or string spec must be equal, a number or comparison string (">=140") is compared.
 */
export function checkReply(expect = {}, reply) {
  const f = [];
  for (const [path, spec] of Object.entries(expect)) {
    const v = path.split(".").reduce((o, k) => (o == null ? undefined : o[k]), reply);
    // null: the field must be null or absent (e.g. inspect's tile: nothing there).
    const ok = spec === null ? v == null : typeof spec === "boolean" || (typeof spec === "string" && !/^\s*(>=|<=|==|>|<)?\s*-?\d/.test(spec))
      ? v === spec
      : typeof v === "number" && compare(spec, v);
    if (!ok) f.push(`${path} = ${JSON.stringify(v)}, expected ${spec}`);
  }
  return f;
}

/**
 * Recent events are drained by every get_state / observe reply (any client's): append the ones a reply carries to
 * `list`, so a scenario's recent_contains / recent_excludes see every event of the run, not only the final read's.
 */
export function collectRecent(list, method, result) {
  if (!list || (method !== "get_state" && method !== "observe")) return list;
  for (const e of result?.recentEvents ?? []) list.push(e);
  return list;
}

/**
 * Failures (strings) of `expect` against what the run saw: {report (last waited task's report), state (get_state),
 * inventory (get_inventory), deathsBefore, deathsAfter, recentEvents (every read's, collectRecent)}. Empty = pass. All coordinates already absolute.
 */
export function check(expect = {}, seen) {
  const f = [];
  const { report, state, inventory } = seen;
  if (expect.task !== undefined) {
    const st = report?.status ?? "none";
    if (st !== expect.task) f.push(`task ${report?.name ?? "?"} ${st}${report?.reason ? ` (${report.reason})` : ""}, expected ${expect.task}`);
  }
  for (const [key, spec] of Object.entries(expect.result ?? {})) {
    // result: {field: comparison} on the last task's report.result, e.g. {"placed": ">=58", "platformsUsed": "<=3"}.
    // A dotted key walks into the result ("hazards.length": ">=2" = the list's length; a missing list is length 0).
    let v = key.split(".").reduce((o, k) => (o == null ? undefined : o[k]), report?.result);
    if (v === undefined && key.endsWith(".length")) v = 0;
    // A boolean spec must be equal (e.g. dig_shaft's "reached": true); a text field must contain the spec (e.g.
    // "used.0.detail": "poured: no"); anything else is a numeric comparison.
    // null: the field must be missing or null (e.g. move_to's "webShots": null, no shot fired).
    const ok = spec === null ? v == null
      : typeof spec === "boolean" ? v === spec
      : typeof v === "string" ? typeof spec === "string" && v.includes(spec)
      : typeof v === "number" && compare(spec, v);
    if (!ok) f.push(`result.${key} = ${v ?? "missing"}, expected ${spec}`);
  }
  if (expect.plan_steps) {
    // plan_steps: ["done:move_to", "skipped:mine", ...] = each step's status:method in a run_plan report's result.
    const got = (report?.result?.steps ?? []).map((st) => `${st.status}:${st.method}`);
    if (JSON.stringify(got) !== JSON.stringify(expect.plan_steps)) f.push(`plan steps ${JSON.stringify(got)}, expected ${JSON.stringify(expect.plan_steps)}`);
  }
  for (const [k, spec] of Object.entries(expect.plan_gaps ?? {})) {
    // plan_gaps: {"3": "<=0.2"} = game seconds between plan step 3's end and step 4's start (the queue running dry).
    const gap = planGapAfter(report?.result?.steps ?? [], Number(k));
    if (gap === undefined || !compare(spec, gap)) f.push(`plan gap after step ${k} = ${gap ?? "unknown (a step didn't run)"} s, expected ${spec}`);
  }
  if (expect.reason_contains !== undefined && !(report?.reason ?? "").includes(expect.reason_contains))
    f.push(`reason '${report?.reason ?? ""}' does not contain '${expect.reason_contains}'`);
  // breath_full: the scenario ended with the player breathing (get_state.breath only shows while below max).
  if (expect.breath_full && state.breath && state.breath.now < state.breath.max)
    f.push(`breath ${state.breath.now}/${state.breath.max} at the end (head under water?), expected full`);
  // min_breath_pct: the lowest breath sampled while the steps ran (runner polls get_state), e.g. ">=40".
  if (expect.min_breath_pct !== undefined && !compare(expect.min_breath_pct, seen.minBreathPct ?? 100))
    f.push(`breath fell to ${Math.round(seen.minBreathPct)}%${seen.minBreathAt ? ` at (${seen.minBreathAt.x},${seen.minBreathAt.y}) (anchor-relative)` : ""}, expected ${expect.min_breath_pct}`);
  if (expect.near) {
    // tol_x / tol_y: separate tolerances (e.g. "stayed on this side" whatever the depth).
    const { x, y, tol = 1, tol_x = tol, tol_y = tol } = expect.near;
    const dx = Math.abs(state.x - x), dy = Math.abs(state.y - y);
    if (dx > tol_x || dy > tol_y)
      f.push(`player at (${state.x},${state.y}), expected within ${tol_x === tol_y ? tol_x : `${tol_x} x / ${tol_y} y`} of (${x},${y})`);
  }
  // x_range: {min?, max?}: the x the player stood at while the steps ran stayed within (sampled about every 2 game s).
  if (expect.x_range && seen.maxX != null) {
    const { min = -Infinity, max = Infinity } = expect.x_range;
    if (seen.minX < min || seen.maxX > max) f.push(`player stood at x ${seen.minX}..${seen.maxX}, expected within ${min}..${max}`);
  }
  if (expect.moved) {
    // moved: {x, y, min}: the player ended at least `min` tiles (Chebyshev) from (x, y), e.g. out of a shelter.
    const { x, y, min = 1 } = expect.moved;
    const d = Math.max(Math.abs(state.x - x), Math.abs(state.y - y));
    if (d < min) f.push(`player at (${state.x},${state.y}), only ${d} tile(s) from (${x},${y}); expected >= ${min}`);
  }
  // The recent events of the whole run: every get_state / observe read drains them, so the runner collects each read's
  // (collectRecent) into seen.recentEvents; without that list only the final read's are known.
  const recent = seen.recentEvents ?? state.recentEvents ?? [];
  for (const want of [].concat(expect.recent_contains ?? [])) {
    // recent_contains: text one of the run's LLM-visible recent events includes.
    const ev = recent;
    if (!ev.some((e) => String(e).includes(want))) f.push(`no recent event containing '${want}' (got: ${ev.join(" / ") || "none"})`);
  }
  for (const not of [].concat(expect.recent_excludes ?? [])) {
    // recent_excludes: text no LLM-visible recent event may include (a reflex that must not have fired).
    const hit = recent.find((e) => String(e).includes(not));
    if (hit !== undefined) f.push(`recent event '${hit}' contains '${not}'`);
  }
  if (expect.alive && (state.life <= 0 || seen.deathsAfter > seen.deathsBefore))
    f.push(`the player died (${seen.deathsAfter - seen.deathsBefore} death(s), life ${state.life})`);
  if (expect.life_min !== undefined && state.life < expect.life_min) f.push(`life ${state.life} < ${expect.life_min}`);
  // life_below: a control scenario that must hurt (a trap that fires when stepped on).
  if (expect.life_below !== undefined && state.life >= expect.life_below) f.push(`life ${state.life} >= ${expect.life_below} (expected to be hurt)`);
  if (expect.buff && !(state.buffs ?? []).some((b) => b.toLowerCase() === expect.buff.toLowerCase()))
    f.push(`no buff '${expect.buff}' (buffs: ${(state.buffs ?? []).join(", ") || "none"})`);
  // slots: {"0": "Nightmare Pickaxe"}: the item in that inventory slot (hotbar 0-9, main 10-49), null = empty.
  for (const [slot, want] of Object.entries(expect.slots ?? {})) {
    const got = slotItem(inventory, Number(slot));
    if ((got ?? null) !== want) f.push(`slot ${slot}: ${got ?? "empty"}, expected ${want ?? "empty"}`);
  }
  // free_slots: comparison on get_inventory's freeSlots (empty main slots 0-49), e.g. ">=5".
  if (expect.free_slots !== undefined && !compare(expect.free_slots, inventory?.freeSlots))
    f.push(`free slots ${inventory?.freeSlots}, expected ${expect.free_slots}`);
  for (const [name, spec] of Object.entries(expect.inventory ?? {})) {
    const n = countItem(inventory, name);
    if (!compare(spec, n)) f.push(`inventory ${name}: ${n}, expected ${spec}`);
  }
  return f;
}

/** Validate a scenario file's shape; returns a list of problems. */
/**
 * Big terrain (a scenario's `terrain`: place_tiles entries, any size) as dev_setup place_tiles batches of at most
 * `max` tiles each (dev_setup's limit is 40 000): entries bigger than that are cut into bands of rows, in order.
 */
export function terrainBatches(entries, max = 40000) {
  const pieces = [];
  for (const e of entries ?? []) {
    const x1 = Math.min(e.x1 ?? e.x, e.x2 ?? e.x1 ?? e.x), x2 = Math.max(e.x1 ?? e.x, e.x2 ?? e.x1 ?? e.x);
    const y1 = Math.min(e.y1 ?? e.y, e.y2 ?? e.y1 ?? e.y), y2 = Math.max(e.y1 ?? e.y, e.y2 ?? e.y1 ?? e.y);
    const w = x2 - x1 + 1, rows = Math.max(1, Math.floor(max / w));
    if (w * (y2 - y1 + 1) <= max) { pieces.push({ e, n: w * (y2 - y1 + 1) }); continue; }
    if (w > max) throw new Error(`terrain entry ${w} tiles wide: wider than ${max}`);
    for (let y = y1; y <= y2; y += rows) {
      const { x, y: _y, ...rest } = e;
      pieces.push({ e: { ...rest, x1, x2, y1: y, y2: Math.min(y2, y + rows - 1) }, n: w * (Math.min(y2, y + rows - 1) - y + 1) });
    }
  }
  const batches = [];
  let cur = [], n = 0;
  for (const p of pieces) {
    if (n + p.n > max && cur.length) { batches.push(cur); cur = []; n = 0; }
    cur.push(p.e);
    n += p.n;
  }
  if (cur.length) batches.push(cur);
  return batches;
}

export function validate(sc) {
  const p = [];
  if (!sc || typeof sc !== "object") return ["not an object"];
  if (typeof sc.name !== "string" || !sc.name) p.push("name missing");
  if (!sc.setup || typeof sc.setup !== "object") p.push("setup missing");
  if (!Array.isArray(sc.steps) || sc.steps.length === 0) p.push("steps missing");
  else
    sc.steps.forEach((s, i) => {
      if (s.await !== undefined) {
        if (!["boss_visible", "plan_step", "plan_paused", "task_done", "plan_wake", "time"].includes(s.await)) p.push(`steps[${i}].await must be boss_visible, plan_step, plan_paused, task_done, plan_wake or time`);
        if (s.await === "plan_wake" && typeof s.wake !== "string") p.push(`steps[${i}].wake (e.g. "steps_left:1") missing`);
        if (s.await === "plan_step" && !(Number.isInteger(s.step) && s.step >= 1)) p.push(`steps[${i}].step (plan step number) missing`);
      } else if (typeof s.method !== "string") p.push(`steps[${i}].method missing`);
      if (s.run_s !== undefined && !(s.run_s > 0)) p.push(`steps[${i}].run_s must be > 0`);
      if (s.think_s !== undefined && !(s.think_s > 0)) p.push(`steps[${i}].think_s must be > 0`);
    });
  if (!sc.expect || typeof sc.expect !== "object") p.push("expect missing");
  if (sc.terrain !== undefined && !Array.isArray(sc.terrain)) p.push("terrain must be a list of place_tiles entries");
  if (sc.bench_items !== undefined && !(Array.isArray(sc.bench_items) && sc.bench_items.every((n) => typeof n === "string"))) p.push("bench_items must be a list of item names");
  const st = sc.benchmark?.step;
  if (st !== undefined && !(Number.isInteger(st) && st >= 0 && st < (sc.steps?.length ?? 0))) p.push("benchmark.step out of range");
  return p;
}

/**
 * Game seconds between plan step k's end and step k+1's start, from the plan view's steps ({at, seconds}); undefined
 * when either step didn't run. Rounded to 0.1 s like the view.
 */
export function planGapAfter(steps, k) {
  const a = steps[k - 1], b = steps[k];
  if (a?.at == null || a?.seconds == null || b?.at == null) return undefined;
  return Math.round((b.at - (a.at + a.seconds)) * 10) / 10;
}

/**
 * Failures of `expect.metrics` / `expect.no_flags` against get_metrics (window session, reset when the steps began):
 * metrics keys are "kind.field" ("move_to.slowPct", "attack.uptimePct", "total.deadSwings") or "gaps.<path>" ("gaps.plan.count",
 * "gaps.chained"); a counter missing from the
 * reply is 0 (zero counters are left out). no_flags: substrings no flag may contain ("cobwebs", "half speed").
 */
export function checkMetrics(expect = {}, play) {
  const f = [];
  if (!expect.metrics && !expect.no_flags) return f;
  if (!play) return ["get_metrics: no reply (an older mod build?)"];
  for (const [key, spec] of Object.entries(expect.metrics ?? {})) {
    const dot = key.indexOf(".");
    const kind = key.slice(0, dot), field = key.slice(dot + 1);
    // "gaps.plan.count" / "gaps.task.medianS" / "gaps.chained": the gap stats (a dotted path into play.gaps).
    const v = kind === "gaps" ? (field.split(".").reduce((o, k) => (o == null ? undefined : o[k]), play.gaps) ?? 0)
      : ((kind === "total" ? play.total : play.kinds?.[kind])?.[field] ?? 0);
    if (!compare(spec, v)) f.push(`metrics ${key} = ${v}, expected ${spec}`);
  }
  for (const s of [].concat(expect.no_flags ?? [])) {
    const hit = (play.flags ?? []).find((x) => x.includes(s));
    if (hit) f.push(`metrics flag: ${hit}`);
  }
  return f;
}

/**
 * Failures of `expect.perf` against get_perf (reset when the steps began): keys "name.field" with field one of maxMs,
 * avgMs, slow (measurements over 8 ms), count, e.g. {"task:explore_caves.maxMs": "<16", "task:explore_caves.slow": "<=2"}.
 * A name that never ran counts as 0. Game-thread milliseconds: the first run after a mod (re)load includes JIT.
 */
export function checkPerf(expect = {}, perf) {
  const f = [];
  if (!expect.perf) return f;
  if (!perf?.rows) return ["get_perf: no reply (an older mod build?)"];
  for (const [key, spec] of Object.entries(expect.perf)) {
    const dot = key.lastIndexOf(".");
    const name = key.slice(0, dot), field = key.slice(dot + 1);
    const v = perf.rows.find((r) => r.name === name)?.[field] ?? 0;
    if (!compare(spec, v)) f.push(`perf ${key} = ${v}, expected ${spec}`);
  }
  return f;
}

/** One line of get_perf rows whose name starts with one of `prefixes`: "name max/avg ms xcount (slow n)", worst first. */
export function formatPerf(perf, prefixes) {
  if (!perf?.rows) return "";
  return perf.rows.filter((r) => prefixes.some((p) => r.name.startsWith(p)))
    .map((r) => `${r.name} max ${r.maxMs.toFixed(1)} avg ${r.avgMs.toFixed(2)} x${r.count}${r.slow ? ` (slow ${r.slow})` : ""}`).join("; ");
}

/** One line of play metrics for a run: the flags, then per kind the headline numbers. */
export function formatPlay(play) {
  if (!play) return "";
  const parts = [];
  for (const [k, v] of Object.entries(play.kinds ?? {})) {
    const bits = [`${v.seconds ?? 0}s`];
    for (const [f, label] of [["slowPct", "slow%"], ["stops", "stops"], ["stopsPerMin", "stops/min"], ["webTicks", "web"], ["overshoots", "overshoots"], ["airTicks", "air"], ["airFlips", "airFlips"], ["airBumps", "airBumps"], ["replans", "replans"], ["routeSwitches", "switches"],
      ["oscillations", "osc"],
      ["walkPerRoute", "walk/route"], ["uptimePct", "uptime%"], ["dodgeNoAttackPct", "dodgeNoAtk%"], ["dodges", "dodges"], ["hits", "hits"], ["shaftHits", "shaftHits"],
      ["deadSwings", "deadSwings"], ["stillPct", "still%"]])
      if (v[f] !== undefined && v[f] !== 0) bits.push(`${label} ${v[f]}`);
    parts.push(`${k} ${bits.join(" ")}`);
  }
  // Gaps (no task between a plan's / a task's end and the next task start) only when there were any.
  const g = play.gaps;
  const gap = (n, x) => (x?.count ? `${n} ${x.count} (median ${x.medianS} s, total ${x.totalS} s)` : "");
  const gaps = g ? [gap("plan", g.plan), gap("task", g.task), g.chained ? `chained ${g.chained}` : ""].filter(Boolean).join(", ") : "";
  if (gaps) parts.push(`gaps: ${gaps}`);
  return `${parts.join("; ")}${play.flags?.length ? `
  flags: ${play.flags.join(" | ")}` : ""}`;
}

/** Benchmark numbers of a "report" scenario: dev_status.god counters and get_state's bosses (life left of each). */
export function metricsOf(god, bosses) {
  const m = {};
  if (god) Object.assign(m, { hits: god.hits, damageTaken: god.damageTaken, worstHit: god.worstHit, deathsPrevented: god.deathsPrevented, bossDamageDealt: god.bossDamageDealt, seconds: god.seconds, hitsBy: god.hitsBy || undefined,
    burningTicks: god.burningTicks, onFireTicks: god.onFireTicks, lavaTicks: god.lavaTicks });
  m.bosses = (bosses ?? []).map((b) => ({ name: b.name, life: b.life, lifeMax: b.lifeMax, ...(b.segments ? { segments: b.segments } : {}) }));
  return m;
}

export function formatMetrics(m) {
  const parts = [];
  if (m.hits !== undefined) parts.push(`hits ${m.hits}, damage taken ${m.damageTaken} (worst ${m.worstHit}), deaths prevented ${m.deathsPrevented}, boss damage dealt ${m.bossDamageDealt} in ${m.seconds} s${m.hitsBy ? ` [hit by: ${m.hitsBy}]` : ""}`);
  if (m.burningTicks || m.onFireTicks || m.lavaTicks) parts.push(`burning ${m.burningTicks ?? 0} ticks, on fire ${m.onFireTicks ?? 0}, in lava ${m.lavaTicks ?? 0}`);
  if (m.task) parts.push(`last task: ${m.task}`);
  if (m.used) parts.push(`used ${m.used.platforms} platforms, ${m.used.blocks} blocks`);
  parts.push(m.bosses.length ? "bosses left: " + m.bosses.map((b) => `${b.name} ${b.life}/${b.lifeMax}${b.segments ? ` (${b.segments} segments)` : ""}`).join(", ") : "no boss alive");
  return parts.join("; ");
}

/** Identity of a get_state.lastDeaths entry across calls: everything but secondsAgo (which grows between calls, so a
 * death seen before the scenario counted as a new one). */
export function deathKey(d) {
  const { secondsAgo, ...rest } = d ?? {};
  return JSON.stringify(rest);
}

/**
 * Benchmark scenarios (`"benchmark": {"repeat": N, "step"?: i, "variants": [{"label", "params"?, "setup"?}]}`): one
 * run per variant × repeat. A variant's `params` are merged into every attack step's params (or only into steps[i]
 * when `step` is given), its `setup` into the setup (shallow); its `anchor` / `terrain` replace the scenario's (arenas
 * compared on one fight). Without variants: one variant labelled with the scenario
 * name. Non-benchmark scenarios: [one run].
 */
export function expandRuns(sc) {
  if (!sc.benchmark) return [{ label: null, scenario: sc }];
  const repeat = Math.max(1, sc.benchmark.repeat ?? 1);
  const variants = sc.benchmark.variants?.length ? sc.benchmark.variants : [{ label: sc.name }];
  const at = sc.benchmark.step;
  const into = (s, i) => (at === undefined ? s.method === "attack" : i === at);
  const runs = [];
  for (const v of variants)
    for (let r = 0; r < repeat; r++)
      runs.push({
        label: v.label ?? JSON.stringify(v.params ?? {}),
        rep: r + 1,
        scenario: {
          ...sc,
          ...(v.anchor ? { anchor: v.anchor } : {}),
          ...(v.terrain ? { terrain: v.terrain } : {}),
          setup: { ...sc.setup, ...(v.setup ?? {}) },
          // A variant's own "steps" replace the scenario's (whole strategies compared on one scene); "pre_steps" run
          // before them (e.g. the scene's own set-up actions such as use_bed, shared by every variant).
          steps: [...(sc.pre_steps ?? []), ...(v.steps ?? sc.steps).map((s, i) => (into(s, i) ? { ...s, params: { ...(s.params ?? {}), ...(v.params ?? {}) } } : s))],
        },
      });
  return runs;
}

/** One benchmark row from what a run saw: the attack report's result, deaths, life at the end. Without an attack
 * report (e.g. a `wait` scenario: its report covers only the last step) damage and potions come from dev_status.god's counters (`seen.god`), which count
 * with god mode off too (reset by dev_setup `god`). */
export function benchRow(label, seen) {
  const r = seen.report?.name && seen.report.name !== "attack" ? {} : (seen.report?.result ?? {});
  const g = seen.god ?? {};
  const died = seen.deathsAfter > seen.deathsBefore;
  return {
    label,
    killed: !!r.bossKilled,
    died,
    timeS: r.durationS ?? seen.gameS ?? null,
    damage: r.damageTaken ?? g.damageTaken ?? null,
    potions: r.potionsUsed ?? g.potionsUsed ?? 0,
    hits: g.hits ?? null,
    // An invasion run spans many attack/wait steps: the whole run's kills (god's counter), not the last attack's.
    // bench_all_kills: every kill the player made (god's counter), not only the attack's own targets.
    kills: seen.invasion || seen.allKills ? (g.kills ?? r.killed ?? null) : (r.killed ?? g.kills ?? null),
    hitsBy: g.hitsBy ?? null,
    damageBy: g.damageBy ?? null,
    // dev_status.god (test instances): "Fire Imp 3 x 4.2 s +1 alive" (seen → dead per type), "Burning Sphere 5/12"
    // (hit / came within 4 tiles), times the body went into lava.
    killTimes: g.killTimes ?? null,
    shotsNear: g.shotsNear ?? null,
    lavaEntries: g.lavaEntries ?? null,
    projKinds: g.projKinds ?? null,
    hitCtx: g.hitCtx ?? null,
    // dev_status.god: damage dealt to every NPC, and the weapon uptime (share of hittable ticks with the weapon in use).
    damageDealt: g.damageDealt ?? null,
    uptime: g.uptime ?? null,
    arrowHits: g.arrowHits ?? null,
    arrows: g.arrows ?? null,
    dodges: r.dodges ?? g.defendDodges ?? 0,
    underFire: g.underFire ?? null,
    bossLeftPct: r.bossKilled ? 0 : (r.bossLifeLeftPct ?? null),
    life: seen.state?.life ?? null,
    travelled: r.travelledTiles ?? null,
    outOfSightS: r.outOfSightS ?? null,
    ammoLeft: r.ammoLeft ?? null,
    enragedS: r.enragedS ?? null,
    shieldLeft: r.shieldKillsLeft ?? null,
    reason: seen.report?.reason ?? "",
    ...(seen.items ? { items: seen.items } : {}),
    ...(seen.invasion ? { invasionLeftPct: invasionLeft(seen.state?.worldEvents) } : {}),
  };
}

/** A scenario that started an invasion (setup.invasion): the share of its points left at the end, from get_state's
 * worldEvents ("goblin army (62% left)"); 0 when it is no longer listed (beaten). */
export function invasionLeft(events) {
  for (const e of events ?? []) {
    const m = /^(goblin army|frost legion|pirate invasion|martian madness|invasion)(?: \((\d+)% left\))?$/.exec(e);
    if (m) return m[2] !== undefined ? Number(m[2]) : 100;
  }
  return 0;
}

/** `bench_items` (a benchmark scenario's list of item names): how many of each the run gained (inventory after minus
 * before; e.g. Soul of Flight from a Wyvern farm). */
export function itemGains(names, before, after) {
  const out = {};
  for (const n of names ?? []) out[n] = countItem(after, n) - countItem(before, n);
  return out;
}

const mean = (xs) => (xs.length ? xs.reduce((a, b) => a + b, 0) / xs.length : null);

/** Per label: runs, kills, deaths, mean kill time (kills only), mean damage taken, mean potions, mean boss life left. */
export function summarize(rows) {
  const by = new Map();
  for (const r of rows) {
    if (!by.has(r.label)) by.set(r.label, []);
    by.get(r.label).push(r);
  }
  return [...by.entries()].map(([label, rs]) => ({
    label,
    runs: rs.length,
    kills: rs.filter((r) => r.killed).length,
    deaths: rs.filter((r) => r.died).length,
    killTimeS: mean(rs.filter((r) => r.killed && r.timeS != null).map((r) => r.timeS)),
    damage: mean(rs.filter((r) => r.damage != null).map((r) => r.damage)),
    potions: mean(rs.map((r) => r.potions)),
    hits: mean(rs.filter((r) => r.hits != null).map((r) => r.hits)),
    enemyKills: mean(rs.filter((r) => r.kills != null).map((r) => r.kills)),
    bossLeftPct: mean(rs.filter((r) => r.bossLeftPct != null).map((r) => r.bossLeftPct)),
    ...(rs.some((r) => r.invasionLeftPct != null) ? { invasionLeftPct: mean(rs.filter((r) => r.invasionLeftPct != null).map((r) => r.invasionLeftPct)),
      invasionsBeaten: rs.filter((r) => r.invasionLeftPct === 0).length } : {}),
    enragedRuns: rs.filter((r) => r.enragedS > 0).length,
    ...(rs.some((r) => r.uptime != null) ? { damageDealt: mean(rs.filter((r) => r.damageDealt != null).map((r) => r.damageDealt)),
      uptime: mean(rs.filter((r) => r.uptime != null).map((r) => r.uptime)) } : {}),
    ...(rs.some((r) => r.shieldLeft != null) ? { shieldLeft: mean(rs.filter((r) => r.shieldLeft != null).map((r) => r.shieldLeft)),
      shieldsBroken: rs.filter((r) => r.shieldLeft === 0).length } : {}),
    ...(rs.some((r) => r.hitsBy) ? { hitsBy: meanCounts(rs.map((r) => parseCounts(r.hitsBy))) } : {}),
    ...(rs.some((r) => r.damageBy) ? { damageBy: meanCounts(rs.map((r) => parseCounts(r.damageBy))) } : {}),
    ...(rs.some((r) => r.shotsNear) ? { shotsNear: meanRatios(rs.map((r) => r.shotsNear)) } : {}),
    ...(rs.some((r) => r.killTimes) ? { killTimes: meanKillTimes(rs.map((r) => r.killTimes)) } : {}),
    ...(rs.some((r) => r.lavaEntries != null) ? { lavaEntries: mean(rs.map((r) => r.lavaEntries ?? 0)) } : {}),
    ...(rs.some((r) => r.items) ? { items: Object.fromEntries([...new Set(rs.flatMap((r) => Object.keys(r.items ?? {})))]
      .map((n) => [n, mean(rs.map((r) => r.items?.[n] ?? 0))])) } : {}),
  }));
}

/** "Demon 3, projectile Demon Sickle 2" → {Demon: 3, "Demon Sickle": 2} (the "projectile " prefix dropped). */
export function parseCounts(text) {
  const out = {};
  for (const part of (text ?? "").split(", ")) {
    const m = /^(?:projectile )?(.+) (\d+)$/.exec(part.trim());
    if (m) out[m[1]] = (out[m[1]] ?? 0) + Number(m[2]);
  }
  return out;
}

/** Per key, the mean over all runs (a run without the key counts 0), as "Demon Sickle 2.4, Hellbat 1.0" (biggest first). */
export function meanCounts(list) {
  const keys = [...new Set(list.flatMap((c) => Object.keys(c)))];
  const n = Math.max(1, list.length);
  return keys.map((k) => [k, list.reduce((a, c) => a + (c[k] ?? 0), 0) / n]).sort((a, b) => b[1] - a[1])
    .map(([k, v]) => `${k} ${v.toFixed(1)}`).join(", ");
}

/** shotsNear strings ("Burning Sphere 5/12, Demon Sickle 1/3") of all runs → totals "Burning Sphere 5/12 (42%)". */
export function meanRatios(list) {
  const hit = {}, near = {};
  for (const t of list)
    for (const part of (t ?? "").split(", ")) {
      const m = /^(.+) (\d+)\/(\d+)$/.exec(part.trim());
      if (!m) continue;
      hit[m[1]] = (hit[m[1]] ?? 0) + Number(m[2]);
      near[m[1]] = (near[m[1]] ?? 0) + Number(m[3]);
    }
  return Object.keys(near).sort((a, b) => near[b] - near[a])
    .map((k) => `${k} ${hit[k]}/${near[k]} (${near[k] ? Math.round((100 * hit[k]) / near[k]) : 0}%)`).join(", ");
}

/** killTimes strings ("Fire Imp 3 x 4.2 s +1 alive, Demon 0 +2 alive") of all runs → per type "Fire Imp 9 x 4.0 s, 2 alive". */
export function meanKillTimes(list) {
  const agg = {};
  for (const t of list)
    for (const part of (t ?? "").split(", ")) {
      const m = /^(.+?) (\d+)(?: x ([\d.]+) s)?(?: \+(\d+) alive)?$/.exec(part.trim());
      if (!m) continue;
      const a = (agg[m[1]] ??= { n: 0, sum: 0, alive: 0 });
      const n = Number(m[2]);
      a.n += n;
      a.sum += n * Number(m[3] ?? 0);
      a.alive += Number(m[4] ?? 0);
    }
  return Object.entries(agg).map(([k, a]) => `${k} ${a.n} x ${a.n ? (a.sum / a.n).toFixed(1) : "-"} s${a.alive ? `, ${a.alive} alive` : ""}`).join("; ");
}

/** The summary as a Markdown table. */
export function summaryTable(sum) {
  const f = (v, d = 0) => (v == null ? "-" : v.toFixed(d));
  // bench_items: one more column, the mean gain of each listed item per run.
  const items = sum.some((s) => s.items);
  const inv = sum.some((s) => s.invasionLeftPct != null);
  const sh = sum.some((s) => s.shieldLeft != null);
  const up = sum.some((s) => s.uptime != null);
  const lines = ["| variant | runs | kills | deaths | kill time s | damage taken | hits | potions | enemies killed | boss life left % | enraged runs |" + (items ? " items gained / run |" : "") + (inv ? " invasions beaten | invasion left % |" : "") + (sh ? " shields broken | shield kills left |" : "") + (up ? " damage dealt | uptime % |" : ""),
    "|---|---|---|---|---|---|---|---|---|---|---|" + (items ? "---|" : "") + (inv ? "---|---|" : "") + (sh ? "---|---|" : "") + (up ? "---|---|" : "")];
  for (const s of sum) lines.push(`| ${s.label} | ${s.runs} | ${s.kills} | ${s.deaths} | ${f(s.killTimeS, 1)} | ${f(s.damage)} | ${f(s.hits, 1)} | ${f(s.potions, 1)} | ${f(s.enemyKills, 1)} | ${f(s.bossLeftPct)} | ${s.enragedRuns ?? 0} |`
    + (items ? ` ${Object.entries(s.items ?? {}).map(([n, v]) => `${n} ${f(v, 1)}`).join(", ") || "-"} |` : "")
    + (inv ? ` ${s.invasionsBeaten ?? "-"} | ${f(s.invasionLeftPct)} |` : "")
    + (sh ? ` ${s.shieldsBroken ?? "-"} | ${f(s.shieldLeft)} |` : "")
    + (up ? ` ${f(s.damageDealt)} | ${s.uptime == null ? "-" : (s.uptime * 100).toFixed(0)} |` : ""));
  // Per-source detail (hellmobs benchmarks): one line per variant under the table.
  for (const s of sum)
    if (s.hitsBy || s.shotsNear || s.killTimes || s.lavaEntries)
      lines.push(`- ${s.label}: hits/run by ${s.hitsBy || "-"}${s.damageBy ? `; damage/run by ${s.damageBy}` : ""}${s.shotsNear ? `; shots hit/near ${s.shotsNear}` : ""}${s.killTimes ? `; seen→dead ${s.killTimes}` : ""}${s.lavaEntries ? `; lava entries/run ${s.lavaEntries.toFixed(1)}` : ""}`);
  return lines.join("\n");
}

/** A simulated LLM steering an attack (step "steer", run.mjs): what it does at one wake, from what it read then.
 * obs = {t: fight game s, progress: the attack's progress text, lifePct, sick: Potion Sickness on};
 * mem = what it already did (updated in place); params = the attack's params now.
 * cfg: endurance_at (re-drink Endurance at this fight second), phase {head_down: {...}, core_open: {...}} (params to
 * re-issue once each), evade {life_below, params} (re-issue on CORNERED or low life with Potion Sickness; back to
 * mem.base when it's over), reissue (the same call at every wake). Returns {drink, params} (params = the new attack params, or null = keep). */
export function steerDecide(cfg, obs, mem, params) {
  let drink = false, next = null;
  const p = obs.progress ?? "";
  if (cfg.endurance_at !== undefined && !mem.drunk && obs.t >= cfg.endurance_at - 1) { drink = mem.drunk = true; }
  if (cfg.phase?.head_down && !mem.headDown && /head eye down/.test(p)) { mem.headDown = true; next = { ...params, ...cfg.phase.head_down }; }
  if (cfg.phase?.core_open && !mem.coreOpen && /CORE OPEN/.test(p)) { mem.coreOpen = true; next = { ...(next ?? params), ...cfg.phase.core_open }; }
  if (cfg.evade) {
    const hot = /CORNERED/.test(p) || (obs.lifePct < cfg.evade.life_below && obs.sick);
    if (hot && !mem.evading) { mem.evading = true; mem.base = Object.fromEntries(Object.keys(cfg.evade.params).map((k) => [k, (next ?? params)[k]])); next = { ...(next ?? params), ...cfg.evade.params }; }
    else if (!hot && mem.evading) { mem.evading = false; next = { ...(next ?? params), ...mem.base }; }
  }
  if (cfg.reissue && !next) next = { ...params }; // the same call again at every wake (what a restart costs)
  return { drink, params: next };
}
