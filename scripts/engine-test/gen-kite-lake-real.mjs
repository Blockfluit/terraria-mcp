// Generates the 295-* scenarios from two instance-0 crops (mod/Core.Tests/Fixtures/RealTerrain, real fair-vision tiles;
// 't' Jungle thorns, '~' water, '?' as mud). Scenario (0,0) = the fixture's origin.
// 295-kite-6387-*: attack fly_kite at the Nebula zone edge from (6387,603) sat "on the ground (taking off)" for 300 s.
//   The crop is extended by a flat mud floor each side; the Nebula Pillar stands on the east one.
// 295-lake-6087-*: on_respawn move_to (6184,591) from ~(6087,590) failed after 48 s "route needs 15 tiles underwater >
//   breath (11)" in the jungle lake x6077-6091 y592+. East of the crop (x6121-6190) is unseen: a mud floor at y592.
// Usage: node scripts/engine-test/gen-kite-lake-real.mjs
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));

function load(fixture) {
  const text = fs.readFileSync(path.join(HERE, `../../mod/Core.Tests/Fixtures/RealTerrain/${fixture}.txt`), "utf8");
  const [, OX, OY] = text.match(/x=(\d+) y=(\d+)/).map(Number);
  const rows = text.split("\n").filter((l) => l.length && !l.startsWith("# "));
  return { OX, OY, rows, W: Math.max(...rows.map((r) => r.length)), H: rows.length };
}

/** Clear the box, a mud shell, then each row's runs; extra entries (floors outside the crop) go after. */
function terrain(f, x1, x2, extra = [], deeper = 0) {
  const { rows, W } = f;
  const H = f.H + deeper; // rows under the crop: the extra entries fill them
  const t = [
    { x1: x1 - 3, y1: -60, x2: x2 + 3, y2: H + 2, clear: true },
    { x1: x1 - 3, y1: H, x2: x2 + 3, y2: H + 2, tile: "Mud" },
    { x1: x1 - 3, y1: -60, x2: x1 - 3, y2: H - 1, tile: "Mud" },
    { x1: x2 + 3, y1: -60, x2: x2 + 3, y2: H - 1, tile: "Mud" },
    ...extra,
  ];
  const kind = (c) => {
    switch (c) {
      case "#": case "?": return { tile: "Mud" };
      case "t": return { tile: "JungleThorns" };
      case "~": return { liquid: "water" };
      default: return null;
    }
  };
  for (let y = 0; y < f.H; y++) {
    let x = 0;
    while (x < W) {
      const c = rows[y][x] ?? ".";
      const k = kind(c);
      if (!k) { x++; continue; }
      let xe = x;
      while (xe + 1 < W && rows[y][xe + 1] === c) xe++;
      t.push({ x1: x, y1: y, x2: xe, y2: y, ...k });
      x = xe + 1;
    }
  }
  return t;
}

const WEAR = ["Chlorophyte Helmet", "Chlorophyte Plate Mail", "Chlorophyte Greaves", "Harpy Wings@Guarding",
  "Band of Regeneration@Warding", "Hermes Boots@Warding", "Cross Necklace@Warding", "Cloud in a Bottle@Warding"];
const write = (file, sc) => {
  fs.writeFileSync(path.join(HERE, "scenarios", file), JSON.stringify(sc) + "\n");
  console.log(`${file}: ${sc.terrain.length} terrain entries`);
};

// ---- fly_kite takeoff ----
{
  const f = load("kite_6387_real");
  const P = (x, y) => ({ x: x - f.OX, y: y - f.OY });
  const me = P(6387, 603);
  // West: the crop's left edge stands at y597; east: at y588 (x6418+). Floors of mud from there out to the shell.
  const extra = [
    { x1: -80, y1: 22, x2: -1, y2: f.H - 1, tile: "Mud" },
    { x1: f.W, y1: 14, x2: f.W + 110, y2: f.H - 1, tile: "Mud" },
  ];
  // "pond": the attack starts with the feet in the 1-deep pond beside the spot (x6380-6385, y604).
  for (const [label, pillarX, start] of [["east", f.W + 70, me], ["west", -60, me], ["pond", f.W + 70, P(6382, 604)]]) {
    write(`295-kite-6387-${label}.json`, {
      name: `fly_kite from instance 0's Jungle spot (${start.x + f.OX},${start.y + f.OY}), Nebula Pillar ${label === "west" ? "west" : "east"}`,
      why: "instance 0: attack fly_kite at the Nebula zone edge from (6387,603) stayed 'on the ground (taking off)' for 300 s, 9 shield kills in 5 min",
      anchor: { dx: -1500, below_surface: -280 },
      terrain: terrain(f, -80, f.W + 110, extra),
      setup: {
        clear_hostiles: true, clear_items: true, lunar_event: false, forget_map: true, time: "noon",
        reveal_map: { x1: -80, y1: -20, x2: f.W + 110, y2: f.H },
        x: start.x, y: start.y, clear_inventory: true, hardmode: true,
        downed: { skeletron: true, golem: true, plantera: true, cultist: true, moonlord: false },
        items: [{ name: "Megashark" }, { name: "Chlorophyte Bullet", count: 999 }, { name: "Greater Healing Potion", count: 15 }],
        life_max: 500, life: 500, clear_buffs: true, god: true, no_spawns: false, wear: WEAR,
        buffs: [{ name: "Ironskin", seconds: 1200 }, { name: "Regeneration", seconds: 1200 }],
        spawn: [{ npc: "LunarTowerNebula", x: pillarX, y: label === "west" ? 21 : 13 }],
        pillar_shields: { nebula: 100 },
      },
      settle_s: 0.5, print_metrics: true,
      steps: [{ method: "attack", params: { target: "pillar", radius: 40, weapon: "Megashark", ammo: "Chlorophyte Bullet",
        strategy: "fly_kite", keep_distance: 24, heal_below: 0.6, retreat_below: 0 }, run_s: 60, stop_when_done: true }],
      expect: { alive: true },
    });
  }
}

// ---- lake move_to ----
{
  const f = load("jungle_lake_6087_real");
  const P = (x, y) => ({ x: x - f.OX, y: y - f.OY });
  const goal = P(6184, 591);
  const extra = [{ x1: f.W, y1: 27, x2: goal.x + 6, y2: f.H - 1, tile: "Mud" }];
  // "deep": the unseen lake bottom (the crop ends at y605 in water) 6 rows lower, the player sunk to it: the reported
  // dive of 15 tiles is about that depth.
  const DEEP = 6;
  const deep = [{ x1: -3, y1: f.H, x2: goal.x + 6, y2: f.H + DEEP - 1, tile: "Mud" },
    { x1: 2, y1: f.H, x2: 31, y2: f.H + DEEP - 1, liquid: "water" }];
  for (const [label, s] of [["edge", [6087, 590]], ["in", [6082, 596]],
    ["deep", [6084, 605 + DEEP]]]) {
    const st = P(...s);
    const dp = label === "deep";
    write(`295-lake-6087-${label}.json`, {
      name: `move_to (6184,591) from (${s[0]},${s[1]}) by instance 0's jungle lake, Harpy Wings`,
      why: "instance 0: on_respawn move_to (6184,591) from ~(6087,590) failed after 48 s 'route needs 15 tiles underwater > breath (11)' (walked into the lake)",
      anchor: { dx: 1700, y: 300 },
      terrain: terrain(f, -3, goal.x + 6, dp ? [...extra, ...deep] : extra, dp ? DEEP : 0),
      setup: {
        clear_hostiles: true, clear_items: true, no_spawns: true, forget_map: true, time: "noon",
        reveal_map: { x1: -3, y1: -3, x2: goal.x + 6, y2: f.H + (dp ? DEEP : 0) },
        x: st.x, y: st.y, clear_inventory: true, hardmode: true, wear: WEAR,
        items: [{ name: "Picksaw" }, { name: "Mud Block", count: 50 }],
        life_max: 500, life: 500, clear_buffs: true, god: false,
      },
      settle_s: 1, print_metrics: true, print_result: true,
      steps: [{ method: "move_to", params: { x: goal.x, y: goal.y }, timeout_s: 90 }],
      expect: { alive: true, task: "succeeded", min_breath_pct: ">=30" },
    });
  }
}
