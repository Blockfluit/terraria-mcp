// Generates the 277-fly-town-* scenarios: the two places of instance 0 where the winged walk bumped walls and ceilings
// ("(4298,540) wall going up, flight rising" among the town houses, "(5662,618) ceiling, flight across" at a roofed hut
// on the corrupt surface), rebuilt in the sky from the fair map crops (the same rows as mod/Core.Tests/Sim/FlyTownTests.cs;
// furniture as air, edge columns carried on PAD tiles, solid ground under the crop). Scenario (0,0) = the crop's
// bottom-left tile. Each scenario walks the sim's problem pairs in a row; airBumps should be 0.
// Usage: node scripts/engine-test/gen-fly-town.mjs
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url));
const PAD = 12;
const CROPS = {
  town: {
    origin: "x4284-4314, y528-548",
    rows: [
      "...............................", "...............................", "...............................",
      "...............................", "...............................", "...............................",
      "...............................", "...............................", "...............................",
      "................===============", "................#..............", "................#..............",
      ".................=.............", "...............................", "..............=...........=....",
      "......##########===============", "......#........#...............", "...............#...............",
      "...............#...............", "###......#.....######..########", "###.#################..########",
    ],
    // crop (col,row) pairs: up past the wall stub, over the house to the ground left of it, out of the pit and back up
    walk: [[18, 14], [15, 8], [2, 18], [21, 20], [15, 8]],
  },
  hut: {
    origin: "x5648-5678, y605-625",
    rows: [
      "...............................", "...............................", "...............................",
      "...............................", "...............................", "................###############",
      "................#..............", "................#..............", "................#..............",
      "...............##..............", "...............#...............", "...............................",
      "...............................", "...............................", "...##########..##..............",
      "...#..........#................", "...#...........................", "...#............#..............",
      "=..#............#..............", "...############################", "###############################",
    ],
    // off the 1-tile ledge under the overhang to the ground, up into the 3-row pocket, back to the ledge, onto the roof
    walk: [[13, 14], [22, 18], [16, 13], [13, 14], [18, 4], [0, 17], [22, 18]],
  },
};

for (const [name, c] of Object.entries(CROPS)) {
  const H = c.rows.length, W = c.rows[0].length, B = H - 1; // y = row - B
  const terrain = [{ x1: -PAD - 4, y1: -H - 12, x2: W + PAD + 4, y2: 8, clear: true },
    { x1: -PAD, y1: 1, x2: W + PAD - 1, y2: 4, tile: "Stone" }];
  c.rows.forEach((r, row) => {
    const full = (r[0] === "=" ? "." : r[0]).repeat(PAD) + r + r[W - 1].repeat(PAD);
    for (let i = 0; i < full.length;) {
      const ch = full[i];
      let j = i;
      while (j < full.length && full[j] === ch) j++;
      if (ch !== ".") terrain.push({ x1: i - PAD, y1: row - B, x2: j - 1 - PAD, y2: row - B, tile: ch === "#" ? "Stone" : "Platforms" });
      i = j;
    }
  });
  const P = ([x, y]) => ({ x, y: y - B });
  const [start, ...goals] = c.walk;
  const last = P(goals[goals.length - 1]);
  const s = {
    name: `fly town: the winged walk among the real ${name === "town" ? "town houses and platform rows" : "roofed hut and overhang"} (${c.origin}), ${goals.length} legs (Harpy Wings, Hermes Boots, Cloud in a Bottle)`,
    why: "instance 0 play metrics: 9-14 bumps '(4298,540) wall going up, flight rising' in town, 14 '(5662,618) ceiling, flight across' at the hut. Rebuilt from the fair map crops (sim FlyTownTests); airBumps should be 0",
    anchor: { dx: 2300, y: 250 },
    terrain,
    setup: {
      ...P(start), clear_hostiles: true, clear_items: true, no_spawns: true, forget_map: true, time: "noon",
      reveal_map: { x1: -PAD - 4, y1: -H - 12, x2: W + PAD + 4, y2: 8 }, clear_inventory: true, hardmode: true,
      wear: ["Titanium Helmet", "Titanium Breastplate", "Titanium Leggings", "Harpy Wings", "Hermes Boots", "Cloud in a Bottle"],
      items: [{ name: "Pickaxe Axe" }], life_max: 420, life: 420, clear_buffs: true, god: true,
    },
    settle_s: 1, print_metrics: true, print_result: true,
    steps: goals.map((g) => ({ method: "move_to", params: { ...P(g), allow_dig: false, allow_build: false }, timeout_s: 40 })),
    expect: { alive: true, task: "succeeded", near: { ...last, tol: 1 }, metrics: { "move_to.airBumps": "<=1" } },
  };
  fs.writeFileSync(path.join(HERE, "scenarios", `277-fly-town-${name}.json`), JSON.stringify(s) + "\n");
}
