// node --test scripts/engine-test/   (no game needed)
import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { terrainBatches, translate, anchorFor, countItem, compare, check, validate, metricsOf, formatMetrics, buildItemsOf, deathKey, expandRuns, benchRow, summarize, summaryTable, itemGains, invasionLeft, checkReply, checkMetrics, formatPlay, checkPerf, formatPerf, planGapAfter, collectRecent, parseCounts, meanCounts, meanRatios, meanKillTimes } from "./lib.mjs";

test("translate shifts x/y keys deeply and nothing else", () => {
  const v = { x: 1, y: -1, count: 5, place_tiles: [{ x1: 0, x2: 3, y1: 0, y2: 2, tile: "Stone" }], arena: { x1: 2, x2: 9 }, s: "x", b: { x_min: 1, y_max: 2 } };
  assert.deepEqual(translate(v, 100, 200), {
    x: 101, y: 199, count: 5, place_tiles: [{ x1: 100, x2: 103, y1: 200, y2: 202, tile: "Stone" }], arena: { x1: 102, x2: 109 }, s: "x", b: { x_min: 101, y_max: 202 },
  });
  assert.equal(v.x, 1); // copy
});

test("anchorFor", () => {
  assert.deepEqual(anchorFor({ spawnX: 4200, worldSurface: 600 }), { x: 4500, y: 270 });
  assert.deepEqual(anchorFor({ spawnX: 4200, worldSurface: 600 }, { dx: -500, y: 250 }), { x: 3700, y: 250 });
});

test("countItem and compare", () => {
  const inv = { hotbar: [{ slot: 0, name: "Wooden Bow", stack: 1 }], inventory: [{ slot: 12, name: "Life Crystal", stack: 1 }, { slot: 13, name: "life crystal", stack: 2 }], selected: 0 };
  assert.equal(countItem(inv, "Life Crystal"), 3);
  assert.equal(countItem(inv, "Torch"), 0);
  assert.ok(compare(">=1", 3) && compare("<=3", 3) && compare(3, 3) && compare("==0", 0) && !compare(">3", 3) && compare("<4", 3));
  assert.throws(() => compare("lots", 1));
});

test("check slots: the item in an inventory slot, null = empty", () => {
  const inventory = { hotbar: [{ slot: 0, name: "Nightmare Pickaxe", stack: 1 }], inventory: [{ slot: 12, name: "Stone Block", stack: 9 }] };
  const seen = { report: null, state: {}, inventory, deathsBefore: 0, deathsAfter: 0 };
  assert.deepEqual(check({ slots: { 0: "Nightmare Pickaxe", 12: "Stone Block", 3: null } }, seen), []);
  assert.deepEqual(check({ slots: { 0: "Stone Block" } }, seen), ["slot 0: Nightmare Pickaxe, expected Stone Block"]);
});

test("check free_slots: get_inventory's freeSlots", () => {
  const seen = { report: null, state: {}, inventory: { freeSlots: 4 }, deathsBefore: 0, deathsAfter: 0 };
  assert.deepEqual(check({ free_slots: ">=4" }, seen), []);
  assert.deepEqual(check({ free_slots: ">=5" }, seen), ["free slots 4, expected >=5"]);
});

test("check passes and reports each failure", () => {
  const seen = { report: { name: "move_to", status: "succeeded" }, state: { x: 10, y: 5, life: 80, buffs: ["Water Walking"] }, inventory: {}, deathsBefore: 0, deathsAfter: 0 };
  assert.deepEqual(check({ task: "succeeded", near: { x: 11, y: 5 }, alive: true, buff: "water walking", life_min: 50 }, seen), []);
  const bad = check({ task: "failed", near: { x: 20, y: 5, tol: 2 }, inventory: { Gel: ">=1" }, buff: "Ironskin" },
    { ...seen, deathsAfter: 1 });
  assert.equal(bad.length, 4);
  assert.equal(check({ alive: true }, { ...seen, deathsAfter: 1 }).length, 1);
  assert.deepEqual(check({ breath_full: true }, seen), []);
  assert.equal(check({ breath_full: true }, { ...seen, state: { ...seen.state, breath: { now: 40, max: 200 } } }).length, 1);
  assert.deepEqual(check({ min_breath_pct: ">=40" }, seen), []); // nothing sampled: full breath
  assert.deepEqual(check({ min_breath_pct: ">=40" }, { ...seen, minBreathPct: 55 }), []);
  assert.equal(check({ min_breath_pct: ">=40" }, { ...seen, minBreathPct: 25, minBreathAt: { x: 4, y: -3 } }).length, 1);
  assert.deepEqual(check({ life_below: 100 }, seen), []);
  assert.equal(check({ life_below: 80 }, seen).length, 1);
  assert.deepEqual(check({ near: { x: 12, y: 40, tol_x: 3, tol_y: 40 } }, seen), []);
  assert.equal(check({ near: { x: 20, y: 40, tol_x: 3, tol_y: 40 } }, seen).length, 1);
  assert.deepEqual(check({ x_range: { max: 60 } }, { ...seen, minX: 5, maxX: 58 }), []);
  assert.equal(check({ x_range: { max: 60 } }, { ...seen, minX: 5, maxX: 84 }).length, 1);
});

test("check moved and recent_contains", () => {
  const seen = { report: null, state: { x: 10, y: 5, life: 80, recentEvents: ["reflex: auto-defend vs Zombie", "auto-defend: 5 hostiles nearby but can't reach them"] }, inventory: {}, deathsBefore: 0, deathsAfter: 0 };
  assert.deepEqual(check({ moved: { x: 14, y: 5, min: 4 }, recent_contains: "can't reach them" }, seen), []);
  assert.equal(check({ moved: { x: 12, y: 5, min: 4 }, recent_contains: ["can't reach", "dig"] }, seen).length, 2);
});

test("recent events of every poll count: a forbidden one seen in a middle poll fails, a wanted one passes", () => {
  // Each get_state drains the recent events: the final read no longer has the one a middle poll (ENGINE_TRACE) took.
  const list = [];
  collectRecent(list, "get_state", { recentEvents: ["auto-pickup: picked up Gel"] });
  collectRecent(list, "get_task", { recentEvents: ["not a state read"] });
  collectRecent(list, "get_state", { recentEvents: ["reflex: grappling the bridge at (3,4) while falling off it"] });
  collectRecent(list, "observe", { recentEvents: ["move_to succeeded"] });
  collectRecent(list, "get_state", { error: "x" });
  const state = { x: 0, y: 0, life: 80, recentEvents: [] }; // the final read: drained
  const seen = { report: null, state, inventory: {}, deathsBefore: 0, deathsAfter: 0, recentEvents: list };
  assert.deepEqual(check({ recent_excludes: "reflex: grappling" }, seen), ["recent event 'reflex: grappling the bridge at (3,4) while falling off it' contains 'reflex: grappling'"]);
  assert.deepEqual(check({ recent_contains: ["picked up Gel", "move_to succeeded"], recent_excludes: "not a state read" }, seen), []);
  // Without the collected list only the final read counts (the old, falsely green behaviour).
  assert.deepEqual(check({ recent_excludes: "reflex: grappling" }, { ...seen, recentEvents: undefined }), []);
  assert.equal(collectRecent(null, "get_state", { recentEvents: ["a"] }), null); // not collecting
});

test("check recent_excludes", () => {
  const seen = { report: null, state: { x: 0, y: 0, life: 80, recentEvents: ["reflex: auto-defend vs Zombie"] }, inventory: {}, deathsBefore: 0, deathsAfter: 0 };
  assert.deepEqual(check({ recent_excludes: "can't reach" }, seen), []);
  assert.equal(check({ recent_excludes: ["auto-defend", "can't reach"] }, seen).length, 1);
});

test("every scenario file is valid", () => {
  const dir = path.join(path.dirname(fileURLToPath(import.meta.url)), "scenarios");
  const files = fs.readdirSync(dir).filter((f) => f.endsWith(".json"));
  assert.ok(files.length >= 5);
  for (const f of files) assert.deepEqual(validate(JSON.parse(fs.readFileSync(path.join(dir, f), "utf8"))), [], f);
});

test("metrics of a benchmark scenario", () => {
  const m = metricsOf({ on: true, hits: 3, damageTaken: 45, worstHit: 20, deathsPrevented: 0, bossDamageDealt: 900, seconds: 60 },
    [{ name: "Eater of Worlds", life: 5000, lifeMax: 9000, segments: 40 }]);
  assert.equal(m.hits, 3);
  assert.equal(m.bosses[0].segments, 40);
  assert.match(formatMetrics(m), /hits 3, damage taken 45 .*Eater of Worlds 5000\/9000 \(40 segments\)/);
  assert.match(formatMetrics(metricsOf(null, [])), /no boss alive/);
});

test("deathKey ignores secondsAgo", () => {
  const a = { text: "Bot fell", killer: "fall", x: 1, y: 2, time: "day 1:00 PM", secondsAgo: 5 };
  assert.equal(deathKey(a), deathKey({ ...a, secondsAgo: 50 }));
  assert.notEqual(deathKey(a), deathKey({ ...a, time: "day 1:01 PM" }));
});

test("expandRuns merges variant params into attack steps and repeats", () => {
  const sc = { name: "b", setup: { x: 1, items: [1] }, steps: [{ method: "wait", params: { seconds: 1 } }, { method: "attack", params: { target: "boss", strategy: "kite" } }],
    benchmark: { repeat: 2, variants: [{ label: "hold", params: { strategy: "hold" } }, { label: "musket", params: { weapon: "Musket" }, setup: { items: [2] } }] } };
  const runs = expandRuns(sc);
  assert.equal(runs.length, 4);
  assert.equal(runs[0].scenario.steps[1].params.strategy, "hold");
  assert.equal(runs[0].scenario.steps[0].params.seconds, 1);
  assert.deepEqual(runs[2].scenario.steps[1].params, { target: "boss", strategy: "kite", weapon: "Musket" });
  assert.deepEqual(runs[2].scenario.setup, { x: 1, items: [2] });
  assert.equal(sc.steps[1].params.strategy, "kite"); // not mutated
  assert.equal(expandRuns({ name: "plain", setup: {}, steps: [] }).length, 1);
});

test("expandRuns: a variant's own steps replace the scenario's, pre_steps run first for every variant", () => {
  const sc = { name: "s", setup: {}, pre_steps: [{ method: "use_bed" }], steps: [{ method: "wait" }],
    benchmark: { variants: [{ label: "base" }, { label: "own", steps: [{ method: "move_to" }, { method: "shelter" }] }] } };
  const runs = expandRuns(sc);
  assert.deepEqual(runs[0].scenario.steps.map((s) => s.method), ["use_bed", "wait"]);
  assert.deepEqual(runs[1].scenario.steps.map((s) => s.method), ["use_bed", "move_to", "shelter"]);
});

test("expandRuns: a variant's anchor and terrain replace the scenario's", () => {
  const sc = { name: "a", anchor: { dx: 1 }, terrain: [{ x1: 0 }], setup: {}, steps: [],
    benchmark: { variants: [{ label: "base" }, { label: "high", anchor: { dx: 2 }, terrain: [{ x1: 5 }] }] } };
  const runs = expandRuns(sc);
  assert.deepEqual([runs[0].scenario.anchor, runs[0].scenario.terrain], [{ dx: 1 }, [{ x1: 0 }]]);
  assert.deepEqual([runs[1].scenario.anchor, runs[1].scenario.terrain], [{ dx: 2 }, [{ x1: 5 }]]);
});

test("benchRow without an attack report takes god's counters", () => {
  const r = benchRow("w", { report: { name: "wait", result: { damageTaken: 5, potionsUsed: 0 } }, god: { damageTaken: 90, hits: 7, potionsUsed: 3, kills: 12 }, deathsBefore: 0, deathsAfter: 1, gameS: 120 });
  assert.equal(r.damage, 90);
  assert.equal(r.potions, 3);
  assert.equal(r.hits, 7);
  assert.equal(r.kills, 12);
  assert.equal(r.died, true);
});

test("benchRow and summarize", () => {
  const a = benchRow("k", { report: { result: { bossKilled: true, durationS: 60, damageTaken: 100, potionsUsed: 2 } }, deathsBefore: 0, deathsAfter: 0 });
  const b = benchRow("k", { report: { result: { bossKilled: false, bossLifeLeftPct: 40, durationS: 30, damageTaken: 300 } }, deathsBefore: 0, deathsAfter: 1 });
  assert.equal(a.killed, true); assert.equal(b.died, true); assert.equal(b.bossLeftPct, 40);
  const [s] = summarize([a, b]);
  assert.deepEqual({ runs: s.runs, kills: s.kills, deaths: s.deaths, killTimeS: s.killTimeS, damage: s.damage, bossLeftPct: s.bossLeftPct },
    { runs: 2, kills: 1, deaths: 1, killTimeS: 60, damage: 200, bossLeftPct: 20 });
  assert.match(summaryTable([s]), /\| k \| 2 \| 1 \| 1 \| 60.0 \| 200 \|/);
  assert.match(summaryTable([s]), /\| 0 \|$/);
  const e = summarize([benchRow("e", { report: { result: { bossKilled: false, enragedS: 12.5 } }, deathsBefore: 0, deathsAfter: 1 })])[0];
  assert.equal(e.enragedRuns, 1);
});

test("expandRuns with benchmark.step merges into that step only", () => {
  const sc = { name: "qb", setup: {}, steps: [{ method: "use_item", params: { item: "Ironskin Potion" } }, { method: "attack", params: { target: "boss" } }],
    expect: {}, benchmark: { step: 0, variants: [{ params: { item: "Swiftness Potion" } }] } };
  const [r] = expandRuns(sc);
  assert.equal(r.label, '{"item":"Swiftness Potion"}');
  assert.equal(r.scenario.steps[0].params.item, "Swiftness Potion");
  assert.deepEqual(r.scenario.steps[1].params, { target: "boss" });
  assert.deepEqual(validate({ ...sc, benchmark: { step: 5 } }), ["benchmark.step out of range"]);
});

test("anchorFor below_surface", () => {
  assert.deepEqual(anchorFor({ spawnX: 4200, worldSurface: 600 }, { dx: -700, below_surface: 80 }), { x: 3500, y: 680 });
  assert.deepEqual(anchorFor({ spawnX: 4200, worldSurface: 600 }, { dx: -700 }), { x: 3500, y: 270 });
});

test("anchorFor above_bottom (the Underworld)", () => {
  assert.deepEqual(anchorFor({ spawnX: 4200, worldSurface: 600, maxTilesY: 2400 }, { dx: 0, above_bottom: 110 }), { x: 4200, y: 2290 });
});

test("terrainBatches cuts big boxes into row bands under the dev_setup limit, in order", () => {
  const b = terrainBatches([{ x1: 0, y1: 0, x2: 999, y2: 99, clear: true }, { x1: 0, y1: 100, x2: 999, y2: 100, tile: "Stone" }], 40000);
  assert.equal(b.length, 3);
  assert.deepEqual(b[0], [{ x1: 0, x2: 999, y1: 0, y2: 39, clear: true }]);
  assert.deepEqual(b[2], [{ x1: 0, x2: 999, y1: 80, y2: 99, clear: true }, { x1: 0, y1: 100, x2: 999, y2: 100, tile: "Stone" }]);
  for (const batch of b) assert.ok(batch.reduce((n, e) => n + (e.x2 - e.x1 + 1) * (e.y2 - e.y1 + 1), 0) <= 40000);
  assert.deepEqual(terrainBatches([{ x: 3, y: 4, tile: "Torches" }]), [[{ x: 3, y: 4, tile: "Torches" }]]);
});

test("buildItemsOf counts platforms and cheap blocks; formatMetrics shows what was used", () => {
  const inv = { inventory: [{ name: "Wood Platform", stack: 80 }, { name: "Ebonwood Platform", stack: 5 }, { name: "Dirt Block", stack: 12 }, { name: "Torch", stack: 9 }, null], ammo: [] };
  assert.deepEqual(buildItemsOf(inv), { platforms: 85, blocks: 12 });
  assert.match(formatMetrics({ ...metricsOf(null, []), used: { platforms: 3, blocks: 0 } }), /used 3 platforms, 0 blocks/);
});

test("check compares fields of the last task's result", () => {
  const report = { name: "build_platforms", status: "succeeded", result: { placed: 58, skipped: 0 } };
  assert.deepEqual(check({ result: { placed: ">=58", skipped: 0 } }, { report, state: {}, inventory: {} }), []);
  assert.deepEqual(check({ result: { placed: ">=60", remaining: 0 } }, { report, state: {}, inventory: {} }),
    ["result.placed = 58, expected >=60", "result.remaining = missing, expected 0"]);
  const shaft = { name: "dig_shaft", status: "succeeded", result: { reached: true, ropesPlaced: 300 } };
  assert.deepEqual(check({ result: { reached: true, ropesPlaced: ">=295" } }, { report: shaft, state: {}, inventory: {} }), []);
  assert.deepEqual(check({ result: { reached: false } }, { report: shaft, state: {}, inventory: {} }), ["result.reached = true, expected false"]);
  const pour = { name: "use_item", status: "succeeded", result: { used: [{ detail: "used Water Bucket: poured: no, nothing stayed" }] } };
  assert.deepEqual(check({ result: { "used.0.detail": "poured: no" } }, { report: pour, state: {}, inventory: {} }), []);
  assert.equal(check({ result: { "used.0.detail": "poured: yes" } }, { report: pour, state: {}, inventory: {} }).length, 1);
});

test("checkReply compares dotted paths: booleans and strings equal, numbers by comparison", () => {
  const reply = { here: { zoneJungle: false, jungleTiles: 96, biome: "caverns" }, arena: { allEnough: true } };
  assert.deepEqual(checkReply({ "arena.allEnough": true, "here.jungleTiles": "<140", "here.biome": "caverns" }, reply), []);
  const bad = checkReply({ "here.zoneJungle": true, "here.jungleTiles": ">=140", "arena.missing": 3 }, reply);
  assert.equal(bad.length, 3);
  assert.match(bad[0], /here.zoneJungle = false, expected true/);
  // null: the field is null or absent (inspect's tile on an empty cell).
  assert.deepEqual(checkReply({ tile: null, "here.gone": null }, { tile: null, here: {} }), []);
  assert.equal(checkReply({ tile: null }, { tile: "Rope" }).length, 1);
});

test("bench_items: gains per run, mean column in the table", () => {
  const before = { items: [{ name: "Soul of Flight", stack: 3 }], ammo: [] };
  const after = { items: [{ name: "Soul of Flight", stack: 10 }, { name: "Feather", stack: 2 }], ammo: [] };
  assert.deepEqual(itemGains(["Soul of Flight", "Feather"], before, after), { "Soul of Flight": 7, Feather: 2 });
  const a = benchRow("w", { report: { result: {} }, deathsBefore: 0, deathsAfter: 0, items: { "Soul of Flight": 7 } });
  const b = benchRow("w", { report: { result: {} }, deathsBefore: 0, deathsAfter: 0, items: { "Soul of Flight": 0 } });
  const [s] = summarize([a, b]);
  assert.equal(s.items["Soul of Flight"], 3.5);
  assert.match(summaryTable([s]), /items gained \/ run \|[\s\S]*Soul of Flight 3\.5 \|/);
  assert.doesNotMatch(summaryTable(summarize([benchRow("x", { report: { result: {} }, deathsBefore: 0, deathsAfter: 0 })])), /items gained/);
  assert.deepEqual(validate({ name: "n", setup: {}, steps: [{ method: "wait" }], expect: {}, bench_items: [1] }), ["bench_items must be a list of item names"]);
});

test("invasion benchmarks: points left from worldEvents, beaten when gone", () => {
  assert.equal(invasionLeft(["rain", "goblin army (62% left)"]), 62);
  assert.equal(invasionLeft(["goblin army"]), 100);
  assert.equal(invasionLeft(["rain"]), 0);
  const a = benchRow("g", { report: { result: {} }, state: { worldEvents: ["goblin army (40% left)"] }, deathsBefore: 0, deathsAfter: 0, invasion: true });
  const b = benchRow("g", { report: { result: {} }, state: { worldEvents: [] }, deathsBefore: 0, deathsAfter: 0, invasion: true });
  const [s] = summarize([a, b]);
  assert.deepEqual({ left: s.invasionLeftPct, beaten: s.invasionsBeaten }, { left: 20, beaten: 1 });
  assert.match(summaryTable([s]), /invasions beaten \| invasion left % \|[\s\S]*\| 1 \| 20 \|$/);
});

test("checkMetrics: kind.field comparisons (missing counters are 0) and flags that must not fire", () => {
  const play = { flags: ["move_to: 22% of path ticks below half speed on flat ground (412 of 1870)"], total: { deadSwings: 3 },
    kinds: { move_to: { slowPct: 22, seconds: 31 } } };
  assert.deepEqual(checkMetrics({}, play), []);
  assert.deepEqual(checkMetrics({ metrics: { "move_to.slowPct": "<30", "move_to.webTicks": 0, "total.deadSwings": "<=3" } }, play), []);
  assert.deepEqual(checkMetrics({ metrics: { "move_to.slowPct": "<10" } }, play), ["metrics move_to.slowPct = 22, expected <10"]);
  assert.equal(checkMetrics({ no_flags: ["half speed"] }, play).length, 1);
  assert.deepEqual(checkMetrics({ no_flags: "cobwebs" }, play), []);
  assert.deepEqual(checkMetrics({ metrics: { "move_to.slowPct": "<10" } }, undefined), ["get_metrics: no reply (an older mod build?)"]);
  assert.equal(formatPlay(play), "move_to 31s slow% 22\n  flags: move_to: 22% of path ticks below half speed on flat ground (412 of 1870)");
});

test("checkPerf: name.field comparisons on get_perf rows (a name that never ran is 0)", () => {
  const perf = { rows: [{ name: "task:explore_caves", count: 9001, avgMs: 0.12, maxMs: 3.3, slow: 0 }, { name: "caves.survey_step", count: 200, avgMs: 0.5, maxMs: 1.5, slow: 0 }] };
  assert.deepEqual(checkPerf({}, perf), []);
  assert.deepEqual(checkPerf({ perf: { "task:explore_caves.maxMs": "<16", "task:explore_caves.slow": "<=3", "caves.pick.maxMs": "<1" } }, perf), []);
  assert.deepEqual(checkPerf({ perf: { "task:explore_caves.maxMs": "<3" } }, perf), ["perf task:explore_caves.maxMs = 3.3, expected <3"]);
  assert.deepEqual(checkPerf({ perf: { "task:explore_caves.maxMs": "<3" } }, null), ["get_perf: no reply (an older mod build?)"]);
  assert.equal(formatPerf(perf, ["caves."]), "caves.survey_step max 1.5 avg 0.50 x200");
});

test("check: a dotted result key walks into the result; a missing list has length 0", () => {
  const seen = { report: { status: "succeeded", result: { hazards: [{ kind: "explosives" }, { kind: "pressure_plate" }], steer: { progress: 12 } } }, state: {}, inventory: {} };
  assert.deepEqual(check({ result: { "hazards.length": ">=2", "steer.progress": ">10" } }, seen), []);
  assert.equal(check({ result: { "hazards.length": ">=3" } }, seen).length, 1);
  assert.equal(check({ result: { "avoided.length": 0 } }, seen).length, 0);
});

test("hellmobs bench detail: hits by source, shots hit/near, seen-to-dead times", () => {
  assert.deepEqual(parseCounts("Demon 3, projectile Demon Sickle 2"), { Demon: 3, "Demon Sickle": 2 });
  assert.equal(meanCounts([{ A: 2 }, { A: 1, B: 1 }]), "A 1.5, B 0.5");
  assert.equal(meanRatios(["Burning Sphere 1/4", "Burning Sphere 2/4, Demon Sickle 0/2"]), "Burning Sphere 3/8 (38%), Demon Sickle 0/2 (0%)");
  assert.equal(meanKillTimes(["Fire Imp 2 x 3.0 s +1 alive", "Fire Imp 1 x 6.0 s, Demon 0 +2 alive"]), "Fire Imp 3 x 4.0 s, 1 alive; Demon 0 x - s, 2 alive");
  const rows = [benchRow("v", { god: { hits: 2, hitsBy: "Hellbat 1, projectile Burning Sphere 1", damageBy: "projectile Burning Sphere 30, Hellbat 20", shotsNear: "Burning Sphere 1/3", killTimes: "Hellbat 1 x 2.0 s", lavaEntries: 1 }, deathsBefore: 0, deathsAfter: 0 })];
  const t = summaryTable(summarize(rows));
  assert.match(t, /- v: hits\/run by Hellbat 1\.0, Burning Sphere 1\.0; damage\/run by Burning Sphere 30\.0, Hellbat 20\.0; shots hit\/near Burning Sphere 1\/3 \(33%\); seen→dead Hellbat 1 x 2\.0 s; lava entries\/run 1\.0/);
});

test("planGapAfter / expect.plan_gaps / gaps metrics: the queue running dry between two plan steps", () => {
  const steps = [{ at: 0, seconds: 1 }, { at: 1.1, seconds: 2 }, { at: 3.1, seconds: 1 }, { at: 9.2, seconds: 1 }, { at: null, seconds: null }];
  assert.equal(planGapAfter(steps, 1), 0.1);
  assert.equal(planGapAfter(steps, 2), 0);
  assert.equal(planGapAfter(steps, 3), 5.1);
  assert.equal(planGapAfter(steps, 4), undefined);
  const report = { status: "succeeded", result: { steps } };
  assert.deepEqual(check({ plan_gaps: { 2: "<=0.2" } }, { report, state: {}, inventory: [] }), []);
  assert.equal(check({ plan_gaps: { 3: "<=0.2" } }, { report, state: {}, inventory: [] }).length, 1);
  const play = { total: {}, kinds: {}, flags: [], gaps: { plan: { count: 1, medianS: 5, totalS: 5 }, task: { count: 0 }, chained: 2 } };
  assert.deepEqual(checkMetrics({ metrics: { "gaps.plan.count": "<=1", "gaps.chained": ">=1", "gaps.task.totalS": 0 } }, play), []);
  assert.deepEqual(checkMetrics({ metrics: { "gaps.plan.count": 0 } }, play), ["metrics gaps.plan.count = 1, expected 0"]);
  assert.equal(formatPlay(play), "gaps: plan 1 (median 5 s, total 5 s), chained 2");
});

test("steerDecide: Endurance once, phase switches once each, evade and back", async () => {
  const { steerDecide } = await import("./lib.mjs");
  const cfg = { endurance_at: 200, phase: { head_down: { target_part: "hands_first" }, core_open: { keep_distance: 20 } },
    evade: { life_below: 0.45, params: { keep_distance: 32 } } };
  const mem = {}, p0 = { target_part: "head", keep_distance: 24 };
  assert.deepEqual(steerDecide(cfg, { t: 50, progress: "head eye 80%", lifePct: 1 }, mem, p0), { drink: false, params: null });
  const a = steerDecide(cfg, { t: 100, progress: "head eye down, CORNERED", lifePct: 1 }, mem, p0);
  assert.deepEqual(a.params, { target_part: "hands_first", keep_distance: 32 });
  const b = steerDecide(cfg, { t: 199.5, progress: "head eye down", lifePct: 0.9, sick: true }, mem, a.params);
  assert.deepEqual(b, { drink: true, params: { target_part: "hands_first", keep_distance: 24 } });
  assert.equal(steerDecide(cfg, { t: 260, progress: "head eye down", lifePct: 1 }, mem, b.params).drink, false);
  assert.deepEqual(steerDecide(cfg, { t: 270, progress: "CORE OPEN", lifePct: 0.3, sick: true }, mem, b.params).params,
    { target_part: "hands_first", keep_distance: 32 });
});
