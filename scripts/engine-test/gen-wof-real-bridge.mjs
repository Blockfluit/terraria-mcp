// Generates the 139-wof-real-bridge* scenarios: the west end of instance 0's hellbridge (x2670-2960, the fair-vision
// tiles after the lost Wall of Flesh fight: mod/Core.Tests/Fixtures/RealTerrain/wof_bridge_tip_real.txt) rebuilt inside
// a Lihzahrd Brick shell at the real depth (148 rows above the world's bottom), extended eastward with a plain stone
// bridge to the real arena's end. Scenario (0,0) = real (2670,2252): the bridge row is y 0, the tip stand (13,-1).
// Not in the fixture, so assumed: an Ash ceiling from 4 rows above the fixture's top row (the fixture's top rows are the
// ceiling's fringe), a lava sea under and west of it, the plain bridge east of x2960 with the same ceiling and sea.
// Usage: node scripts/engine-test/gen-wof-real-bridge.mjs      (rewrites the 139-wof-real-bridge* scenario files)
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const FIX = path.join(HERE, "../../mod/Core.Tests/Fixtures/RealTerrain/wof_bridge_tip_real.txt");
const SRC = fs.readFileSync(FIX, "utf8").split("\n").filter((l) => l.length && !l.startsWith("# "));
const W = SRC[0].length, H = SRC.length, OX = 2670, OY = 2252, TOP = 2236 - OY; // TOP = -16
const X1 = -200, X2 = 1480, CEIL = TOP - 4, SHELL_TOP = -52, SEA = H + TOP, FLOOR = SEA + 14, SHELL_BOTTOM = FLOOR + 10;
const ARENA = { x1: 2682 - OX, x2: 4087 - OX };

/** The fixture rows with the repairs applied: [{x1,y1,x2,y2, glyph}] in real coordinates. */
function rowsWith(repairs) {
  const rows = SRC.map((r) => r.split(""));
  for (const r of repairs)
    for (let y = r.y1; y <= r.y2; y++)
      for (let x = r.x1; x <= r.x2; x++)
        if (rows[y - 2236]?.[x - OX] !== undefined) rows[y - 2236][x - OX] = r.glyph;
  return rows.map((r) => r.join(""));
}

function terrain(rows) {
  const t = [
    { x1: X1 - 4, y1: SHELL_TOP - 3, x2: X2 + 4, y2: SHELL_TOP - 1, tile: "LihzahrdBrick" },
    { x1: X1 - 4, y1: SHELL_BOTTOM + 1, x2: X2 + 4, y2: SHELL_BOTTOM + 3, tile: "LihzahrdBrick" },
    { x1: X1 - 4, y1: SHELL_TOP, x2: X1 - 1, y2: SHELL_BOTTOM, tile: "LihzahrdBrick" },
    { x1: X2 + 1, y1: SHELL_TOP, x2: X2 + 4, y2: SHELL_BOTTOM, tile: "LihzahrdBrick" },
    { x1: X1, y1: SHELL_TOP, x2: X2, y2: SHELL_BOTTOM, clear: true },
    { x1: X1, y1: SHELL_TOP, x2: X2, y2: CEIL, tile: "Ash" },
    { x1: X1, y1: FLOOR, x2: X2, y2: SHELL_BOTTOM, tile: "Ash" },
    // The sea: west of the fixture at its lava rows' height, east of it a little lower than the real pools.
    { x1: X1, y1: SEA - 2, x2: -1, y2: FLOOR - 1, liquid: "lava" },
    { x1: 0, y1: SEA, x2: W - 1, y2: FLOOR - 1, liquid: "lava" },
    { x1: W, y1: 9, x2: X2, y2: FLOOR - 1, liquid: "lava" },
    { x1: W, y1: 0, x2: ARENA.x2, y2: 0, tile: "Stone" },
  ];
  const kind = (c) => {
    switch (c) {
      case "#": case "P": case "|": return { tile: "Stone" };
      case "=": return { tile: "Platforms" };
      case "%": return { tile: "Hellstone" };
      case "L": return { liquid: "lava" };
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
      t.push({ x1: x, y1: y + TOP, x2, y2: y + TOP, ...k });
      x = x2 + 1;
    }
  }
  // Under the fixture: what is solid in its bottom row goes on down to the floor (rock, not a floating crust).
  const last = rows[H - 1];
  for (let x = 0; x < W; x++) if ("#%/\\_rqP".includes(last[x])) t.push({ x1: x, y1: SEA, x2: x, y2: FLOOR - 1, tile: "Ash" });
  return t;
}

const items = (beenades = 32, extra = []) => [
  { name: "Musket" }, { name: "Platinum Bow" }, { name: "Bee Keeper" }, { name: "Light's Bane" }, { name: "Nightmare Pickaxe" },
  { name: "Musket Ball", count: 775 }, { name: "Hellfire Arrow", count: 87 }, { name: "Jester's Arrow", count: 40 },
  { name: "Wooden Arrow", count: 481 }, { name: "Beenade", count: beenades }, { name: "Lesser Healing Potion", count: 72 },
  { name: "Bottled Honey", count: 6 }, { name: "Stone Block", count: 999 }, { name: "Healing Potion", count: 11 },
  { name: "Guide Voodoo Doll" }, ...extra,
];

const attack = (weapon, over = {}) => ({
  target: "boss", weapon, ammo: weapon === "Musket" ? "Musket Ball" : "auto", strategy: "auto", kill_minions: true,
  heal_below: 0.75, retreat_below: 0, arena: ARENA, ...over,
});

/** Steps: the doll thrown west off the tip, then the fight. `first` = seconds of Musket before the Beenades (0: Musket only). */
const steps = (first, over = {}, before = []) => [
  { method: "move_to", params: { x: 13, y: -1, tolerance: 0 }, timeout_s: 30, stop_unless_succeeded: true },
  { method: "dev_setup", params: { spawn: [{ npc: "Guide", x: 60, y: -1 }] }, wait: false },
  { await: "time", timeout_s: 1 },
  { method: "drop_item", params: { item: "Guide Voodoo Doll", direction: "left" }, wait: false },
  { await: "boss_visible", timeout_s: 60 },
  ...before,
  ...(first > 0
    ? [{ method: "attack", params: attack("Musket", over), run_s: first },
       { method: "attack", params: attack("Beenade", over), run_s: 600, stop_when_done: true }]
    : [{ method: "attack", params: attack("Musket", over), run_s: 600, stop_when_done: true }]),
];

const setup = (over = {}) => ({
  x: 13, y: -1, clear_hostiles: true, clear_items: true, clear_inventory: true, clear_buffs: true, items: items(),
  wear: ["Ancient Gold Helmet", "Ancient Shadow Scalemail", "Ancient Shadow Greaves", "Shackle", "Hermes Boots", "Aglet", "Cloud in a Bottle"],
  hook: "Grappling Hook", life_max: 400, life: 400, god: false, hardmode: false, no_spawns: false,
  despawn: ["Guide", "Wall of Flesh"],
  // The player built this bridge and walked it more than once: its rows are on the map.
  forget_map: true, reveal_map: { x1: 0, y1: -16, x2: ARENA.x2, y2: 8 }, ...over,
});

const obsidian = { buffs: [{ name: "Obsidian Skin", seconds: 240 }] };

function scenario(name, why, repairs, variants) {
  return {
    name, why, anchor: { dx: -1530, above_bottom: 148 }, terrain: terrain(rowsWith(repairs)), setup: setup(), settle_s: 1,
    steps: steps(0), expect: { alive: true },
    bench_items: ["Musket Ball", "Beenade", "Healing Potion", "Lesser Healing Potion", "Bottled Honey"],
    benchmark: { repeat: 5, variants },
  };
}

const variants = [
  { label: "as the real fight: Musket at once", steps: steps(0) },
  { label: "Musket 20 s, then 32 Beenades", steps: steps(20) },
  { label: "Musket 20 s, then 32 Beenades, Obsidian Skin", steps: steps(20), setup: obsidian },
  // The first seconds: instance 0's attack started late (the first call failed "no boss is alive").
  { label: "Musket 20 s, then 32 Beenades, attack 8 s late", steps: steps(20, {}, [{ await: "time", timeout_s: 8 }]) },
];

/** The repairs for the real bridge (docs/bosses/wall-of-flesh.md, "The real bridge"): real coordinates. */
export const REPAIRS = [
  // The ruined house on the row at x2829-2853: its roof (row 2248) and everything down to the row, the blocked column
  // x2842 and the block at (2844,2251) included.
  { x1: 2826, y1: 2240, x2: 2856, y2: 2251, glyph: "." },
  // The first house (x2757-2780): its floor 4 rows over the bridge row and the storey above it.
  { x1: 2755, y1: 2240, x2: 2783, y2: 2251, glyph: "." },
  // Single blocks standing on the row, and the hole and half block in it.
  { x1: 2788, y1: 2251, x2: 2788, y2: 2251, glyph: "." },
  { x1: 2862, y1: 2251, x2: 2862, y2: 2251, glyph: "." },
  { x1: 2884, y1: 2251, x2: 2884, y2: 2251, glyph: "." },
  { x1: 2948, y1: 2251, x2: 2948, y2: 2251, glyph: "." },
  { x1: 2933, y1: 2252, x2: 2933, y2: 2252, glyph: "#" },
  { x1: 2785, y1: 2252, x2: 2785, y2: 2252, glyph: "#" },
];

/** build_platforms over the real row, natural spawns off: the row exists already (nothing to place), so only the
 * end-of-build sweep can clear the corridor; then check_bridge must find nothing that blocks. */
function buildScenario() {
  const x1 = ARENA.x1, x2 = 2960 - OX;
  return {
    name: "build_platforms clear_above 6 over the real bridge tip: the final sweep clears walls and bumps the build passed over",
    why: "Instance 0's hellbridge kept a 3-high wall (x2842), five single blocks and two house roofs in the Wall of Flesh's corridor: build_platforms clears only the columns it builds past, and where the row already existed (a ruined house's floor, natural rock) there was nothing to build. Now a last pass sweeps the whole span and the result lists what it could not clear. Here every obstacle is plain stone (the real wall was protected: that one is reported, not mined).",
    anchor: { dx: -1530, above_bottom: 148 }, terrain: terrain(rowsWith([])),
    setup: setup({ no_spawns: true, items: [{ name: "Nightmare Pickaxe" }, { name: "Stone Block", count: 999 }] }), settle_s: 1,
    steps: [
      { method: "check_bridge", params: { x1, x2, y: -1 }, wait: false, expect_reply: { blocked: true, clear: false } },
      { method: "build_platforms", params: { x1, x2: 150, y: 0, item: "Stone Block", clear_above: 6 }, timeout_s: 900 },
      { method: "build_platforms", params: { x1: 151, x2, y: 0, item: "Stone Block", clear_above: 6 }, timeout_s: 900 },
      { method: "check_bridge", params: { x1, x2, y: -1 }, wait: false, print_reply: true, expect_reply: { blocked: false } },
    ],
    expect: { alive: true, task: "succeeded" },
  };
}

/** Instance 0's window (client.log "Device Created ... Width: 1363, Height: 1360"): drawn at the forced minimum zoom
 * 1.133, ~75 tiles across. Every earlier Wall of Flesh benchmark ran at 1920x1080 (120 tiles): it saw the wall 44-60
 * tiles away where the real player saw nothing. */
export const REAL_SCREEN = { width: 1363, height: 1360 };

/** The second real fight's kit, with what the coordinator asked to compare: 1400 Musket Balls, 152 Hellfire Arrows,
 * Beenades / Grenades as given. */
/** pad: five stacks before the thrown weapons, so they sit in the main inventory (slot 10+) as in instance 0: holding
 * one swaps it into the held hotbar slot, which parks the Musket in its place (the third real fight's silent Musket). */
const kit = ({ beenades = 0, grenades = 0, lesser = 72, healing = 11, pad = false } = {}) => [
  { name: "Musket" }, { name: "Platinum Bow" }, { name: "Bee Keeper" }, { name: "Light's Bane" }, { name: "Nightmare Pickaxe" },
  ...(pad ? [{ name: "Torch", count: 99 }, { name: "Rope", count: 99 }, { name: "Wood", count: 99 }, { name: "Gel", count: 99 },
    { name: "Mushroom", count: 5 }] : []),
  { name: "Musket Ball", count: 999 }, { name: "Musket Ball", count: 401 }, { name: "Hellfire Arrow", count: 152 },
  { name: "Jester's Arrow", count: 40 }, ...(beenades ? [{ name: "Beenade", count: beenades }] : []),
  ...(grenades ? [{ name: "Grenade", count: grenades }] : []),
  ...(lesser ? [{ name: "Lesser Healing Potion", count: lesser }] : []), { name: "Bottled Honey", count: 6 },
  ...(healing ? [{ name: "Healing Potion", count: healing }] : []),
  { name: "Guide Voodoo Doll" },
];

const MUSKET = { weapon: "Musket", ammo: "Musket Ball" };
const listAttack = (weapons) => ({
  target: "boss", weapons, strategy: "auto", kill_minions: true, heal_below: 0.75, retreat_below: 0, arena: ARENA,
});
/** As instance 0 plays it: the boss items reserved from auto-defend, the Musket held. */
const REAL_PREP = [
  { method: "set_reflexes", params: { auto_defend: true, weapon: "Musket", ammo: "Musket Ball", quick_heal_threshold: 0.75,
    reserve_ammo: ["Beenade", "Grenade", "Hellfire Arrow", "Jester's Arrow"] }, wait: false },
  { method: "select_hotbar", params: { slot: 0 }, wait: false },
];

/** The doll, then the attacks: `fights` = [[params, run_s], ...], the last one runs to the end. `prep`: steps first. */
const flow = (fights, prep = []) => [
  ...prep,
  ...steps(0).slice(0, 5),
  ...fights.map(([params, run], i) => i === fights.length - 1
    ? { method: "attack", params, run_s: 600, stop_when_done: true }
    : { method: "attack", params, run_s: run }),
];

function sightScenario() {
  const sc = scenario(
    "wall of flesh on the repaired real bridge with instance 0's REAL screen (1363x1360): which weapon plan wins",
    "The second real fight was lost at 23%: with keep_distance 44 the run kept the wall 50-70 tiles behind, out of the real window's sight (75 tiles across at zoom 1.133), for ~80 s without a shot; the dev instances ran at 1920x1080 and saw it all along. The runner now keeps the wall inside the view. This compares the weapon plans at the real screen size: the old plan (Musket 20 s, then 32 Beenades), Beenades first, the weapons list, Musket only, Hellfire Arrows, 16/19 Beenades, 40 Grenades.",
    REPAIRS, []);
  sc.setup = setup({ items: kit({ beenades: 32 }), screen: REAL_SCREEN });
  const v = (label, fights, items, extra = {}) => ({ label, steps: flow(fights), setup: { items, screen: REAL_SCREEN, ...extra } });
  const ironskin = { buffs: [{ name: "Ironskin", seconds: 480 }] };
  const vr = (label, fights, items, extra = {}) => ({ label, steps: flow(fights, REAL_PREP), setup: { items, screen: REAL_SCREEN, ...extra } });
  const GRENADES = [{ weapon: "Grenade" }, MUSKET], GBOW = [{ weapon: "Grenade" }, { weapon: "Platinum Bow", ammo: "Hellfire Arrow" }, MUSKET];
  sc.steps = flow([[listAttack([{ weapon: "Beenade" }, MUSKET]), 0]]);
  sc.bench_items = ["Musket Ball", "Beenade", "Grenade", "Hellfire Arrow", "Healing Potion", "Lesser Healing Potion", "Bottled Honey"];
  sc.benchmark = {
    repeat: 5, variants: [
      v("(a) Musket 20 s, then 32 Beenades (the plan so far)", [[attack("Musket"), 20], [attack("Beenade"), 0]], kit({ beenades: 32 })),
      v("(b) 32 Beenades first (attack weapon Beenade, fallback)", [[attack("Beenade"), 0]], kit({ beenades: 32 })),
      v("(c) weapons list: 32 Beenades, then Musket", [[listAttack([{ weapon: "Beenade" }, MUSKET]), 0]], kit({ beenades: 32 })),
      v("(d) Musket only, 1400 balls", [[listAttack([MUSKET]), 0]], kit()),
      v("(e) weapons list: Platinum Bow + 152 Hellfire, then Musket", [[listAttack([{ weapon: "Platinum Bow", ammo: "Hellfire Arrow" }, MUSKET]), 0]], kit()),
      v("(f) weapons list: 19 Beenades, then Musket", [[listAttack([{ weapon: "Beenade" }, MUSKET]), 0]], kit({ beenades: 19 })),
      v("(f2) weapons list: 16 Beenades, then Musket", [[listAttack([{ weapon: "Beenade" }, MUSKET]), 0]], kit({ beenades: 16 })),
      v("(g) weapons list: 40 Grenades, then Musket", [[listAttack([{ weapon: "Grenade" }, MUSKET]), 0]], kit({ grenades: 40 })),
      // No Beenades (the Queen Bee rematch failed): what helps then.
      v("(i) weapons list: 40 Grenades, Platinum Bow + 152 Hellfire, then Musket", [[listAttack(GBOW), 0]], kit({ grenades: 40 })),
      v("(i-IS) the same + Ironskin", [[listAttack(GBOW), 0]], kit({ grenades: 40 }), ironskin),
      v("(g-IS) 40 Grenades, then Musket + Ironskin", [[listAttack(GRENADES), 0]], kit({ grenades: 40 }), ironskin),
      v("(g-L) 40 Grenades, then Musket, only Lesser Healing Potions (72)", [[listAttack(GRENADES), 0]], kit({ grenades: 40, healing: 0 })),
      v("(g-H) 40 Grenades, then Musket, only Healing Potions (20)", [[listAttack(GRENADES), 0]], kit({ grenades: 40, lesser: 0, healing: 20 })),
      v("(d-IS) Musket only + Ironskin", [[listAttack([MUSKET]), 0]], kit(), ironskin),
      // The third real fight: thrown weapons in the main inventory, the Musket held, reserve_ammo as instance 0.
      vr("(r0) as instance 0: 40 Grenades, then Musket", [[listAttack(GRENADES), 0]], kit({ grenades: 40, pad: true }), ironskin),
      vr("(r21) as instance 0: 21 Beenades, 40 Grenades, then Musket", [[listAttack([{ weapon: "Beenade" }, { weapon: "Grenade" }, MUSKET]), 0]],
        kit({ beenades: 21, grenades: 40, pad: true }), ironskin),
      v("(h) weapons list: 19 Beenades, 40 Grenades, then Musket", [[listAttack([{ weapon: "Beenade" }, { weapon: "Grenade" }, MUSKET]), 0]], kit({ beenades: 19, grenades: 40 })),
    ],
  };
  return sc;
}

/** Each entry of a weapons list fires: 3 Beenades, 3 Grenades in the main inventory, the Musket held, god mode (the
 * fight only has to run 40 s): afterwards both stacks are gone and Musket Balls were spent. */
function listFiresScenario() {
  const sc = scenario(
    "attack weapons list: every entry fires (thrown stacks in the main inventory, the Musket held)",
    "Instance 0's third Wall of Flesh fight: after the Beenades and Grenades (swapped in from the main inventory) ran out, the list went on with the Musket but it never fired for 100+ s (ammo unchanged): the held-item lease took the Musket's new slot for the Grenades' old one and answered 'held' for the empty hand. A fresh attack fired at once.",
    REPAIRS, []);
  delete sc.benchmark;
  delete sc.bench_items;
  sc.setup = setup({ items: kit({ beenades: 3, grenades: 3, pad: true }), screen: REAL_SCREEN, god: true });
  sc.steps = [...flow([[listAttack([{ weapon: "Beenade" }, { weapon: "Grenade" }, MUSKET]), 0]], REAL_PREP).slice(0, -1),
    { method: "attack", params: listAttack([{ weapon: "Beenade" }, { weapon: "Grenade" }, MUSKET]), run_s: 40 }];
  sc.expect = { inventory: { Beenade: 0, Grenade: 0, "Musket Ball": "<1380" } };
  return sc;
}

const out = (file, sc) => fs.writeFileSync(path.join(HERE, "scenarios", file), JSON.stringify(sc, null, 1) + "\n");

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  out("139-wof-real-bridge.json", scenario(
    "wall of flesh on the REAL bridge tip (instance 0's lost fight): the doll at (2683,2251), ruined houses on the row",
    "Instance 0 lost its first Wall of Flesh fight: the doll thrown at the bridge's west tip, attack Musket at once, ~0 damage in 40 s (7970/8000), caught at x~2840 only 160 tiles from the tip, dragged under the bridge into lava, dead. The fixture wof_bridge_tip_real (x2670-2960) shows why the clean test bridge never saw it: a ruined house stands ON the bridge row at x2829-2853 (roof 4 rows up, a solid column at x2842 on the row), another at x2757-2780, single blocks on the row. This scenario rebuilds that end (scenario (0,0) = real (2670,2252)) and runs the same calls with the exact kit, natural spawns on.",
    [], variants));
  out("139-wof-real-bridge-repaired.json", scenario(
    "wall of flesh on the real bridge tip, REPAIRED: both ruined houses and the blocks on the row mined away, holes filled",
    "The same scene as 139-wof-real-bridge with the repair list of docs/bosses/wall-of-flesh.md applied (the houses at x2755-2783 and x2826-2856 cleared from the row up, the single blocks at x2788/2862/2884/2948 removed, the hole at x2933 and the half block at x2785 filled): what the next real attempt looks like.",
    REPAIRS, variants));
  out("139-wof-real-bridge-build-sweep.json", buildScenario());
  out("140-wof-real-bridge-real-screen.json", sightScenario());
  out("141-attack-weapons-list-every-entry-fires.json", listFiresScenario());
}
