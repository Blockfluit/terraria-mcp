import { z } from "zod";
import { getPlaybook, listPlaybooks } from "./playbooks.js";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import type { CallToolResult } from "@modelcontextprotocol/sdk/types.js";
import { ModError, type ModEvent } from "./connection.js";
import { PlanMemory, compactPlans } from "./compact.js";

/** The subset of ModConnection the tools need (lets tests pass a fake). */
export interface ModClient {
  call(method: string, params?: object, timeoutMs?: number): Promise<unknown>;
  drainEvents(): ModEvent[];
}

/** MCP server identity reported in the initialize handshake. */
export const SERVER_INFO = { name: "terraria", version: "0.1.0" } as const;

export const SERVER_INSTRUCTIONS = `You control the user's own Terraria character through the LlmPlayer mod.
- Control: action tools need AI mode. Call request_control to switch it on yourself; the user can also hand control over with the toggle key (default Insert). The user pressing Insert takes control back at once and cancels the current task; after that request_control is refused until the user hands control over again — respect that, stop, and ask them. Dying cancels the current task (reason player_died) but you keep control; while dead, task-starting tools are refused with player_dead until the respawn. Falling to death past a visible rope (a missed grab, a broken old rope), a reflex steers onto it and grabs it whatever task runs (reflex event rope_catch). Buried: when Sand, Silt or Slush lands in your body (Suffocation: 20 life a second while the hitbox is in one; it falls when the block under it is mined, and hanging pockets come down when a tile beside them changes) a reflex mines the blocks in the body with your best pickaxe at once, the head's row first, walks out to the open side and clear of the columns that fell, over every task and when idle (reflex events unbury / unbury_end {mined, lifeLost}, recent event \"reflex: buried … digging out\"); a body stuck in other blocks for half a second is dug out the same way. Fire: Hellstone, Hellstone Brick and Meteorite burn on touch (Burning: 30 life a second for as long as you stand on or press against one) unless you have an Obsidian Skull (or an upgrade of it) or the Obsidian Skin buff; without that, no tool stands on or touches them (tiles with no cold stand in reach are skipped / refused with the remedy), and if you burn anyway (or are in lava) a reflex walks you off to the nearest safe stand whatever task runs (reflex event burn_escape; a task that keeps going back is stopped; during a fight it only steps off to a cold stand within 4 tiles, else the fight goes on and a recent event \"BURNING in a fight\" tells you). Spikes (temple Wooden Spikes: 80 a touch, again every immunity window) get the same step-off when you stand on or against them (burn_escape with \"on spikes\" in its message). With the Obsidian Skin buff mining in lava is allowed while it lasts; at 30 s left (+2 s per row of lava over your head) a reflex takes you out of the lava and tasks in lava stop.
- Coordinates: absolute tile coordinates, y grows DOWNWARD (smaller y = higher up). The player's position (x,y) is the bottom-left tile of its 2-wide x 3-tall body (feet-left): it occupies x..x+1, y-2..y, standing on tile row y+1.
- Fair vision: you only see what the player could see. '?' in get_map = unknown/unrevealed tiles; find/get_entities only report visible things (exception: get_state lists every living boss, as the vanilla boss health bar does).
- Actions start asynchronous tasks and return immediately. Only one task runs at a time; starting a new one cancels the old. Follow an action with wait_for_task (blocks until done) or get_task (poll).
- Batch: each of your think-act cycles costs seconds of game time. When the next few actions don't depend on what you will see (walk there, mine, craft, place, walk back), send them as ONE run_plan with stop_on/pause_on conditions (e.g. "life_below:0.5", "damage_above:80"); change it with edit_plan if things change.
- Think ahead: the character stands still while you think after a plan ended. Instead: run_plan -> wait_for_task {wake: "steps_left:1"} (returns while the plan still runs, with the plan view) -> think -> edit_plan {if_version, append: [next steps], wake: "steps_left:1"} -> repeat, so the queue never runs dry.
- Suggested loop: observe (state + entities + plan + recent events in ONE call; send independent reads in one message) -> get_map if needed -> pick an action -> wait_for_task -> repeat. Check events in results (damage taken, control changes).
- Never breaks protected tiles (furniture, chests, doors, stations, NPC houses, spawn area; your own tombstones and world loot such as pots are not protected anywhere), never attacks town NPCs/critters, never teleports or spawns items.
- Call set_nameplate once with your model name (e.g. 'Claude Opus 5.5').`;

const COORDS =
  " Coordinates are absolute tiles, y grows downward; player position = feet-left tile of its 2x3 body.";
const STARTS_TASK =
  " Starts an async task and returns immediately: follow with wait_for_task (or get_task). " +
  "Replaces any running task. Fails with user_has_control unless the user pressed Insert to hand over control.";
const INSTANT_ACTION =
  " Instant action (no task). Fails with user_has_control unless the user pressed Insert to hand over control.";
/** How tasks that pick things up report a full inventory. */
const FULL_INVENTORY =
  "Inventory full: drops that don't fit (all 50 main slots taken, nothing to stack onto; " +
  "see freeSlots in get_state / get_inventory) stay on the ground, and the task's reason ends with \"inventory full, not picked up (most valuable first): <item> (<sell value>, rarity N) at (x,y), …; " +
  "cheapest stacks: Dirt Block 250 (0 c, slot 12), …\" (plus an inventory_full event per item with value, rarity and the 2 cheapest stacks): if an item is worth more to you, drop_item {trash: true} a cheap stack and pick_up_items again. " +
  "set_reflexes trash_when_full makes room for valuables automatically (and for any drop selling for at least 1 silver and twice the listed stack). " +
  "Digging (move_to, explore_caves, dig_shaft, explore with ignore_junk) trashes dug junk (Dirt/Mud/Stone/Silt/Ash… Block) that takes a new slot right after pickup while only 5 main slots are free (vanilla trash slot; " +
  "junk stacking onto a stack you carry is kept up to 250 (Cobweb 100), the excess trashed, and a bigger stack you brought along doesn't grow past what you carried at the task's start (dug blocks refill what bridging used of it); " +
  "a recent event says so once, the reason lists it), and its sweeps leave such junk lying. " +
  "Every task's reason also ends with \"left behind: <item> (<value>) at (x,y) N tiles, …\" for visible drops worth something within 12 tiles that it didn't collect (most valuable first): decide whether they are worth a pick_up_items. " +
  "Inside a run_plan each step gets one short line instead (\"drops left: N within 12 tiles, top <2 most valuable> at (x,y); " +
  "K auto-pickup skips\"), shown only on the last finished step of a compact plan view; " +
  "get_state nearbyDrops lists them all. ";

const TOGGLE_HINT =
  "The user is driving. Call request_control to take control; " +
  "if it is refused (the user took control back with Insert), stop and ask the user to press Insert when they want you to continue. " +
  "Observation tools still work meanwhile.";

const int = () => z.number().int();
/** One item of a chest items list: a name (all of it) or {name, count}. */
const ITEM_ENTRY = z.union([z.string().min(1), z.object({ name: z.string().min(1), count: int().min(1).optional() })]);
/** talk_to_npc / buy: the NPC by entity_id or by name, exactly one. */
const oneNpc = (a: Record<string, unknown>) =>
  (a.entity_id === undefined) === (a.name === undefined) ? "give exactly one of entity_id or name" : undefined;
const tileX = () => int().describe("Absolute tile x");
const tileY = () => int().describe("Absolute tile y (grows downward)");

const POLL_MS = 250;
/** wait_for_task's wake (mirrors Core PlanWake in the mod). */
const WAKE_RE = /^(task_done|step_done|plan_paused|steps_left:(1?\d|20))$/;
const wake = () =>
  z
    .string()
    .regex(WAKE_RE, 'wake must be "task_done", "step_done", "plan_paused" or "steps_left:N" (N 0..20)')
    .optional()
    .describe('When a wait on a RUNNING plan returns early: "steps_left:N" (once at most N steps are left to start; ' +
      'steps_left:0 = the last step started; if that already holds when the wait begins, after the next step finishes), "step_done" (after each finished step), "plan_paused" / "task_done" (default: only when it ends or pauses)');
const COMPACT_DOC =
  " Plan views come COMPACT by default: steps as one line each (\"3 done mine 4.2s: <short reason>\"), only the steps that changed since you last saw that plan (unchangedSteps counts the rest), results only for a newly finished last step and failed steps (results: {\"<step>\": ...}); " +
  "verbose: true gives every step with its result.";
const WAKE_DOC =
  ' THINK AHEAD: wake "steps_left:1" (or "step_done") returns while the plan still runs ({timed_out: false, woke: "<why>", plan_running: true, report: the running plan with its view, next: what to do}); ' +
  'decide the next steps then and edit_plan {if_version, append} before the queue runs dry: appended steps chain on with no stop (even onto the running last step), and the character never stands idle while you think. ' +
  'An append that arrives within 5 s after the plan ran to its end (nothing else started meanwhile) still continues it as the same plan (reply continued). ' +
  'Every wait also returns when the plan or task ends or pauses.';
const MAX_WAIT_S = 300;
const TASK_STATUSES = ["running", "succeeded", "failed", "cancelled", "paused"] as const;

/** Methods a run_plan step may use (mirrors CommandPlan.Allowed in the mod). */
export const PLAN_METHODS = [
  "move_to", "explore", "explore_caves", "dig_shaft", "mine", "mine_area", "mine_vein", "chop_tree", "collect",
  "pick_up_items", "place", "plant", "blast", "build_platforms", "build_house", "shelter", "attack", "wait",
  "use_item", "craft", "equip", "unequip", "select_hotbar", "swap_slots", "drop_item", "open_chest", "close_chest",
  "chest_deposit", "chest_withdraw", "loot_chest", "door", "use_bed", "talk_to_npc", "buy", "sell", "nurse_heal", "fish",
  "catch", "cut_plants", "reforge",
  "set_reflexes", "cancel_task",
] as const;

const CONDITIONS =
  'Conditions (strings): "hit" (you take any damage, even 1 from a slime), "hits_above:K" (more than K hits since the plan started/resumed), "damage_above:D" (more than D total damage taken since the plan started/resumed), "life_below:F" (life fraction, ' +
  'e.g. life_below:0.5), "boss" (a boss appears), "event" (a world event starts: blood moon, goblin army, eclipse...), "inventory_full" (a drop did not fit / no free slot left), "hostile_near:N" (a visible hostile within N tiles, 1-100, that can get at you: its body can reach you or it can shoot you; ' +
  'one walled off does not count), "death", "night" (night falls), "day" (the sun rises). ' +
  'hit/hits_above/damage_above/boss/event/inventory_full/night/day compare with the moment the plan started or resumed. ' +
  'Advice: "hit" and a wide hostile_near fire for every slime while auto-defend already handles those; ' +
  'for "stop when it gets dangerous" use life_below + damage_above (e.g. ' +
  'pause_on ["life_below:0.5", "damage_above:80"]).';

const planStep = () =>
  z.object({
    method: z.enum(PLAN_METHODS).describe("A task-starting or instant action tool name"),
    params: z.record(z.string(), z.unknown()).optional().describe("That tool's params, exactly as you would call it"),
    when: z
      .object({
        life_above: z.number().gt(0).lt(1).optional().describe("Run only above this life fraction"),
        has_item: z.object({ name: z.string().min(1), count: int().min(1).optional() }).optional().describe("Run only with at least count (default 1) of this item"),
        near: z.object({ x: int(), y: int(), r: int().min(0).max(500).optional() }).optional().describe("Run only within r (default 5) tiles of x,y (feet-left tile)"),
        not_event: z.string().min(1).optional().describe('Run only while this world event is not on (e.g. "blood moon"; "any" = no event)'),
        max_age_s: z.number().positive().optional().describe("Stale after this many game seconds since it was planned (run_plan or the edit that added it)"),
      })
      .optional()
      .describe("Guard checked right before the step starts"),
    on_guard_fail: z.enum(["skip", "pause"]).optional().describe('A failed guard skips the step or pauses the plan (default "pause")'),
    on_fail: z
      .enum(["stop", "skip", "pause"])
      .optional()
      .describe('When the step is refused (missing_item, nothing to sell, not reachable...) or its task fails: "stop" fails the plan there (default), "skip" marks it skipped with the reason and goes on, "pause" pauses the plan at it'),
  });

const conditions = (what: string) => z.array(z.string().min(1)).max(8).optional().describe(what);

type Shape = Record<string, z.ZodType>;

interface ToolDef {
  name: string;
  description: string;
  shape?: Shape;
  readOnly?: boolean;
  /** Extra validation beyond the schema; returns an error message or undefined. */
  check?: (args: Record<string, unknown>) => string | undefined;
  /** Takes wake / wait_s: after the mod's reply, waits like wait_for_task in the same call (not sent to the mod). */
  waits?: boolean;
  /** Plan views in the reply are compacted (compact.ts) unless verbose: true (not sent to the mod). */
  compact?: boolean;
}

const TOOLS: ToolDef[] = [
  // Control
  {
    name: "get_control",
    description: "Who is driving the character: {driver: 'user'|'ai'}. Only 'ai' lets action tools work.",
    readOnly: true,
  },
  {
    name: "request_control",
    description:
      "Switch AI mode on so action tools work: {driver, granted, reason?}. " +
      "Refused (granted false, with the reason) after the user took control back with Insert — then only the user can hand it over again, so ask them — and while the player is dead.",
  },

  {
    name: "set_nameplate",
    description:
      "Set the name tag drawn above the character while the AI drives: {text, subtitle?} -> {text, subtitle, saved, shown}. " +
      "Call it once with your own model name (e.g. " +
      "text 'Claude Opus 5.5'); it is kept across game reloads. " +
      "Below the text it shows the subtitle if given, else the current task. " +
      "Purely visual (no game effect). Text max 40 characters, newlines and control characters become spaces. " +
      "Works whoever drives.",
    shape: {
      text: z.string().min(1).max(40).describe("The label, e.g. your model name 'Claude Opus 5.5'"),
      subtitle: z.string().max(40).optional().describe("Small second line, e.g. 'AI'; omit to show the current task instead"),
    },
  },

  // Observation
  {
    name: "get_state",
    description:
      "Player status: position {x,y}, life/mana/defense, buffs, held item, freeSlots (empty main inventory slots of 50; " +
      "at 0 new items that don't stack are left on the ground), time of day, biome, depth layer, spawn point, driver, lastSave {saving, at, agoS, reason, saved, seconds, error} (the last save of player, map and world this session: autosaved right after a boss/event kill and every 10 minutes, " +
      "or save_game), current task and recent events (damage, kills, pickups, deaths; " +
      "drained by each get_state). Optional fields, present only when relevant: fireImmunity {hotBlocks, lava, lavaCharmSeconds?, burning?, onFire?, note?} (in the Underworld, with any such immunity, or while burning: hotBlocks = immune to the Burning debuff of Hellstone / Meteorite (Obsidian Skull and upgrades, " +
      "Obsidian Skin buff), lava = immune to lava (Obsidian Skin buff); " +
      "decide with it whether to drink the potion before mining Hellstone), lavaImmune {secondsLeft, inLava, note} (while lava-immune: the buff's time left; " +
      "you are taken out of lava at 30 s left), breath {now, max} (only while below max, i.e. " +
      "the head has been under water/honey; at 0 you drown. " +
      "A reflex surfaces for air on its own below 45% (below 80% when there's no air it could stand in within a swim/water jump: then it builds platforms or digs up and out, also out of a deep flooded pit or shaft; " +
      "at once when a task starts, or you are idle, with the head under) and resumes the task at 90% once standing with the head out; " +
      "routes avoid more than ~11 tiles under water unless you have gills), nearbyHostiles {count, nearest} (visible hostile NPCs within 40 tiles and the nearest one's distance), boss [{id, name, life, lifeMax, x?, y?, distance?, segments?}] (every boss alive in the world with its life, " +
      "like the vanilla boss health bar; x/y/distance only while you can see it; " +
      "segmented bosses merged), worldEvents (e.g. " +
      "'blood moon', 'goblin army (62% left)' (an invasion with its progress bar: the share of its points still to kill), 'slime rain', 'rain'), openChest {x, y, name} (the container open right now; " +
      "see open_chest), jungleTiles 'N/140' (the game's jungle tile count around you vs the biome threshold, only when N > 0; " +
      "check_biome explains it), housing {homeless?: [names], canMoveIn?: [names]} (town NPCs without a house, and NPCs whose move-in conditions are met: they arrive during the day once a free valid house exists; " +
      "see check_housing / build_house), guideAlive (true/false, only while a Guide Voodoo Doll is in the inventory: whether the Guide lives, as the housing menu shows; " +
      "throw the doll only while true: thrown while he is dead it burns without summoning the Wall of Flesh, and drop_item refuses), autoDefend {off, note} while auto-defend is switched OFF (nothing fights back or dodges: turn it on with set_reflexes unless you mean it), " +
      "or {ammo, ammoLeft, ammoLow?, ammoOut?, using, note} (only while auto-defend's chosen ammo (set_reflexes ammo) is below 50 or gone: then it fires other unreserved ammo of the class, else the fallback weapon; " +
      "using = the weapon it fights with now), pickupsBlocked (text, only while an Encumbering Stone is in the inventory: vanilla then picks up NO item; " +
      "trash it with drop_item trash:true or put it in a chest), lastDeaths [{text, killer, x, y, time, secondsAgo}] (the last 5 deaths in this world, newest first, never drained: what killed you and where), nearbyDrops [{id, name, stack, value, valueText, " +
      "x, y, distance, fits, route, thrown?}] (up to 8 visible dropped items within 20 tiles, most valuable first: value = what a merchant pays for the stack, in copper; " +
      "fits = \"stacks\" (onto a stack you carry, or coins), \"needs a free slot\", \"no room\" (inventory full), \"pickup\" (hearts/mana stars, no slot) or \"blocked: Encumbering Stone in inventory stops all item pickups\"; " +
      "route = \"in reach\" (vanilla grabs it as you pass), \"safe ~N s there and back\" (a walk with no digging/building, no lava, drowning or deadly falls, and a way back), \"none: <why>\" (e.g. " +
      "in lava, down a drop with no way back), \"checking\" (being worked out in the background without slowing the game: ask again in a moment) or \"unchecked\" (beyond the first 6); " +
      "thrown = you threw it away: sweeps leave it, pick_up_items {items: [its id or name]} still fetches it). " +
      "The mod does NOT fetch drops by itself: you decide what is worth it (its value, whether your goals need it, e.g. " +
      "ore for the next craft or Lenses for a summon, free slots, time) and fetch it with pick_up_items {items: [ids or names]}. " +
      "Start every decision here." +
      COORDS,
    readOnly: true,
  },
  {
    name: "observe",
    compact: true,
    description:
      "SEVERAL READS IN ONE CALL: one observe per turn instead of 3-5 separate reads (each round trip costs you seconds). " +
      "include picks the parts (default [\"state\", \"entities\", \"plan\", \"recent_events\"]), each in the same shape as its own tool: state = get_state (without recentEvents / task when those parts are included), entities = get_entities' list (radius, " +
      "default 40), drops = get_state's nearbyDrops list, inventory = get_inventory plus inventoryVersion (pass since_version = that number next time to get only inventoryChanges {slots: [{where: inventory|armor, slot, name (null = emptied), stack, " +
      "wasName, wasStack}], coinsCopper (change), freeSlots, selectedSlot}; " +
      "a stale version gets the full inventory again), plan = get_plan, task = get_task, metrics_flags = get_metrics' flags for the last 10 minutes, recent_events = the recent events (drained, as get_state does). " +
      "Reply: {state?, entities?, drops?, inventory? " +
      "| inventoryChanges?, inventoryVersion?, plan?, task?, metricsFlags?, recentEvents?}. " +
      "Read-only: works while the user drives. For reads that are independent of each other (observe + get_map, or find for two categories), send the calls in ONE message instead of one per turn.",
    shape: {
      verbose: z.boolean().optional().describe("Full plan views (every step with its result) instead of the compact ones"),
      include: z.array(z.enum(["state", "entities", "drops", "inventory", "plan", "task", "metrics_flags", "recent_events"])).optional().describe('Parts to return (default ["state", "entities", "plan", "recent_events"])'),
      radius: int().min(1).max(200).optional().describe("Entity radius in tiles (default 40)"),
      since_version: int().min(0).optional().describe("inventoryVersion of your last observe: the inventory comes as changes since then"),
    },
    readOnly: true,
  },
  {
    name: "get_map",
    description:
      "ASCII map with a legend and the top-left corner's coordinates. " +
      "'@' player, '#' solid, '.' air, '=' platform, '~' water, 'L' lava, 'T' tree, 'C' chest, 'W' crafting station, 'D' closed door (move_to opens and closes doors on its way), lowercase letters = ores (see legend), 'E' enemy, 'N' town NPC, 'i' dropped item, " +
      "'&' herb (also growing in a Planter Box: the box is taken), '\"' bait plant (cut_plants), " +
      "'?' unknown (not yet seen — may be anything). " +
      "Row r, column c is tile (left+c, top+r). " +
      "Window: by default a square of `radius` around the player; " +
      "give x,y to centre it on any tile instead (e.g. " +
      "somewhere you explored earlier), or a rectangle x1,y1,x2,y2 (inclusive, up to 160 wide x 100 tall) to see a whole area at once, e.g. " +
      "a planned arena or bridge. Same fair vision everywhere: tiles you have revealed on the map show what you saw there, everything else stays '?'; " +
      "enemies/NPCs/items are marked only while on screen." +
      COORDS,
    shape: {
      radius: int().min(1).max(40).optional().describe("Half-width in tiles, default 20, max 40 (square around the player, or around x,y)"),
      x: tileX().optional().describe("Centre tile x (with y); default the player"),
      y: tileY().optional().describe("Centre tile y (with x)"),
      x1: tileX().optional().describe("Rectangle corner x (with y1, x2, y2; instead of radius/x/y)"),
      y1: tileY().optional().describe("Rectangle corner y"),
      x2: tileX().optional().describe("Opposite corner x (at most 160 columns wide)"),
      y2: tileY().optional().describe("Opposite corner y (at most 100 rows tall)"),
    },
    check: (a) => {
      const rect = [a.x1, a.y1, a.x2, a.y2].filter((v) => v !== undefined).length;
      if (rect > 0 && rect < 4) return "a rectangle needs all of x1, y1, x2, y2";
      if (rect === 4 && (a.x !== undefined || a.y !== undefined || a.radius !== undefined)) return "give either x1,y1,x2,y2 or x,y/radius, not both";
      if ((a.x === undefined) !== (a.y === undefined)) return "give both x and y for the centre";
      const [x1, y1, x2, y2] = [a.x1, a.y1, a.x2, a.y2] as number[];
      if (rect === 4 && (Math.abs(x2 - x1) + 1 > 160 || Math.abs(y2 - y1) + 1 > 100)) return "rectangle is at most 160 wide x 100 tall";
      return undefined;
    },
    readOnly: true,
  },
  {
    name: "get_entities",
    description:
      "Visible NPCs, enemies, critters, dropped items and hostile projectiles near the player (max 30): {id, name, kind: hostile|town|critter|item|projectile, x, y, life, lifeMax, distance}, plus when relevant profession (town NPCs with a personal name: e.g. " +
      "name 'Demetrius', profession 'Arms Dealer'), boss: true, vx/vy (velocity in tiles/second, omitted when still; " +
      "+y = falling/downward), damage (contact or projectile damage) and defense (hostiles). " +
      "Ordered bosses first (nearest 10 segments), then threats (hostile NPCs and up to 10 projectiles), then everything else, nearest first within each group. " +
      "Use id with move_to/attack/talk_to_npc/buy (projectile ids are informational only; " +
      "talk_to_npc and buy also take the name or profession).",
    shape: { radius: int().min(1).optional().describe("Search radius in tiles, default 40") },
    readOnly: true,
  },
  {
    name: "find",
    description:
      "Nearest visible things of a category (max 10, nearest first): ores, trees (and cacti, named 'Cactus': chop_tree them), chests (any container), crafting stations (and the Lihzahrd Altar), beds, NPCs, dropped items, blocks by name (category block + name: the item name you'd place or craft with, " +
      "e.g. " +
      "'Stone Block', 'Sand Block', 'Clay Block', 'Pink Brick', 'Gold Ore', or the tile name as inspect shows it, e.g. " +
      "'PinkDungeonBrick'; 'Dungeon Brick' / 'dungeon' = all three Dungeon brick colours; " +
      "get_map shows every solid tile as '#'; a block result has name = the item name and tile = the tile name when they differ), or valuable: cave loot and landmarks — 'Life Crystal' (collect it: +20 max life), 'Life Fruit', 'Pot' (collect: coins, " +
      "potions, torches), chests by their in-game name ('Gold Chest', 'Locked Gold Chest' = dungeon, opens with a Golden Key in the inventory), 'Enchanted Sword (in stone)' / 'Sword in Stone (maybe a decoy)' (collect), 'Demon Altar' / 'Crimson Altar' (crafting station for boss summons, " +
      "e.g. Suspicious Looking Eye; in Hardmode smash it with collect allow_altar and the Pwnhammer for new ore), 'Shadow Orb (don't break)' / 'Crimson Heart (don't break)' (breaking one has world effects; " +
      "the third summons a boss — never broken by the AI) and 'Fallen Star' items on the ground; " +
      "or plant: harvestable herbs and mushrooms ('Daybloom', 'Moonglow', 'Blinkroot', 'Deathweed', 'Waterleaf', 'Fireblossom', 'Shiverthorn', '… (blooming)' = blooming now, cut it for the herb plus seeds (a grown herb without it gives no seeds; " +
      "name 'blooming' lists only those), 'Mushroom', 'Vile Mushroom' (Vile Powder → Worm Food), 'Vicious Mushroom', " +
      "'Glowing Mushroom') and Hallow crystals ('Crystal Shard', 'Gelatin Crystal' = Queen Slime's summon; " +
      "a pickaxe breaks them): harvest one with mine at its x,y; " +
      "or liquid: visible pools by liquid name ('Water', 'Honey', 'Lava', 'Shimmer'; " +
      "one result per visible pool, named with its size, e.g. " +
      "'Honey (52 tiles)', at its tile nearest you): where to fill an Empty Bucket (use_item at it) or to stand for 'Near honey' / 'Near water' recipes such as Bottled Honey (vanilla counts only a tile more than 200/255 full, within 4 tiles left/right of your centre and from 2 rows above to 3 below your feet: a thin trace doesn't count). " +
      "'Larva (breaking it summons Queen Bee)' and \"Plantera's Bulb (breaking it summons Plantera)\" (pink, 2x2, on Jungle Grass in the Underground Jungle once all three mechanical bosses are dead) are valuables too (collect with allow_boss_summon). " +
      "bait_plant: plants that release bait critters when cut (grass, tall grass, jungle plants, big jungle plants, small rubble piles; " +
      "get_map shows them as air), one result per patch 20 tiles across, named with its count and range, e.g. " +
      "'14 bait plants x 2700-2719 (Tall Grass 10, Grass 4)': give that range to cut_plants. " +
      "Objects report their top-left tile. Only searches tiles the player has seen; " +
      "explore / explore_caves to reveal more." +
      COORDS,
    shape: {
      category: z.enum(["ore", "tree", "chest", "station", "bed", "npc", "item", "block", "valuable", "plant", "liquid", "bait_plant"]),
      name: z.string().optional().describe("Name filter: any part of the name, ignoring case, spaces and a plural 's' (e.g. " +
        "'Copper Ore', 'work bench', 'Guide'); required for block ('Stone Block', 'Pink Brick', 'Dungeon Brick')"),
      radius: int().min(1).optional().describe("Search radius in tiles, default 60"),
    },
    readOnly: true,
  },
  {
    name: "door",
    description:
      "Open or close a door within interaction reach (like a right-click): {x, y, action: 'open'|'close' (default close)}. " +
      "Close the door of a house to keep zombies out at night; " +
      "move_to already opens and closes doors it walks through. " +
      "A locked door (the Jungle Temple's Lihzahrd Door) is never opened by walks: action 'open' unlocks it with a Temple Key from the inventory (Plantera's drop; " +
      "only after Plantera, the key is used up; " +
      "result unlocked: true), then opens it." +
      COORDS +
      INSTANT_ACTION,
    shape: { x: tileX(), y: tileY(), action: z.enum(["open", "close"]).optional() },
  },
  {
    name: "swap_slots",
    description:
      "Swap two inventory slots (like dragging an item onto another): slots 0-9 hotbar, 10-49 inventory, 50-53 coins, 54-57 ammo. " +
      "Ammo is used from the ammo slots left to right, so put the arrows/bullets you want fired first in slot 54." +
      INSTANT_ACTION,
    shape: { a: int().min(0).max(57), b: int().min(0).max(57) },
  },
  {
    name: "drop_item",
    description:
      "Throw items out of the inventory onto the ground at your feet, like the vanilla throw key: {item (name or inventory slot), count? " +
      "(default the whole stack)}. Use it to free slots when the inventory is full (crafted items otherwise drop at your feet), or with direction to throw something somewhere (a Guide Voodoo Doll into Underworld lava summons the Wall of Flesh); " +
      "trash: true deletes junk for good (thrown items get picked back up when walked over). " +
      "Sweeps (pick_up_items without items, auto-pickup) ignore items you threw away; pick_up_items {items: [name or id]} fetches one anyway. " +
      "Favorited items are refused. " +
      "Voodoo doll guard (vanilla rules): a Guide Voodoo Doll is refused while the Guide is dead (it would burn without summoning the Wall of Flesh: wait for him to move back in, get_state guideAlive), outside the Underworld (it only summons there) or while the Wall of Flesh is alive; " +
      "a Clothier Voodoo Doll is refused while the Clothier is dead (dropped it summons nothing anyway); " +
      "force: true skips the guard." +
      INSTANT_ACTION,
    shape: {
      item: z
        .union([z.string().min(1), int().min(0).max(57)])
        .describe("Item name (case-insensitive) or inventory slot number (0-57, as a number or a string; the same inside run_plan)"),
      count: int().min(1).optional().describe("How many, default the whole stack"),
      trash: z.boolean().optional().describe("Put it in the trash slot instead (gone for good; thrown items get picked up again when you walk over them)"),
      direction: z.enum(["left", "right"]).optional().describe("Face this way first and throw it that way (lands ~3-5 tiles ahead); e.g. a Guide Voodoo Doll into Underworld lava from the end of a bridge summons the Wall of Flesh"),
      force: z.boolean().optional().describe("Throw a voodoo doll even though the guard refuses (the Guide dead, not in the Underworld, the Wall alive): it burns for nothing"),
    },
  },
  {
    name: "inspect",
    description:
      "What exactly is on one visible tile: {tile (name or null; " +
      "herbs with their stage: 'Daybloom (sprout)', 'Daybloom', 'Daybloom (blooming)'), solid, cuttable (grass/plants placing replaces), wall, liquid, protected, pickPower, shape (sloped or half block; " +
      "null for a full block)}. get_map draws small objects (saplings, rocks, herbs) as '.'; " +
      "use this when a build or placement says a spot isn't empty." +
      COORDS,
    shape: { x: tileX(), y: tileY() },
    readOnly: true,
  },
  {
    name: "get_inventory",
    description:
      "Hotbar (slots 0-9), main inventory, armor, accessories, ammo, coins, the selected hotbar slot and freeSlots (empty slots of the 50 hotbar + main slots: at 0, picked-up items that don't stack onto a slot are left lying; " +
      "free some with drop_item, trash: true for junk). " +
      "Empty slots are omitted. Hotbar/inventory/ammo items carry tags only when true: weapon + damage (with your bonuses), heal (life restored), ammo, consumable (used up on use, e.g. " +
      "potions), placeable (blocks, walls, furniture), pick/axe/hammer (tool power, axe as shown in game). " +
      "For choosing attack's weapon and ammo: weapons also carry useTime (ticks per use, 60 = 1 s; " +
      "lower = faster), ammoType (the ammo class they fire, e.g. " +
      "\"arrow\", \"bullet\") and mana (cost per use); " +
      "ammo stacks carry damage (added to the weapon's per shot) and ammoType. " +
      "Each hit loses about half the target's defense (get_entities shows defense), so against armored enemies fewer, harder hits win.",
    readOnly: true,
  },
  {
    name: "list_recipes",
    description:
      "Recipes with ingredients and required stations. " +
      "By default only what is craftable right now (current inventory + stations in range); " +
      "craftable_only=false with a name searches all recipes producing that item.",
    shape: {
      craftable_only: z.boolean().optional().describe("Default true"),
      name: z.string().optional().describe("Only recipes whose result name contains this (case-insensitive); " +
        "with craftable_only=true only the craftable ones of those"),
    },
    readOnly: true,
  },
  {
    name: "get_metrics",
    description:
      "How efficiently YOU have been playing, measured by the mod from your own character only (its body, controls and the tiles touching it; " +
      "enemies only when visible), so check it now and then and fix what it flags instead of waiting for the user to point it out. " +
      "Returns {window, gameSeconds, wallSeconds, flags, total, kinds, deaths, stopCauses}. " +
      "stopCauses: full stops mid-path by cause (replan, after reflex, torch, before Dig / before BuildPlatform / …, Walk→Jump = the step it stopped in → the next move of another kind, path end, or the step kind); " +
      "the stop flag names the top two. flags: the worst anomalies, worst first, each with an example position and how long ago, e.g. " +
      "\"move_to: 22% of path ticks below half speed on flat ground (412 of 1870) (e.g. " +
      "at (4210,301), 40s ago)\", \"attack: attack uptime 41% (hittable 3100 ticks, weapon used 1270)\", \"auto-defend: 63% of dodge ticks without attacking a hittable enemy\", \"craft: 2 crafted result(s) dropped (inventory full)\". " +
      "kinds: per task kind (move_to, explore, attack, mine, dig_shaft, … plus auto-defend / auto-pickup / surfacing while a reflex owns the controls, and idle = you hold control but no task runs) the non-zero counters: ticks, seconds, wallS, runs/succeeded/failed/cancelled, " +
      "stuckCancels; movement while following a path: pathTicks, slowTicks/slowPct (below half the top running speed on flat ground), stops (full stops mid-path, planned waits excluded), webTicks, overshoots (airborne stretches more than 6 tiles above both ends: wings held past the needed height), " +
      "airTicks/airFlips (ticks airborne on a path and Left/Right reversals pressed in them: each turns the sprite), airBumps (a wall or ceiling stopped the body in flight), " +
      "replans, routeSwitches (a new route that leaves the one still ahead), " +
      "oscillations (A→B→A), walked/straight/route tiles and walkPerRoute; " +
      "combat: hittableTicks (a visible enemy in your weapon's reach / range with line of sight), attackTicks, uptimePct, dodges, dodgeTicks, dodgeNoAttackPct, dodgeHits (a hit within 0.75 s of a dodge's start), ceilingJumps, hits (contact/projectile/other), " +
      "damage, kills, shaftHits; work: toolSwings, deadSwings/deadSwingPct (no damage to the tile), placeableSwings (a block in hand at a solid tile), stillTicks/stillPct (a task with no input and no motion); " +
      "items: droppedFull, leftBehind, craftDropped; " +
      "deaths. " +
      "gaps: {plan, task: {count, medianS, totalS}, chained}: how long the character stood waiting for you (no task between the end or pause of a plan / of a task called on its own and the next task start; " +
      "under 3 ticks = replaced, not counted; deaths and user control don't count) and chained = edit_plan appends that arrived while the plan still ran (think ahead with wait_for_task wake to keep plan gaps near 0). " +
      "window: \"session\" (default: since the last reset) or \"10m\" (the last 10 minutes of play). " +
      "reset: true clears the counters after reading (start a fresh measurement).",
    shape: {
      window: z.enum(["10m", "session"]).optional().describe('"session" (default) or "10m"'),
      reset: z.boolean().optional().describe("Clear the counters after this read"),
    },
    readOnly: true,
  },
  {
    name: "save_game",
    description:
      "Save the player, its map and the world now, in the background, as the game's own Save & Exit does (without exiting). " +
      "The mod also saves by itself right after a boss or event is beaten and every 10 minutes of play with no boss alive. " +
      "Returns {started, note, lastSave}; started false = a save is already running (try again in a few seconds). " +
      "get_state lastSave shows when the save finished and what it saved.",
    shape: {},
  },

  // Tasks
  {
    name: "get_task",
    compact: true,
    description:
      "Current task and the last finished one: {current, lastFinished}, each {name, status: running|succeeded|failed|cancelled|paused, reason, progress, result?}, plus instantActionSince (the name of an instant action called after lastFinished ended: lastFinished is then an earlier task's report, " +
      "not that action's); while a run_plan runs, current is the plan (name run_plan, progress \"step k/n: <method> (<its progress>)\") and lastFinished becomes the plan's report once it ends or pauses (result only for tasks that return data, e.g. " +
      "talk_to_npc, attack, explore). Use wait_for_task to block instead of polling.",
    readOnly: true,
    shape: { verbose: z.boolean().optional().describe("Full plan views (every step with its result) instead of the compact ones"), },
  },
  {
    name: "cancel_task",
    description: "Stop the running task (or the running run_plan with its step's task); " +
      "the player stops moving. A paused plan stays (cancel_plan ends it). " +
      "With nothing running it returns cancelled false and a note on how the last task ended (a get_state sent alongside wait_for_task can still show a task the wait then reports ended)." + INSTANT_ACTION,
  },
  {
    name: "run_plan",
    compact: true,
    description:
      "Run several actions in a row with NO round trip to you between them: the mod sends each step the moment the previous one is done (a task-starting step runs until its task ends, an instant one runs at once). " +
      "Your think-act cycle takes seconds; a plan of obvious steps saves all of them, so batch every sequence whose next step does not depend on what you will see (max 20 steps; " +
      "reflexes such as auto-defend and quick-heal keep running). " +
      "It stops at the first failing step (report.reason says \"step k/n <method> failed/refused: <why>\") unless that step has on_fail \"skip\" (the step is marked skipped with its reason, the plan goes on; " +
      "the plan view lists them in skipped: [{step, method, reason}] and the final reason says \"10 of 12 steps done, 2 skipped (...)\") or \"pause\"; " +
      "on_fail at the top level is the default for every step. " +
      "A plan that switched auto_defend off with a set_reflexes step and ends any way but succeeded gets auto-defend switched back on (recent event). " +
      "It also stops when a stop_on condition fires (the step's task is cancelled cleanly; " +
      "status cancelled, reason \"stopped at step k/n ...: <condition>\") or when the user takes control; " +
      "a death, any other task-starting call (or cancel_task) and a new run_plan end it too. " +
      "A pause_on condition, or a step guard (when) that fails with on_guard_fail \"pause\", PAUSES it instead: status paused, the step goes back to pending; " +
      "then look, change it with edit_plan (or deal with the danger, e.g. " +
      "attack, which leaves a paused plan alone) and resume_plan. " +
      "Follow with wait_for_task like any task: it returns when the plan ends or pauses (or earlier with wake, see THINK AHEAD); " +
      "report.result is the plan view {name, version, state, current, total, done, steps: [{step, method, status: done|running|pending|failed|stopped|skipped|not_run, kind: task|instant, reason, result, seconds}], skipped?, stoppedBy, pausedBy, failedStep}; " +
      "get_task/get_state show progress \"step k/n: <method> (<its progress>)\"; " +
      "get_plan shows it any time. Step results longer than ~600 characters are left out (ask the tool itself if you need them). " +
      "Steps' task_finished events arrive as plan_step events. " +
      CONDITIONS +
      ' Examples: go down a shaft, dig to y, rope, mine a vein, recall: [{method:"move_to",params:{x:4200,y:310}}, {method:"dig_shaft",params:{to_y:420}}, {method:"mine_vein",params:{x:4203,y:425}}, {method:"use_item",params:{item:"Recall Potion"}}] with stop_on ["life_below:0.4", ' +
      '"boss"]. Crafting run: [{method:"move_to",params:{x,y}}, {method:"craft",params:{item:"Iron Bar",count:10}}, {method:"craft",params:{item:"Iron Pickaxe"}}, {method:"equip",params:{item:"Iron Pickaxe"}}]. ' +
      'Chop and build: [{method:"chop_tree",params:{x,y}}, {method:"chop_tree",params:{x:x2,y:y2}}, {method:"craft",params:{item:"Wood Platform",count:40}}, {method:"build_platforms",params:{...}}]. ' +
      'A step that only makes sense if things went well gets a guard, e.g. ' +
      '{method:"mine_vein",params:{...},when:{life_above:0.5,max_age_s:120},on_guard_fail:"skip"}; ' +
      'pause_on instead of stop_on keeps the rest of the plan for after the fight. ' +
      'Sell list where some items may be gone or worth nothing: {steps:[{method:"move_to",params:{x,y}}, {method:"sell",params:{item:"Lens"}}, {method:"sell",params:{item:"Dirt Block"}}, {method:"sell",params:{item:"Shackle"}}], on_fail:"skip"} sells what it can and reports the skipped ones (give the move_to on_fail:"stop" so a failed walk still ends it).' +
      " Replies {started, task: \"run_plan\", steps, version, report?} (report when it already ended or paused, e.g. " +
      "all instant steps or step 1 refused). With wake (and/or wait_s) it also waits like wait_for_task in the same call and adds that result as wait: {timed_out, woke?, report, ...}." +
      WAKE_DOC +
      " The loop: run_plan {steps, wake: \"steps_left:1\"} -> think while the last steps run -> edit_plan {if_version, append, wake: \"steps_left:1\"} -> think -> ... " +
      "Fails with user_has_control unless the user pressed Insert to hand over control.",
    waits: true,
    shape: {
      verbose: z.boolean().optional().describe("Full plan views (every step with its result) instead of the compact ones"),
      steps: z.array(planStep()).min(1).max(20).describe("The actions, in order"),
      stop_on: conditions("End the plan when one of these holds, e.g. [\"hit\", \"life_below:0.5\", \"hostile_near:10\"]"),
      pause_on: conditions("Pause the plan (resumable) when one of these holds, e.g. [\"life_below:0.5\", \"damage_above:80\"]"),
      on_fail: z.enum(["stop", "skip", "pause"]).optional().describe('Default on_fail for every step without its own (default "stop")'),
      name: z.string().min(1).max(40).optional().describe("Label shown in progress, e.g. \"iron trip\""),
      wake: wake(),
      wait_s: z.number().min(0).max(MAX_WAIT_S).optional().describe("Wait in this call (like wait_for_task) up to this many seconds (default 60 when wake is given)"),
    },
  },
  {
    name: "edit_plan",
    compact: true,
    description:
      "Change the running or paused plan without restarting it, e.g. " +
      "when what you see makes later steps stale. " +
      "Pass if_version = the version from get_plan / run_plan / the last edit: an edit based on an outdated view is refused with version_conflict and the current plan. " +
      "Positions are 1-based step numbers of that version; " +
      "only the current step and later ones can change (done steps stay). " +
      "replace_from k + steps: replace step k and everything after it (steps [] = drop them); " +
      "insert_at k + steps: put steps before step k (k = total+1 appends; " +
      "not before a step that is already running); " +
      "remove: [k, ...]; append: steps at the end; " +
      "stop_on / pause_on replace the conditions. " +
      "Editing pending steps never interrupts the running step, and append onto a running last step chains on without a stop; " +
      "removing or replacing the RUNNING step cancels its task cleanly and the plan continues with what now stands there. " +
      "A plan that ran to its end less than 5 s ago (nothing started since) is continued by an edit that adds steps (append / insert_at total+1): same plan, reply continued: \"...\"; " +
      "later it is refused with no_plan (start a new run_plan). " +
      "Returns {edited, version, view, continued?}; " +
      "with wake (and/or wait_s) it then waits like wait_for_task in the same call (wait: {...}): edit_plan {if_version, append: [...], wake: \"steps_left:1\"} is one think-ahead cycle." +
      INSTANT_ACTION,
    waits: true,
    shape: {
      verbose: z.boolean().optional().describe("Full plan views (every step with its result) instead of the compact ones"),
      if_version: int().min(1).describe("The plan version your edit is based on"),
      replace_from: int().min(1).optional(),
      insert_at: int().min(1).optional(),
      steps: z.array(planStep()).max(20).optional().describe("New steps for replace_from / insert_at"),
      remove: z.array(int().min(1)).optional().describe("Step numbers to drop"),
      append: z.array(planStep()).max(20).optional().describe("Steps to add at the end"),
      stop_on: conditions("New stop_on list ([] = none)"),
      pause_on: conditions("New pause_on list ([] = none)"),
      wake: wake(),
      wait_s: z.number().min(0).max(MAX_WAIT_S).optional().describe("Wait in this call (like wait_for_task) up to this many seconds (default 60 when wake is given)"),
    },
    check: (a) =>
      a.replace_from !== undefined && a.insert_at !== undefined
        ? "give replace_from or insert_at, not both"
        : (a.replace_from !== undefined || a.insert_at !== undefined) !== (a.steps !== undefined)
          ? "steps goes with replace_from or insert_at (use append to add at the end)"
          : undefined,
  },
  {
    name: "cancel_plan",
    description:
      'End the running or paused plan. when "now" (default) cancels the current step\'s task too; ' +
      '"after_step" lets the running step finish, then ends the plan (status cancelled).' +
      INSTANT_ACTION,
    shape: { when: z.enum(["now", "after_step"]).optional() },
  },
  {
    name: "resume_plan",
    compact: true,
    description:
      "Continue a paused plan from the step it paused at (that step runs again from its start; " +
      "the edge-triggered conditions such as hit start counting from now). " +
      "Cancels a task you started meanwhile. Follow with wait_for_task." +
      STARTS_TASK,
    shape: { verbose: z.boolean().optional().describe("Full plan views (every step with its result) instead of the compact ones"), },
  },
  {
    name: "get_plan",
    compact: true,
    description:
      "The running or paused plan (else the last one): {active, progress, plan: {name, version, state: running|paused|succeeded|failed|cancelled, current, total, done, steps: [{step, method, status, kind, reason, result, seconds, when, onGuardFail}], " +
      "stopOn, pauseOn, stoppedBy, pausedBy, failedStep, seconds}}. " +
      "Use version for edit_plan if_version.",
    readOnly: true,
    shape: { verbose: z.boolean().optional().describe("Full plan views (every step with its result) instead of the compact ones"), },
  },

  // Movement
  {
    name: "move_to",
    description:
      "Walk to a tile or an entity with smart pathfinding (jumps, drops, platforms; " +
      "digs and builds if allowed). Give x,y (a standing position; " +
      "a target inside solid ground snaps to the nearest standable tile) or entity_id from get_entities. " +
      "x,y on a visible chest with nowhere to stand right at it (walled into rock, a pocket too low) ends at any spot within interaction reach of the chest (5 tiles across, 4 up/down), or with allow_dig digs a place at it, instead of failing goal_not_standable. " +
      "x,y inside a housed town NPC's house (its room, walls, door or furniture) goes in by a door (the house is never dug into); " +
      "with no standing spot near x,y itself any spot inside the room counts as arrived, and a failed walk names the house, its home tile and the doors seen. " +
      "Fails with a reason if unreachable. Without fire-block immunity (get_state fireImmunity.hotBlocks) it never steps onto or against Hellstone / Meteorite and never ends there (a goal on them ends on the nearest cold stand; " +
      "with no cold way it fails with \"steps onto or against burning blocks … were dropped\": Obsidian Skin Potion, Obsidian Skull, or bridge over them with build_platforms / allow_build); " +
      "only a walk that starts in contact walks off them. " +
      "When no known way exists but digging is allowed, it plans through tiles you haven't seen as if they were rock to dig (e.g. " +
      "back up through dark caves), replanning as they come into view. " +
      "Travel memory: the mod remembers where you have stood this session (a trail every ~8 tiles, per world, also your own walks when the user drives). " +
      "A tile goal beyond one planning window (more than ~120 tiles across or ~80 up/down) first follows that trail toward the goal (surface trails preferred; " +
      "progress says \"following a known trail\"), hop by hop, then plans the rest normally; " +
      "a walk that stops making progress tries the trail instead of failing. " +
      "So for long trips, walking a route once (e.g. " +
      "along the surface via waypoints) makes later trips reliable. " +
      "Torches (default on, needs torches in the inventory): in the dark underground or in a tunnel it digs, with no torch within ~10 tiles, it pauses between steps, places a torch within reach and walks on, so the way is revealed (the pathfinder only knows tiles you have seen: unlit tunnels stay unknown). " +
      "Never in an NPC house or the spawn area. " +
      "Platform reserve: building keeps platform_reserve platforms (default 20, see set_reflexes) for later descents: the route may only use platforms above it plus cheap blocks, bridges and climbs switch to dirt/stone/… at the reserve, and only when no route fits does it use the reserve (reserveReleased). " +
      "When the task ends, report.result is {torchesPlaced, platformsUsed, blocksUsed, platformsLeft, reserveReleased, note?, ropeRides?, shaftFalls?, hooksUsed?, chainedDrops?, webShots? " +
      "(platforms dropped through in the air)} (note when platforms run short; " +
      "ropeRides: long rope rides taken; hooksUsed: grappling-hook throws; webShots: shots fired down columns of cobwebs). " +
      "Cobwebs: the walk cuts the webs on its way and beside a rope it rides with pickaxe swings without stopping; " +
      "a column of 3+ webs in a drop or beside a rope it is about to sink through is first shot clear with a gun or bow (fastest one; " +
      "only ammo worth at most 50 copper, never reserve_ammo, and only with 30+ of it carried; " +
      "never with a critter near the line). " +
      "Known shafts: nothing is ever built inside a hellevator column (one dig_column / clear_column made, or an open column of 60+ rows under where you stand): to go down it move_to falls onto its bottom rope or water, rides a rope that hangs in it, " +
      "or hangs rope, never platform stairs (they would stop every later fall). " +
      "A stack of platforms straight below (an old shaft) is dropped through in one go, Down held across them, wherever the whole drop is a safe fall, instead of landing on each. " +
      "A rope already in the drop is the drop's rope: a descent (move_to, explore down, dig_shaft, dig_column drops:rope) never hangs a second rope beside it: it rides the one in either column of a 2-wide shaft (also in the far column of a 2- or 3-wide hole, " +
      "grabbed as the body steps in over it), and where it ends early or starts a little under the hole's mouth it hangs rope on to that same column (below its end, or up from its top so it can be grabbed from the rim); " +
      "the result's ropesUsed counts ropes placed by the walk. " +
      "Hanging on a rope is a valid start for every movement tool (never a dead end): move_to rides it to a ledge beside it, its top, a floor under it or a safe fall below its end; " +
      "when it ends higher over the floor and you carry Rope, it hangs rope on below the rope's end from the hang (one per row, down to the floor) and slides down; " +
      "without rope it goes back up to a ledge and digs / builds down from there. " +
      "A move_to that fails while you hang ends its reason with \"| you hang on the rope in column X (… it ends at y=…, N rows over the floor): …\" saying what works from there. " +
      "Grappling hook: with a single-latch hook equipped in the hook slot (Grappling Hook, the gem hooks, Squirrel/Candy Cane/Bat Hook; " +
      "reach and speed are the equipped hook's) the route may throw it where that beats building or digging: at the rim of a ledge or a platform above or across a gap (pulled beside it, then a jump onto it), and up a shaft or cliff from wall to wall (it hangs beside the tile, " +
      "then throws again; along one wall a throw only gains a row or two). " +
      "Only at tiles you have seen, with nothing in the hook's or the body's way, never through liquid or past hazards, and it only lets go where the fall is safe or onto the stand it planned; " +
      "a throw that latches elsewhere is planned on from where you hang. " +
      "Progress shows \"hook thrown\" / \"pulled by the hook\" / \"jumping off the hook\". " +
      "allow_hook false turns it off (then platforms / blocks / digging as before). " +
      "Ropes already hanging (a main shaft from dig_shaft, an earlier rope descent) are climbed up and down: grabbed from a stand beside them, ridden to a stand under the hanging body, beside it (a jump off the rope) or a safe fall below its end; " +
      "a goal 100+ rows up/down along a rope is ridden in one go, and for a far goal 100+ rows up/down it first looks on your map for a known rope column between you and the goal and walks to its top (or bottom) to ride it when that is no long detour (progress says \"heading for the rope shaft at (x,y)\"). " +
      "Falls: up to 24 rows are taken (vanilla hurts from 26); " +
      "longer drops onto seen ground: with Rope (Vine/Silk/Web Rope) in the inventory it hangs a rope beside the edge and climbs down it (1 Rope per row, preferred over a platform staircase); " +
      "with an extra jump ready (Cloud/Blizzard/Sandstorm in a Bottle, Fart in a Jar …) it just falls and the jump breaks the fall a few rows above the floor (also under any task); " +
      "wings / Lucky Horseshoe: no fall damage at all. " +
      "Water Walking (Water Walking Potion, or Water Walking Boots and their upgrades): lakes and honey are walked over like floor (lava too only with lava immunity); " +
      "drink the potion first with use_item. With the potion the route never stops on the water and crossings longer than the buff time left are refused (\"water walking would run out\"): drink a fresh one. " +
      "Without it a non-swimmer only crosses water along the bottom (within breath) or over a platform bridge. " +
      "Breath: no route keeps the head under water/honey longer than about a tenth of the breath allows (every tile and every platform placed under water counts; " +
      "a plan made under water starts with the breath already used), and the path being walked is re-checked every few ticks against water that flowed in since (e.g. " +
      "a lake floor you mined open) and the breath left: it replans, and fails with \"water ahead: …\" or \"route needs N tiles underwater > breath\" when no dry way is known." +
      COORDS +
      STARTS_TASK,
    shape: {
      x: tileX().optional(),
      y: tileY().optional(),
      entity_id: int().optional().describe("Entity id from get_entities, instead of x,y"),
      allow_dig: z.boolean().optional().describe("May mine through blocks on the way, default true"),
      allow_build: z.boolean().optional().describe("May place platforms/blocks to climb, bridge, or build down a drop too deep to fall safely (a platform below the feet, then drop onto it), default true"),
      allow_hook: z.boolean().optional().describe("May use the equipped grappling hook as a move (pull up to a ledge, across a gap, up a shaft), default true; " +
        "nothing changes without a single-latch hook equipped"),
      defend: z.boolean().optional().describe("false: auto-defend never pauses this walk to fight (quick-heal still works): a breakout through a crowd, e.g. " +
        "out of a camped spawn house to where you may build (with auto-defend on, the walk stopped at each goblin at the door). " +
        "Default true"),
      passing_fire: z.boolean().optional().describe("With auto-defend on, shoot (or swing) at a hostile auto-defend would fight while walking, without stopping the walk (also while climbing a rope): also with defend false (a breakout still fires on the way). " +
        "false: the walk never uses a weapon. Default true"),
      torches: z.boolean().optional().describe("Light the walk: place torches from the inventory in the dark (underground or in a dug tunnel, about every 10 tiles), default true"),
      platform_reserve: int().min(0).max(9999).optional().describe("Platforms to keep for this walk unless no route fits without them (default: set_reflexes platform_reserve, 20)"),
    },
    check: (a) =>
      a.entity_id !== undefined || (a.x !== undefined && a.y !== undefined)
        ? undefined
        : "give either x and y, or entity_id",
  },
  {
    name: "explore",
    description:
      "Travel roughly `distance` tiles in a direction, revealing the map as it goes. Good for finding ores, trees and caves. " +
      "Walks toward the farthest visible ground; " +
      "when there is none (e.g. solid ground below or a wall ahead) and allow_dig is on, it digs with your best pickaxe: " +
      "down = a 2-wide shaft under you (you drop as the floor goes; " +
      "move_to climbs back out with platforms; water/honey/lava in or next to the shaft under you: it walks to the closest column within 20 tiles (40 when every nearer one is wet) whose shaft stays dry, keeping a 1-tile wall to the liquid, and climbs back out to try another when liquid shows up down a shaft; " +
      "a column that failed isn't picked again for ~5 minutes, also by explore_caves; " +
      "none in reach: \"no shaft column within 40 tiles works (here …); " +
      "nearest liquid-free column (x,y): why\"; " +
      "inside a shaft or a pocket in rock, with no column to walk to, it digs a 3-tall sidestep tunnel 2-10 columns through dry rock and goes on down there (no clean column that close: it tunnels on through dry rock, 10 columns at a time, toward the side where the liquid ends sooner); " +
      "with cheap blocks (Dirt/Stone/Mud/Ash/Clay/Wood) in the inventory it also walls water/honey off: a column whose only problem is water beside the shaft or beside where you stand gets blocks placed into those water tiles from the dry stand (at most 60 per call, " +
      "counted in blocksUsed; never into the shaft's own columns, since a block only hides water and mining it lets the water out again, never into lava), dry columns walked to or tunnelled to win over that; " +
      "a column that failed only because of water is tried again once blocks can wall it off; " +
      "a leg never ends with water, honey or lava in your body; " +
      "when the next row would open a drop longer than a safe fall (vanilla: 25 rows free) or a cave whose floor is out of sight, e.g. " +
      "the Underworld's roof: with 12+ Rope (Vine/Silk/Web Rope too) it hangs a rope from the shaft floor (held by the shaft wall), grabs it, digs the floor out and climbs down, a rope tile at a time (only into cells seen or touching you), to the first floor (ropesUsed in the result); " +
      "over lava/water it stops 3 rows above it and, with 2 platforms, stands on platforms placed from the rope, else it fails hanging there; " +
      "without rope it swaps the 2 tiles under your feet for platforms (needs 2) and goes down one platform at a time until ground is in view, then walks to dry ground, stopping a few rows above lava with \"…lava at (x,y) a few rows below and no dry ground in view\" when there is none: a hellevator), " +
      "left/right = a 3-tall tunnel (in the surface layer it first tries once to walk on over the visible surface, like surface mode, before tunnelling at the current height). " +
      "up = it digs its way up in legs of up to 15 rows (a staircase or a platform pillar through rock, platforms through open air; " +
      "tiles you haven't seen count as rock to dig). " +
      "It only digs tiles it can see and stops with a reason before lava/water next to the hole, protected tiles, tiles too hard for the pickaxe (\"needs pick power N at (x,y)\") or an unsafe drop. " +
      "down from a rope hang (the walk here ended on a rope, or it ends over a drop): with Rope it hangs it on below the rope's end and slides down to the first floor, then goes on; " +
      "a rope that reaches the floor (or ends within a safe fall of it) is ridden; " +
      "without rope it builds down to the known floor with platforms/blocks; " +
      "with neither it fails at once with \"hanging on the rope in column X …: it ends at y=…, N rows above the floor … move_to back up the rope …, mine_area the wall beside you …, or bring Rope\" (dig_shaft the same). " +
      "Dark tiles: it places a torch from your inventory and looks again (\"too dark: no torches\" without any); " +
      "with torches on it also lights dark spots underground about every 10 tiles. " +
      "With Water Walking (potion via use_item first, or Water Walking Boots) a lake ahead counts as floor and is walked over (with the potion only when the far shore is in view and the buff lasts the crossing). " +
      "surface (left/right): follow the ground's surface over hills and valleys instead of keeping the current height: each leg walks to the farthest visible surface point, then looks again; " +
      "it never tunnels (stops with \"no visible surface\" when nothing ahead is known). " +
      "A leg never ends inside a chasm or narrow pit (floor or ledge more than 6 rows below the ground within 12 columns on both sides, or with the far rim out of sight): it stops at the rim, then bridges with platforms or jumps across. " +
      "Cacti, bumps and tree stumps up to the jump height are jumped over (no digging under them); " +
      "a cactus that blocks the way and can't be passed otherwise is cut with your best axe from beside it (allow_dig; " +
      "walking, jumping or a detour always win). " +
      "Building on the way (bridges over chasms and ponds, a few platforms to get over a tall cactus) follows move_to's platform reserve; " +
      "a cactus too tall to jump that boxes you in is cut (one cut brings the whole cactus down) rather than pillared over. " +
      "Full inventory: set_reflexes trash_when_full keeps 5 slots free as in every task; " +
      "ignore_junk: true leaves the common dug blocks (Dirt/Mud/Sand/Silt/Slush/Ash/Stone/Clay/Snow/Ice/Sandstone/Ebonstone/Crimstone… Block, Cobweb) that don't fit lying without an inventory-full note; " +
      "down: a valuable drop (ore, gems, coins, potions, crystals, anything above white rarity) that still doesn't fit pauses it, standing, with \"paused at (x,y): inventory full: Iron Ore x3 at (x,y) not picked up (paused so it isn't lost); " +
      "cheapest stacks: Dirt Block 250 (0 c, slot 12), …\": free a slot (drop_item trash), pick_up_items it and call again. " +
      "Progress shows walking/digging; result: {covered, dug, torchesPlaced, stoppedBecause?, platformsUsed, blocksUsed, platformsLeft}." +
      STARTS_TASK,
    shape: {
      direction: z.enum(["left", "right", "down", "up"]),
      distance: int().min(1).optional().describe("Tiles to cover, default 50"),
      allow_dig: z.boolean().optional().describe("Dig when there is no visible ground to walk to, default true"),
      torches: z.boolean().optional().describe("Place torches from the inventory in the dark, default true; " +
        "false only stops the routine lighting: a tile it must dig that is too dark to see still gets a torch when you have one (result.darkTorches)"),
      surface: z.boolean().optional().describe("left/right only: follow the visible ground surface up and down hills, never tunnel; default false"),
      ignore_junk: z.boolean().optional().describe("Full inventory: leave dug Dirt/Mud/Sand/Silt/Ash/Stone/Cobweb… lying without a note; default false"),
    },
  },

  {
    name: "dig_shaft",
    description:
      "Build (or extend) a main shaft, the way players build a hellevator: from (x, y) (default: where you stand; " +
      "with x you first walk there, y defaults to the topmost known stand in that column) straight down to to_y (default 20 rows above the Underworld), 2 wide, lined with Rope all the way in its left column (from 3 rows above the start, so it is grabbed from the surface), " +
      "a platform stop in the other column every platforms_every rows if asked, torches on the way (never in the rope's column). " +
      "Digging works like explore down (liquid checks, sidesteps around liquid, walling water off with blocks, rope descents through caves) but walking legs stay in the shaft's column. " +
      "Afterwards move_to anywhere into, along or out of the shaft rides the rope both ways (fast: ~15-25 rows/s up, ~37 rows/s down, no fall damage), also long trips far beyond one planning window in one ride (progress \"riding the rope ...\"); " +
      "a known rope anywhere (e.g. an old shaft) is used the same way. " +
      "To extend a shaft: move_to its bottom, then dig_shaft without x. " +
      "Nothing is remembered by the mod: write the result's x / top / bottom into your notes. " +
      "Needs a pickaxe, and Rope (1 per row; Vine/Silk/Web Rope too) unless rope:false. " +
      "Full inventory: digging never stops for junk. " +
      "set_reflexes trash_when_full keeps 5 slots free as in every task; " +
      "ignore_junk (default true) leaves the shaft's own common blocks (Dirt/Mud/Sand/Silt/Slush/Ash/Stone/Clay/Snow/Ice/Sandstone/Ebonstone/Crimstone… Block, Cobweb) that don't fit lying, without an inventory-full note (the reason only ends with \"junk left on the ground (inventory (nearly) full, " +
      "ignore_junk): Mud Block x120, …\"); a valuable drop (ore, gems, coins, potions, crystals, anything above white rarity) that still doesn't fit pauses the shaft (the rope is finished down to you first) and fails with \"paused at (x,y), N rows down: inventory full: Iron Ore x3 at (x,y) not picked up (paused so it isn't lost); " +
      "cheapest stacks: Dirt Block 250 (0 c, slot 12), …\": free a slot (drop_item trash, or trash_when_full), pick_up_items it, then dig_shaft again without x to go on. " +
      "Result: {x, top, bottom, ropeColumn, ropeTop, ropeBottom, ropesPlaced, platformsPlaced, dug, torchesPlaced, segments (rope pieces: 1 + sidesteps), reached, stoppedBecause?, note}." +
      STARTS_TASK,
    shape: {
      x: tileX().optional().describe("Column of the shaft's left side (default: where you stand)"),
      y: tileY().optional().describe("Feet row to start from (needs x; default: the topmost known stand in column x near you)"),
      to_y: tileY().optional().describe("Row to dig down to (default: 20 rows above the Underworld)"),
      rope: z.boolean().optional().describe("Line the shaft with rope, default true"),
      platforms_every: int().min(0).max(200).optional().describe("A platform stop every N rows (10..200), default 0 = none"),
      torches: z.boolean().optional().describe("Place torches on the way, default true; false only stops the routine lighting: when the tiles ahead are too dark to dig it still places a torch (said in the note)"),
      ignore_junk: z
        .boolean()
        .optional()
        .describe("Full inventory: leave the shaft's dug Dirt/Mud/Sand/Silt/Ash/Stone/Cobweb… lying without a note, default true"),
    },
  },

  {
    name: "dig_column",
    description:
      "Dig a strictly straight column (a hellevator: read get_playbook {name: \"hellevator\"} first) at x..x+width-1 from where you stand (with from_y or when you stand elsewhere: first walk to it; " +
      "an existing open shaft is continued from its floor or from a hang on its rope) down to to_y, descending inside it (walking/falling only in the column, never sidestepping; " +
      "nothing is ever built in it and its own descent aids are mined again). " +
      "For ONE shaft through wet ground pass liquid:\"caisson\" and drops:\"rope\" from the first call and carry 2+ Empty Buckets, 2+ platforms, blocks and rope: " +
      "caisson = water/honey is walled out, never avoided: from the stand above, a block goes into every wet cell of the next rows (the two side cells and the column's own cells; " +
      "also unseen cells of a dark lake, the lake's thin top row and one row of freeboard) before any of them is opened (a block placed into water keeps the water inside it and nothing flows); " +
      "the column's own blocks are scooped dry through the block with the buckets (the water is evaporated at your feet: a pour into a cell under 200/255 sets it and loses what it held; " +
      "about 4 bucket uses per tile, at most a puddle under one row stays and is scooped up at the bottom) and mined again; " +
      "the side blocks stay as the shaft's wall (2 per row). " +
      "Lakes of any size and open-edged ones cost ~4 game s per row of depth. " +
      "A closed pocket wholly within reach below you (up to max_drain_tiles) is scooped away instead of walled. " +
      "Films of 1-2 cells never stop it: they fall down the column. " +
      "drops:\"rope\" = a cave deeper than a safe fall is crossed on a rope hung in the column from the floor you stand on (no wall needed; " +
      "an existing rope in the column is used); " +
      "over a cave lake it stops above the water on two platforms, and the caisson goes on from there. " +
      "Without those options (or when something is missing) it STOPS before anything that needs your decision and succeeds with result.stopped {kind, x, y, detail, liquidTiles?, liquidOpenEdge?, liquidTop?, liquidBottom?, liquidCrossesColumn?, estimate? " +
      "{rows, caissonBlocks, caissonSeconds, emptyBuckets, blocks, recommended}, floorY?, next}: kind liquid (with the size, what a caisson costs and what you carry), lava (within lava_margin columns, under the drop or released by hellstone: blocks can't be placed into lava; " +
      "drain method:bucket or lava_margin:1), drop (floorY; " +
      "next says what the rope needs if it couldn't start), dark, protected / too_hard / hazard, inventory_full. " +
      "Decide as next says, then call again with the same x/width/to_y: it resumes from where you stand. " +
      "NEVER mine_area / mine ahead of or below the column yourself: unseen rock can hold a lake that then pours into the shaft (seen in play); " +
      "dig_column looks ahead itself (torches where one can be placed; " +
      "in the dark or with water at its feet it feels for the floor with a block). " +
      "Torches: only where it must see what is ahead (and every torches_every rows), never in the column's rope column. " +
      "Hostiles about to fall in get a lid of blocks over your head (reflex). " +
      "Result {x, width, top, bottom, reached, rowsDug, dug, torchesPlaced, blocksPlaced, wallBlocks (left as the shaft wall), scooped, bucketUses, ropesPlaced, ropeDescents, bodyMinX, bodyMaxX (columns the body used), maxFallRows, leftInColumn (platforms/blocks still inside it: must be 0), " +
      "stopped?, note}." +
      COORDS +
      STARTS_TASK,
    shape: {
      x: tileX().describe("The column's left tile column"),
      width: int().min(2).max(3).optional().describe("2 (default) or 3 tiles wide"),
      from_y: tileY().optional().describe("Feet row to start from (default: where you stand, else the nearest stand in column x; " +
        "in an open shaft the first stand at or below it, else its floor)"),
      to_y: tileY().describe("Feet row to dig down to (the Underworld's roof: about 20 rows above where the Underworld starts)"),
      torches_every: int().min(0).max(500).optional().describe("A torch at least every N rows (default 0: only where needed to see ahead)"),
      liquid: z.enum(["stop", "caisson"]).optional().describe("Water/honey in or beside the column: stop and report (default), or caisson (wall it out with blocks placed from above, scoop the column's own water with 2 Empty Buckets)"),
      wall_liquid: z.boolean().optional().describe("Old name for liquid:\"caisson\""),
      max_drain_tiles: int().min(0).max(200).optional().describe("caisson: closed pockets up to this many tiles that lie wholly within reach below you are scooped away instead of walled (default 40; " +
        "0 = always wall)"),
      drops: z.enum(["stop", "rope"]).optional().describe("A cave deeper than a safe fall: stop (default) or climb down a rope hung in the column from the floor you stand on (works in caves and in the column's own width; needs rope down to the floor, and 2 platforms when the cave's floor is water)"),
      rope_bottom: int().min(0).max(60).optional().describe("Hang rope in the column over the last N rows above to_y (catches the fall on later trips; " +
        "10-15 is plenty), default 0"),
      lava_margin: int().min(1).max(4).optional().describe("Stop for lava this many columns beside the column (default 2; " +
        "1 = only lava touching it, e.g. behind a 1-tile rock wall)"),
    },
  },
  {
    name: "clear_column",
    description:
      "Make an existing shaft fallable again (get_playbook hellevator): goes down the open column x..x+width-1 from from_y to to_y inside it and mines what was left in it and stops a fall: platforms (the stairs a walk built), blocks, and rope pieces within reach of its stands above the bottom keep_rope_bottom rows. " +
      "Falls where the next stand is within a safe fall, else rides the rope that is there or hangs one across that gap (it stays: a rope does not stop a fall). " +
      "Digs nothing new; at to_y it hangs the bottom rope if rope is carried. " +
      "Then move_to falls the column in one go. " +
      "Result as dig_column: {..., cleared (tiles removed), leftInColumn (must be 0), stopped?}." +
      COORDS +
      STARTS_TASK,
    shape: {
      x: tileX().describe("The column's left tile column"),
      width: int().min(2).max(3).optional().describe("2 (default) or 3 tiles wide"),
      from_y: tileY().optional().describe("Feet row to start from: the first stand in the column at or below it (default: where you stand / the nearest stand in the column)"),
      to_y: tileY().describe("Feet row of the column's floor"),
      keep_rope_bottom: int().min(0).max(60).optional().describe("Rope over the last N rows above to_y is kept (and hung if missing), default 12"),
    },
  },
  {
    name: "drain",
    description:
      "Remove the liquid body holding tile (x,y) (as you see it) out of the way, e.g. a pocket dig_column stopped at (get_playbook hellevator). " +
      "method channel (gravity, fast for big water/honey bodies): digs a 1-wide channel from the body's lowest row, only down or sideways, into a seen open space below it that can hold the volume, never into or beside the column to keep dry (column_x/column_width, " +
      "default your own 2 columns) or your stand; " +
      "the cell touching the liquid is opened last, from your stand when in reach; " +
      "then waits until it stops draining. " +
      "For water in the way of a hellevator column prefer dig_column liquid:\"caisson\" (it walls lakes out and needs no cave below); " +
      "drain is for removing a body for good. " +
      "method bucket (small bodies under ~10 tiles, and lava, which is never channelled): Empty Buckets scoop the body's cells within reach of where you stand, through rock (one tile each; " +
      "filled buckets stack and are carried, or poured out at dump_x/dump_y if given); " +
      "never while you stand next to lava; a lava film too thin to scoop gets a Water Bucket poured onto it (Obsidian; " +
      "scoop the leftover water after). " +
      "auto (default): lava -> bucket; under 10 tiles with enough buckets -> bucket; " +
      "else channel; else bucket. Fails with the reason (no channel: why; " +
      "no buckets) and what would help. " +
      "Result {method, liquid, tilesBefore, drained, remaining, openEdge, channel? " +
      "{fromX, fromY, intoX, intoY, length, dug, capacity, capacityOpen}, noChannel? " +
      "(why no channel), bucketsFilled, poured, obsidianPours, seconds, note}." +
      COORDS +
      STARTS_TASK,
    shape: {
      x: tileX(),
      y: tileY(),
      method: z.enum(["auto", "channel", "bucket"]).optional().describe("auto (default), channel or bucket"),
      column_x: tileX().optional().describe("Left column of the shaft to keep dry (default: your body's columns)"),
      column_width: int().min(1).max(6).optional().describe("Width of that shaft, default 2"),
      max_tiles: int().min(1).max(500).optional().describe("Bucket method: at most this many scoops, default 60"),
      dump_x: tileX().optional().describe("Bucket method: pour the filled buckets out at this tile afterwards (an empty cell in reach, away from the body and your shaft)"),
      dump_y: tileY().optional(),
    },
    check: (a) => ((a.dump_x === undefined) !== (a.dump_y === undefined) ? "give dump_x and dump_y together" : undefined),
  },

  // Gathering
  {
    name: "fish",
    description:
      "Fish with real clicks: walks to a dry stand at the pool's edge, holds your best fishing rod, casts at the water, clicks again when the bobber bites (vanilla bounces it), and repeats. " +
      "Pool: the water body holding x,y, else the nearest visible water of 75+ tiles (vanilla catches nothing in less; " +
      "300+ for full fishing power; 1000+ for the Ocean). " +
      "Stand: the one nearest x,y (else nearest you) with a clear throw to open water (not under a ledge or ceiling); the reply shows stand and aim. " +
      "Vanilla counts only the water along the bobber's row and straight below it (not the whole connected body), so a throw at a narrow neck or over an overhang can count under 75: " +
      "the stand whose throw counts most (tiers: under 75, 75+, 300+) wins over a nearer one, reply aimWater is that count (note when under 300), and a pool counting under 75 at every throw is refused (pool too small). " +
      "Needs a rod (Wood Fishing Pole: 8 Wood at a Work Bench; " +
      "Reinforced: 8 Iron/Lead Bars at an Anvil; " +
      "Fisher of Souls / Fleshcatcher: 8 Demonite / Crimtane Bars) and bait in the inventory (worms, fireflies need a Bug Net; " +
      "Apprentice/Journeyman/Master Bait from crates and Angler quests). " +
      "Vanilla uses the first bait in the ammo slots, then the main inventory; bait puts the named one there. " +
      "A Truffle Worm first in line is refused unless named (it summons Duke Fishron). " +
      "Stops on max_catches, max_seconds, no bait left, or no free main slot (set_reflexes trash_when_full keeps 5 free). " +
      "Auto-defend pauses it for a hostile and it casts again afterwards; in a run_plan use stop_on hostile_near / life_below to stop instead. " +
      "Catches depend on biome and depth: Armored Cavefish (Endurance) underground/caverns, Ebonkoi (Wrath) Corruption, Hemopiranha (Rage) Crimson, Prismite (Lifeforce, Hallow), Variegated Lardfish (Summoning) underground Jungle. " +
      "Result: {catches: [{name, count}], total, casts, bites, escaped (got away: 1 in 7 without a Fishing Line), baitUsed, baitLeft, fishingPower, poolTiles (vanilla's count at the aim)}." +
      COORDS +
      STARTS_TASK,
    shape: {
      x: tileX().optional().describe("A water tile of the pool to fish (default: nearest visible pool of 75+ tiles)"),
      y: tileY().optional(),
      max_catches: int().min(1).max(200).optional().describe("Stop after this many catches (a stacked catch, e.g. Bomb Fish, is one), default 10"),
      max_seconds: z.number().min(1).max(1800).optional().describe("Stop after this many seconds, default 120"),
      bait: z.string().min(1).optional().describe("Bait item to use first (e.g. \"Master Bait\")"),
    },
    check: (a) => ((a.x === undefined) !== (a.y === undefined) ? "give both x and y, or neither" : undefined),
  },
  {
    name: "catch",
    description:
      "Catch critters with a Bug Net (any net in the inventory; " +
      "the Merchant sells the Bug Net): walks within the net's reach of the nearest visible catchable critter (or the nearest one named), follows it as it moves, aims at it every tick and swings until the swing touches it (vanilla catches it). " +
      "The walk digs (2 wide) to a spot within the net's reach when none is open, e.g. down beside a critter in a pocket under a 1-wide shaft. " +
      "A critter that dodges 8 swings or can't be reached is skipped for the next (a flier hovering out of reach is tried again 2 s later, and the task waits for it when it is the last one); " +
      "one that goes out of sight is swapped for the nearest visible one of the kind. " +
      "Never targets town NPCs; lava critters need a lava-proof net. " +
      "Bait for fishing (measured): Worm 25, Maggot 22, Firefly 20, Grasshopper 10, Stinkbug 10, Snail 10, Butterflies 5-25; " +
      "the result gives each catch's bait power. " +
      "Few critters spawn outside towns: make them with cut_plants. " +
      "A full pack stops it with 'inventory full' (vanilla would drop the catch where it can't be picked up). " +
      "Stops at count caught or max_seconds. " +
      "report.result: {net, caught: [{name, baitPower}], swings, stopped}." +
      STARTS_TASK,
    shape: {
      name: z.string().min(1).optional().describe("Critter name, e.g. \"Worm\", \"Snail\", \"Firefly\" (default: the nearest catchable one)"),
      count: int().min(1).max(20).optional().describe("How many to catch, default 1"),
      max_seconds: z.number().min(1).max(600).optional().describe("Give up after this many seconds, default 60"),
    },
  },
  {
    name: "cut_plants",
    description:
      "Make fishing bait the vanilla way: cuts the visible bait plants in the rectangle (find category bait_plant shows where they are) a few at a time with your pickaxe from within reach, and between batches catches every bait critter that pops out with your Bug Net (as catch). " +
      "Only cuts plants: never solid blocks, herbs or mushrooms; the rectangle may hold at most 12000 tiles (e.g. 400 across x 30 down). " +
      "Walks to each plant without digging or building (a plant only a dig reaches is skipped), skips plants within 3 tiles of a mushroom, spore or herb (the swing would cut it too), and dug junk (Mud, Dirt…) never takes one of the last 5 free slots. " +
      "Chance per cut: Tall Grass 1/50 Grasshopper (+1/200 Worm), Grass 1/100 (+1/400), Jungle Plant 1/80 Grubby, Tall Jungle Plant 1/40, Big Jungle Plant 1/10, small rubble piles underground 1/6 Worm; " +
      "in a Graveyard Worms come out as Maggots. " +
      "Measured: ~100 plants a game-minute. " +
      "Without a Bug Net it only cuts. " +
      "Stops at count bait caught, when no bait plant is left and no bait critter is in sight, at max_seconds, or when the pack is full. " +
      "report.result: {cut, caught: [{name, baitPower}], stopped}." +
      STARTS_TASK,
    shape: {
      x1: int(), y1: int(), x2: int(), y2: int(),
      count: int().min(1).max(100).optional().describe("Bait critters to catch, default 5"),
      max_seconds: z.number().min(1).max(600).optional().describe("Give up after this many seconds, default 120"),
    },
  },
  {
    name: "mine",
    description:
      "Mine one tile: walks within reach, picks the best pickaxe and digs it. " +
      "A tile you have seen before this session (on a get_map, from find / inspect / explore_caves) but that is not in view now needs no move_to first: it walks within sight of it, then checks it and acts as usual (the reply has a note; " +
      "a check that fails then fails the task with its reason). " +
      "A tile you have never seen is still refused with not_visible. " +
      "A tile holding Sand/Silt/Slush over your own column is mined from a stand out from under it (see mine_area). " +
      "Fails on protected tiles (unless allow_bed / allow_station for a bed / station; " +
      "an altar is smashed with collect allow_altar) or if the pickaxe is too weak. " +
      "Your tombstones are never protected, also near spawn and in NPC houses: mine them out of the way. " +
      "To break a pot or life crystal and also pick up what drops, use collect. " +
      "Inventory full: the reason ends with \"inventory full: … not picked up\" for drops that didn't fit." +
      COORDS +
      STARTS_TASK,
    shape: { x: tileX(), y: tileY(),
      torches: z.boolean().optional().describe("Light the walk: place torches from the inventory in the dark (underground or in a dug tunnel, about every 10 tiles), default true"),
      allow_bed: z.boolean().optional().describe("Allow breaking a Bed (furniture is protected otherwise), e.g. " +
        "your own spawn bed when enemies camp it: with the bed gone you respawn at the world spawn. " +
        "Default false"),
      allow_station: z.boolean().optional().describe("Allow breaking a crafting station (protected otherwise) outside NPC houses and the spawn area, to take it along: e.g. " +
        "a Hellforge in an Underworld ruin (pick power 65 there), which the Adamantite / Titanium Forge recipe consumes. " +
        "Chests and doors never; pick the drop up with pick_up_items. " +
        "Default false"),
    },
  },
  {
    name: "mine_area",
    description:
      "Mine every tile in the rectangle (x1,y1)-(x2,y2), inclusive, at most 200 tiles, top row first. Tiles that can't or " +
      "mustn't be mined are skipped, not fatal: air, trees, hammer-only, protected, locked (holding up an object), not " +
      "visible, too hard for your pickaxe. Tiles not visible at the start (rock behind the first lit layer) are checked " +
      "again as the digging reveals them and mined once in view, so one call cuts a whole 8x24 slice of a room out of " +
      "solid rock beside a lit cave (skipped then counts only what stayed out of view); a first hit on grass or moss only " +
      "turns it into soil, which is mined too. The reply (and the finished task's report.result) has skipped, " +
      "skippedReasons {reason: count}, skippedTiles [{x,y,reason}] (first 10, air omitted) and torchesPlaced (walks are lit like move_to's). " +
      "Falling blocks (as mine and mine_vein): a tile that holds Sand/Silt/Slush over your own column, or that touches a pocket of it hanging over you, is mined from a stand out from under it (it steps aside first: reflex event falling_blocks_step_aside), " +
      "since the whole stack comes down and a body in it suffocates; " +
      "when no such stand exists it is mined anyway and the dig-out reflex frees you. " +
      "From a rope hang it mines every tile in reach of the hang (e.g. a ledge cut into the shaft wall beside you). " +
      "Lava (without lava immunity), as mine_vein: tiles whose only stands are in lava's way or over lava (e.g. an Obsidian crust's far tiles " +
      "once the near ones are gone) are skipped as \"lava risk\"; after a tile lets lava loose it waits for it to settle, and it never ends " +
      "standing over lava (it steps back to a dry stand first). Burning blocks (Hellstone, Meteorite) without fire-block immunity, as mine_vein: " +
      "never stood on or touched; tiles with no cold stand in reach are skipped as \"hot\" (result.hint has the remedy)." +
      COORDS +
      STARTS_TASK,
    shape: { x1: tileX(), y1: tileY(), x2: tileX(), y2: tileY(),
      torches: z.boolean().optional().describe("Light the walk: place torches from the inventory in the dark (underground or in a dug tunnel, about every 10 tiles), default true"),
    },
  },
  {
    name: "mine_vein",
    description:
      "Mine one connected deposit: give any visible tile of it. " +
      "Ore: the whole vein (every visible tile of the same ore connected to it, 8-neighbourhood, up to 200) by default. " +
      "Any other block (Stone, Sand, Clay, Mud…): `max` tiles of it (default 20), nearest to the given tile first — e.g. " +
      "20 Stone for a furnace. Only that block type is mined, not what surrounds it. " +
      "Tiles it can't reach or break are skipped and reported (report.result.skippedReasons; " +
      "also torchesPlaced: walks are lit like move_to's). " +
      "Lava: Hellstone mined in the Underworld leaves half a tile of lava, and breaking a tile that touches lava lets it in; " +
      "unless you are lava-immune (Obsidian Skin Potion) it only stands where that lava can't reach you (usually above or beside the hole; " +
      "it mines downward from the rim) and skips tiles with no such stand (reason \"lava risk\"); " +
      "it never works from or walks to a stand over lava (a platform over a pool, the edge of a pit with lava under it), waits for lava a mined tile let loose to settle before walking on, and steps back to a dry stand rather than end over lava; " +
      "with immunity it still prefers dry stands, and with enough of the buff left (45 s + 2 s per row of lava over the head) it works from stands in the lava too, wading along the bottom (get_state lavaImmune.secondsLeft; " +
      "with less, those tiles are skipped as \"lava immunity ending\", and at 30 s left a reflex takes you out of the lava and stops the task: drink another Obsidian Skin Potion and run it again). " +
      "Burning blocks: Hellstone and Meteorite burn on touch (Burning, 30 life a second) unless get_state fireImmunity.hotBlocks is true (Obsidian Skull or the Obsidian Skin buff); " +
      "without it they are never stood on or touched (floor, wall or ceiling): they are mined from a cold stand within reach, and tiles with no such stand are skipped as \"hot\" (result.hint: needs an Obsidian Skin Potion or Obsidian Skull, or place blocks to stand on); " +
      "if nothing could be mined the task fails with that reason. " +
      "Ends by picking up its own drops still lying within 12 tiles (result.sweptUp), e.g. " +
      "ore that fell into the pit. find category=ore / category=block gives a tile." +
      COORDS +
      STARTS_TASK,
    shape: {
      x: tileX(),
      y: tileY(),
      max: int().min(1).max(200).optional().describe("How many tiles at most; default all of an ore vein, 20 of other blocks"),
      torches: z.boolean().optional().describe("Light the walk: place torches from the inventory in the dark (underground or in a dug tunnel, about every 10 tiles), default true"),
    },
  },
  {
    name: "chop_tree",
    description:
      "Chop down a tree with the best axe and collect the wood. " +
      "Give the trunk's x,y, or omit both for the nearest visible tree that may be chopped: trees near spawn or in NPC houses (protected) and trees whose trunk base isn't visible are skipped (the reply says how many: skipped, skippedReasons), and if the chosen tree can't be reached it moves on to the next nearest (up to 3 trees; " +
      "the report names the unreachable ones). With x,y it also cuts a cactus (cutting it brings down the segments above; " +
      "it hurts on touch, so the walk stays beside it; find category tree lists visible cacti as 'Cactus'). " +
      "A cactus is cut at its lowest segment some stand reaches: one in a sand pit is cut above the rim, and the reason names the stump left in the pit. " +
      "replant (default true): after a felled tree's wood is collected it plants an Acorn (trees drop them) on the stump's tile or the nearest grass tile within 3 columns that takes a sapling; " +
      "the reason says where, or why not (no Acorn, no grass)." +
      COORDS +
      STARTS_TASK,
    shape: { x: tileX().optional(), y: tileY().optional(), replant: z.boolean().optional().describe("Plant an Acorn where the tree stood, default true") },
    check: (a) => ((a.x === undefined) === (a.y === undefined) ? undefined : "give both x and y, or neither"),
  },
  {
    name: "pick_up_items",
    description:
      "Walk over visible dropped items within radius, nearest first, to collect them (name: only matching ones, e.g. " +
      "Fallen Stars on a star night: they fall visibly at night, glow, and vanish at dawn; " +
      "find category item name \"Fallen Star\" lists them). " +
      "Progress: \"picked up N, M left in range, K don't fit (inventory full)\". " +
      "With wings, drops resting in the air with no floor under them (Lunar Fragments over a dead pillar) are flown to and hovered at, gliding down to refill the wings when needed (no platforms built). " +
      "Without lava immunity, drops lying in, over or right beside lava are never fetched (nor by auto-pickup): the reason names them (\"Gold Coin x3 lies in or next to lava at (x,y): skipped\"); " +
      "a task the lava reflex has to pull out of one pool twice in 20 s is stopped (\"… kept walking into lava at (x,y)\"). " +
      "With an Encumbering Stone in the inventory vanilla picks up nothing: the call is refused with pickups_blocked (get_state shows pickupsBlocked; " +
      "trash the stone with drop_item {trash: true} or put it in a chest first; " +
      "a stone merely dropped is picked up again when you walk over it, and drop_item warns so). " +
      "Targeted (items, max_detour_s or trash given): fetch just the drops YOU chose from get_state nearbyDrops / get_entities / a task's \"left behind\" note, by entity id (exact drop) or name; " +
      "items without a safe route (no lava, drowning or deadly falls; " +
      "with max_detour_s also none estimated longer than that there and back) are skipped with the reason; " +
      "report.result = {pickedUp: [names], skipped?: [{name, stack, x, y, why}], trashed?: [...]}. " +
      "With a full inventory it never trashes anything by itself: the task FAILS with \"inventory full: <item> (<value>) at (x,y) not picked up; " +
      "cheapest stacks: Dirt Block 250 (0 c, slot 12), …\" — weigh the drop against those (value, whether you need it), free a slot with drop_item {item, trash: true} and call again, or pass trash: [names] to let it trash the largest stack of exactly those items when (and only when) a chosen drop doesn't fit. " +
      FULL_INVENTORY +
      STARTS_TASK,
    shape: {
      radius: int().min(1).optional().describe("Tiles from where you stand, default 10 (20 when targeted; max 40)"),
      name: z.string().min(1).optional().describe("Only items whose name matches (any part, ignoring case), e.g. \"Fallen Star\""),
      items: z
        .array(z.union([z.string().min(1), int().min(1000)]))
        .min(1)
        .optional()
        .describe("Only these drops: entity ids (1000+, from nearbyDrops / get_entities) and/or names (any part, ignoring case); " +
          "named or listed drops are fetched even if you threw them away (drop_item)"),
      max_detour_s: z.number().positive().max(120).optional().describe("Skip drops whose safe walk there and back is estimated longer than this (seconds)"),
      trash: z
        .array(z.string().min(1))
        .optional()
        .describe('Junk you allow trashing (largest stack first) if a chosen drop does not fit, e.g. ["Dirt Block"]; default none'),
    },
  },

  // Inventory
  {
    name: "select_hotbar",
    description: "Select a hotbar slot (0-9) as the held item." + INSTANT_ACTION,
    shape: { slot: int().min(0).max(9) },
  },
  {
    name: "equip",
    description:
      "Equip armor, an accessory or a grappling hook from the inventory, by item name. " +
      "A grappling hook goes to the hook slot (the grapple reflex uses it to get back onto a bridge after a knock-off over lava). " +
      "Armor goes to its own slot; an accessory goes to the first free accessory slot unless `slot` picks one (3-9, the accessory slot numbers get_inventory shows; " +
      "8 needs expert mode + Demon Heart, 9 master mode), replacing what is there. " +
      "Anything replaced goes back to the inventory slot the new item came from. " +
      "Vanilla rules apply: no duplicate accessories, one pair of wings." +
      INSTANT_ACTION,
    shape: {
      item: z.string().min(1).describe("Item display name (case-insensitive) or internal name"),
      slot: int().min(3).max(9).optional().describe("Accessory slot 3-9 (get_inventory numbering); accessories only"),
    },
  },
  {
    name: "unequip",
    description:
      "Take off equipped armor or an accessory into the first empty inventory slot. " +
      "Identify it by item name or by equipment slot (0-2 armor, 3-9 accessories as get_inventory shows them, 10-19 vanity). " +
      "Fails if the inventory has no empty slot." +
      INSTANT_ACTION,
    shape: {
      item: z.string().min(1).optional().describe("Equipped item name (case-insensitive)"),
      slot: int().min(0).max(19).optional().describe("Equipment slot 0-19, instead of item"),
    },
    check: (a) => ((a.item === undefined) === (a.slot === undefined) ? "give exactly one of item or slot" : undefined),
  },
  {
    name: "use_item",
    description:
      "Use an item once (potion, tool, summon), aiming at tile x,y if given. " +
      "Identify it by item name or inventory slot. " +
      "Items vanilla opens with a right click in the inventory (crates, Treasure Bags, Goodie / Herb Bags, Lock Boxes with a Golden Key, presents) are opened that way instead (without x,y): count opens that many (default 1, more than the stack opens all), " +
      "the loot spawns and is picked up as in vanilla, and report.result is {item, opened, requested, gained: [{name, count}]} (the inventory change, the containers themselves included). " +
      "A target tile seen before but not in view now is walked up to first (then the usual checks: reach, protection); " +
      "a never-seen one is refused with not_visible. " +
      "Explosives are refused: use blast. Waits for any swing still running, then checks the use really happened (a consumable lost one, a buff item's buff is active) and fails with a reason otherwise. " +
      "Calling use_item while another use_item is still running queues it (reply has queued: n) instead of cancelling the first, so several buff potions can be drunk back to back; " +
      "one wait_for_task then covers them all and report.result is {used: [{item, ok, detail}]} (the task fails if any use failed). " +
      "A pickaxe or axe aimed at a tile beyond its vanilla reach is refused with out_of_reach (reach = 5 tiles across / 4 up-down from the hitbox plus the tool's tileBoost: Copper/Tin tools reach about 3 tiles beside the body and only 2 rows below the feet); " +
      "a swing that leaves the tile undamaged fails (\"took no damage\"), otherwise detail says \"hit (x,y), damage N%\" or \"broke (x,y)\". " +
      "Buckets need x,y within the same reach: an Empty Bucket aimed at a liquid tile scoops it (Water/Honey/Lava Bucket; " +
      "the liquid must hold more than 100/255 in the 3x3 around the tile); " +
      "a filled bucket aimed at an empty, non-solid tile pours it (Honey Blocks form where honey meets water, Crispy Honey Blocks where honey meets lava, Obsidian where water meets lava: pour a Water Bucket on the empty tile just above a lava pool's surface, " +
      "1-3 Obsidian per bucket, most when each bucket hits fresh lava a few tiles from the last; " +
      "works in the Underworld too; then mine_vein the Obsidian; " +
      "pouring onto a tile holding a different liquid is refused by the game); " +
      "detail says \"scooped honey at (x,y)\" / \"poured water at (x,y)\", or why nothing happened. " +
      "A pour is watched for about a second and the detail says whether the liquid stayed at the target: \"poured: yes\", \"poured: partly\" or \"poured: no\" (e.g. " +
      "tile occupied by a Chair, or it drained away); " +
      "liquid stays put in a 1-wide pit with solid sides and floor. " +
      "Pouring a Lava Bucket where it could run into your own stand is refused unless you are lava-immune. " +
      "Teleports away (Recall Potion, Potion of Return, Teleportation Potion, Magic / Ice Mirror, Cell Phone, Shellphone, Magic / Demon Conch) are refused while you are Horrified (the Wall of Flesh is alive: The Tongue drags you back, or the Wall kills Horrified players when it reaches the world's edge) or while Queen Bee is alive (she never despawns for distance and follows you home, " +
      "ENRAGED outside the Jungle); force: true uses them anyway." +
      COORDS +
      STARTS_TASK,
    shape: {
      item: z.string().min(1).optional().describe("Item name (case-insensitive)"),
      slot: int().min(0).optional().describe("Inventory slot index, instead of item"),
      x: tileX().optional(),
      y: tileY().optional(),
      force: z
        .boolean()
        .optional()
        .describe("Use a teleport item (Recall Potion, mirrors, phones, conches) even while Horrified or with Queen Bee alive"),
      count: int().min(1).optional().describe("Containers (crates, bags, …) only: how many to open (default 1; more than the stack opens all)"),
    },
    check: (a) => {
      if ((a.item === undefined) === (a.slot === undefined)) return "give exactly one of item or slot";
      if ((a.x === undefined) !== (a.y === undefined)) return "give both x and y, or neither";
      return undefined;
    },
  },
  {
    name: "place",
    description:
      "Place a block, platform, torch or furniture (e.g. " +
      "'Work Bench') at tile x,y. The tile must be visible and empty (grass and small plants are fine; " +
      "grass seeds instead go ON their soil tile: Jungle Grass Seeds aimed at a Mud tile turn it into Jungle Grass; " +
      "plant does a whole area); it may not be part of furniture, a station, door, chest or other placed object. " +
      "Placing near the spawn point or in NPC houses is allowed (those areas only forbid breaking). " +
      "Furniture: x,y is the object's origin tile on the row directly above the floor (a Work Bench: its left tile, so y = floor row - 1; " +
      "a 3x2 table: its bottom-middle tile); it needs empty tiles for its whole size and a flat solid floor under every column (a Work Bench also stands on platforms). " +
      "A spot the game would refuse is rejected up front with the exact reason (which tile is in the way, no floor under which column, the y to use) and the nearest visible spots where it fits. " +
      "Walks within reach first, waits for any current swing/use to finish before switching to the item, and follows the item if it moved slots. " +
      "Succeeds only when the tile really holds the item afterwards and one was used from the inventory." +
      COORDS +
      STARTS_TASK,
    shape: { item: z.string().min(1).describe("Item name (case-insensitive)"), x: tileX(), y: tileY() },
  },
  {
    name: "plant",
    description:
      "Plant grass seeds (Jungle Grass Seeds on Mud, Grass Seeds on Dirt, Mushroom Grass Seeds on Mud, ...) on the exposed soil of an area: every visible soil tile touching air that a floor you can stand on reaches (vanilla item reach: ~5 tiles beside the body, " +
      "3 rows below the feet, ~4 above the head; " +
      "a 24-tall room's ceiling is out of reach), thinned to every `spacing`-th tile, nearest first, at most `max` or the seeds you have. " +
      "Walks to each spot (also into shallow water: seeds work on mud under water) and plants it; " +
      "unreachable spots are skipped and listed. " +
      "Use it to make a room dug out of mud count as jungle again (check_biome): each seed turns one Mud tile into Jungle Grass (+1 jungle tile); " +
      "underground grass spreads only a few tiles per 10 minutes, so plant as many as the deficit. " +
      "Seeds: ~1 in 70-100 jungle plants cut drops one (mine the plants). " +
      "Herb seeds (Daybloom Seeds, ...) go into the empty tile above each visible Planter Box or Clay Pot in the area: give the planter row or the row above it, both work. " +
      "Result {planted, spots, skipped, skippedDetail, seedsLeft}." +
      COORDS +
      STARTS_TASK,
    shape: {
      item: z.string().min(1).describe('Seed item, e.g. "Jungle Grass Seeds" or "Daybloom Seeds"'),
      x1: tileX(),
      y1: tileY(),
      x2: tileX().describe("Opposite corner (area at most 200 wide x 100 tall)"),
      y2: tileY(),
      spacing: int().min(1).max(50).optional().describe("Keep spots at least this far apart (default 1 = every exposed tile)"),
      max: int().min(1).max(500).optional().describe("At most this many seeds (default all you have, up to 200)"),
    },
    check: (a) =>
      Math.abs((a.x2 as number) - (a.x1 as number)) + 1 > 200 || Math.abs((a.y2 as number) - (a.y1 as number)) + 1 > 100
        ? "area is at most 200 wide x 100 tall"
        : undefined,
  },
  {
    name: "craft",
    description:
      "Craft an item `count` times, consuming ingredients. " +
      "Needs the station in range: fails with missing_station or missing_item naming what is needed. " +
      "Check list_recipes first. The result must fit into the inventory (onto a stack of it with room, or a free slot, counting the slot its last ingredients free): with no room it is refused before anything is used ('inventory_full: no room for … cheapest stacks: …': free a slot with drop_item, " +
      "then craft again), and a craft of several stops when the next result no longer fits (reason 'crafted N of M, then the inventory was full …'); " +
      "results never go onto the ground (if one ever does, the reason says where with its id and `dropped` lists it). " +
      "With with_intermediates=true, ingredients you are short of are crafted first from what you have, recursively (e.g. " +
      "Lesser Healing Potion: Sand -> Glass -> Bottle at a Furnace, then the potion), using only owned items and stations in range now; " +
      "the reply then lists intermediates [{item, crafted, planned}]. " +
      "Nothing is ever crafted without real ingredients and stations." +
      INSTANT_ACTION,
    shape: {
      item: z.string().min(1).describe("Result item name (case-insensitive)"),
      count: int().min(1).max(999).optional().describe("Times to craft, default 1. Careful: one craft can make many items (one Wooden Arrow craft = 25 arrows, one Torch craft = 3); " +
        "use `items` to ask for an item count"),
      items: int().min(1).max(99999).optional().describe("Instead of count: craft until at least this many items are made (e.g. " +
        "items 500 of Wooden Arrow = 20 crafts). The reply's `produced` is the item count made"),
      with_intermediates: z.boolean().optional().describe("Also craft missing intermediate ingredients first, default false"),
    },
  },

  // Building
  {
    name: "build_platforms",
    description:
      "Build horizontal rows of platforms (or blocks): bridges over gaps, floors, platform rows to stand or fight on. " +
      "Places tiles from x1 to x2 on row y; rows>1 adds more rows upward at y-spacing, y-2*spacing, ... " +
      "At most 200 tiles per call. Uses `item` if given (a block or platform), else any platform you have, else a cheap block (dirt, stone, wood...). " +
      "Walks along and stands on what it builds. " +
      "A single row is built RUNNING, the way a player bridges: it keeps moving along the row with the cursor on the row's front tile and places a block every item use (Stone Block: ~6 tiles/s, 200 tiles in ~35 game s in the open), slowing only where the body would step past what is built; " +
      "with clear_above it mines the corridor ahead in the same flow (pickaxe reach, swaps batched; " +
      "mining is then the limit, ~4 tiles/s with a Nightmare Pickaxe). " +
      "Every placement is on the row itself (y): no walk of the task ever builds in the rows above a single row, and result.misplaced counts blocks of ours found above it (should be 0). " +
      "Other cases (several rows, support columns, the first approach from off the row, a stall) stop and place every tile in reach before moving on; " +
      "the walk itself builds only with the same item (where it bridges ahead along the row, those tiles are the requested item and count as placed); " +
      "uses real placement (needs something to attach to: an adjacent block/platform or a wall). " +
      "A row with nothing to attach to anywhere (an upper row in the open sky) first gets a support column of the same item from its end nearest you straight down to the row below or the ground (at most 50 tiles), like pillaring up to it. " +
      "Tiles already occupied, in NPC houses, with nothing to attach to, or unreachable are skipped and reported; " +
      "so are solid blocks right above water/honey unless seal_liquid is true (they would seal the surface; " +
      "the walks never bridge with blocks right on a water surface either: out of platforms there, they fail). " +
      "Stops when the item runs out. clear_above N tunnels a flat corridor (Wall of Flesh hellbridge). " +
      "A single row that can't attach (nothing to attach to from its first tile, or cut off after a gap: knocked off the bridge?) FAILS with the reason. " +
      "Over lava or a deadly drop it never stands on the bridge's newest tile: one finished tile always stays between you and the tile being placed (knockback at the tip threw the player into the lava). " +
      "With set_reflexes auto_defend on, it pauses to shoot what comes in reach and to dodge incoming projectiles (Demon sickles), backing off the tip first; " +
      "knocked off over lava with a grappling hook equipped, a reflex hooks the bridge and climbs back (the task resumes); " +
      "in lava with lava immunity it wades out where a shore is in reach (blocks can't be placed into lava). " +
      "report.result: {item, placed, remaining, skipped, skippedReasons, skippedTiles, supportPlaced, tunnelMined?, protectedAbove?, tipRetreats?, misplaced, placedRunning (tiles placed while running), corridorLeft? " +
      "(clear_above: what still stands in the corridor)}." +
      COORDS +
      STARTS_TASK,
    shape: {
      x1: tileX(),
      x2: tileX(),
      y: tileY(),
      item: z.string().min(1).optional().describe("Block or platform item name; default: any platform, else a cheap block"),
      rows: int().min(1).max(20).optional().describe("Number of rows, default 1"),
      spacing: int().min(1).max(50).optional().describe("Tiles between rows (upward), default 8"),
      clear_above: int()
        .min(0)
        .max(6)
        .optional()
        .describe("Single row only: tunnel through terrain standing on the row: mine the known blocks in this many rows above it (3 = room for the body, 6 = room to jump: use 6 for the hellbridge) before building each column, and replace hot row tiles (hellstone) with the item; " +
          "when the row is done one more pass clears what is left over the whole x1..x2 (stretches whose row already existed; " +
          "a row that exists everywhere is accepted with clear_above and only swept), and result.corridorLeft / the reason's CORRIDOR NOT CLEAR lists what could not be cleared (protected tiles: doors, furniture); " +
          "for a Wall of Flesh hellbridge you can run along without stopping. " +
          "Default 0"),
      tip_guard: z
        .boolean()
        .optional()
        .describe("Single row of blocks over lava/a deadly drop: keep one block on the row above the newest tile (moved along as the bridge grows) so a knockback toward the open end stops against it; " +
          "slower. Remove the last one (mine) before throwing anything off the end. " +
          "Default false"),
      run: z
        .boolean()
        .optional()
        .describe("Single row: build it running (place while moving, default true); " +
          "false = the old stop-and-place way (stand, place every tile in reach, walk on), about half as fast"),
      seal_liquid: z
        .boolean()
        .optional()
        .describe("Allow solid blocks on tiles right above water or honey, by this row and by its walks (default false: those tiles are skipped with reason 'over liquid', since a block row closes the surface and nobody under it can swim up through it; " +
          "platforms can be swum through). Set true only to seal a pool on purpose"),
    },
  },

  {
    name: "build_house",
    description:
      "Build a valid town-NPC house (Merchant, Nurse, Demolitionist, Arms Dealer… need one each) with real placement: frame of blocks (floor, walls, ceiling), a door in one side wall, background walls on every inside tile, then a table (or work bench), " +
      "a chair and a torch. " +
      "x,y = the bottom-left tile of the frame (floor row); " +
      "omit both to pick the best visible spot within 30 tiles on ordinary uneven ground, scored by distance and work: ground under at least a third of the floor, floor gaps up to 4 deep get blocks placed over them, natural bumps (dirt/grass/stone, " +
      "outside protected areas) up to 2 tiles above the floor inside the house or in the door spot are mined first, open air above that (cuttable plants count as air), no trees or natural background walls, room to stand outside the door (2 wide, 3 high, " +
      "on ground). Your own platforms in the way are handled: unprotected platforms inside the house or in the doorway are mined, ones in the frame are mined and replaced by blocks (a door needs solid blocks above and below; " +
      "platforms don't count); protected ones (spawn area, holding something up) reject the spot. " +
      "When no spot is found the error lists the top 3 rejection reasons with counts and an example each, plus the cheapest fix: the nearest spot that fits after groundwork, as ready calls (e.g. " +
      "build_platforms {x1, x2, y, item: 'Stone Block'} to lay the floor over a drop, chop_tree {x, y} for each tree in the plot, then build_house {x, y, door}); " +
      "with x,y and trees in the plot it names the trees to chop. " +
      "With x,y the same bump mining applies and dips are built over; " +
      "without door, the door goes on a side with room to stand outside, the side facing you first. " +
      "Never builds in front of an existing door: a house must leave at least 2 free columns before a neighbouring door (two houses with 1 tile between them make one unreachable). " +
      "Half blocks and slopes in the frame are hammered flat with your hammer, one swing per click (furniture and doors can't stand on them); " +
      "a block that doesn't get flat within a whole shape cycle is mined and replaced by a full block (needs a pickaxe). " +
      "Reruns are safe: running build_house again at the same x,y after a partial build keeps everything already there (frame blocks, its own door, open or shut, background walls, table/work bench, chair, torch, bed) and places only what's missing. " +
      "Default size 10x6 outer (frame included): vanilla's minimum of 60 tiles; " +
      "height at most 7 so the ceiling stays in reach. " +
      "The reply lists frameBlocks, floorGapsToFill, mineFirst, platformsReplaced, flatten, workBenchAt {x, y, inside?}, craftAtBench, bedAt and kept (parts already standing). " +
      "Materials come from your inventory: blocks for the frame (Wood first, then other wood, Stone, bricks, Dirt…; " +
      "existing blocks in the frame's place are kept), owned doors/tables/chairs/torches/house walls first. " +
      "What is missing is crafted first when possible from any wood you have (Wood, Boreal Wood, Rich Mahogany, Ebonwood, Shadewood, Palm Wood, Pearlwood, Ash Wood: e.g. " +
      "Ebonwood Door 6, Ebonwood Chair 4, Ebonwood Table 8, Ebonwood Wall 4 per wood, each item from the wood you have most of; " +
      "Dirt Wall/Stone Wall 4 per block) at a Work Bench; " +
      "Torch from Gel + any wood needs no station. " +
      "No Work Bench in range: it places one itself on the new floor inside the house, on the table's spot, right after the frame (one from your inventory, else crafted from 10 wood; " +
      "it then is the house's table, so no table is crafted) and crafts the rest there before the door and walls; " +
      "a Work Bench already in the house is used; " +
      "only when a table already stands on that spot does the bench go beside the house (with only the table missing it just crafts a Work Bench as the table). " +
      "place_bed: true (needs a Bed in the inventory, width 10+) also places the bed inside between the door and the table and, once vanilla calls the house valid, sets your spawn point there (like use_bed); " +
      "a successful house without it says so when you carry a Bed. " +
      "If anything is short it fails up front with missing_item listing exact counts and where to get them; " +
      "a site that isn't clear fails with bad_params naming the tile (tree: chop_tree it or pick another spot). " +
      "The player stands inside while building and walks out through the door at the end (move_to opens/closes doors). " +
      "Then vanilla's housing query runs: succeeded = valid house; " +
      "failed = built but vanilla's reason (e.g. " +
      "missing walls). report.result: {x, y, width, height, door, valid, reason?, placed {work bench, frame block, flattened block, replaced shaped block, door, background wall, table, chair, torch, bed}, skipped, skippedReasons, exitedThroughDoor, " +
      "housing, spawnSet? and spawn? (place_bed), hint?}." +
      COORDS +
      STARTS_TASK,
    shape: {
      x: tileX().optional().describe("Left column of the house frame; omit x and y to find a spot automatically"),
      y: tileY().optional().describe("Floor row of the house frame (its bottom row)"),
      width: int().min(8).max(30).optional().describe("Outer width incl. frame, default 10"),
      height: int().min(5).max(7).optional().describe("Outer height incl. frame, default 6"),
      door: z.enum(["left", "right"]).optional().describe("Side wall for the door; default the side its door already stands on (rerun), else a side with room to stand outside (2 wide, 3 high), the one facing the player first"),
      place_bed: z.boolean().optional().describe("Also place a Bed from your inventory inside and set your spawn point there once the house is valid; " +
        "default false"),
    },
    check: (a) => ((a.x === undefined) === (a.y === undefined) ? undefined : "give both x and y, or neither"),
  },
  {
    name: "check_housing",
    description:
      "Town NPC housing status. With x,y (any visible open tile inside a room): vanilla's housing query, like the housing icon's '?' — housing {valid, message (vanilla's text, e.g. " +
      "'This housing is suitable for a new resident.' or what is missing), missing? " +
      "[light source, door, table, chair], occupied, occupant?, room {x1,y1,x2,y2,tiles}}. " +
      "Always: residents [{name, type, homeless, homeX?, homeY?, pet}], homeless [names], notYetHere [{name, canMoveIn, condition, missing?, useful}] for useful NPCs the world lacks (Guide, Merchant: 50 silver in inventory, Nurse: Life Crystal used + Merchant, " +
      "Arms Dealer: bullets or a gun, Demolitionist: explosive + Merchant, Dryad: a boss defeated, …; " +
      "checked live with the game's own rules). " +
      "An NPC that canMoveIn arrives during the day once a free valid house exists.",
    shape: { x: tileX().optional(), y: tileY().optional() },
    readOnly: true,
    check: (a) => ((a.x === undefined) === (a.y === undefined) ? undefined : "give both x and y, or neither"),
  },
  {
    name: "check_biome",
    description:
      "Is this spot (and a planned arena) in the Underground Jungle, by the game's own rule? " +
      "Queen Bee is ENRAGED unless you are in the jungle biome AND your top edge is below the surface layer line; " +
      "engine fights lost that way. The game counts jungle tiles (Jungle Grass, jungle plants, Jungle Vines, Hive, Lihzahrd Brick; " +
      "NOT Mud: a room dug out of mud loses the jungle) in a 169 x 124 tile box centred on the player; " +
      "140 or more = jungle. " +
      "Returns here {x, y, biome, zoneJungle, jungleTiles (the game's count around you, what the biome music/background tell you anyway), seenJungleTiles, threshold, aboveSurface, queenBeeEnraged}, scan {width, height}, surfaceLine {y, minFeetRow (highest feet row below it), " +
      "safeFloorRow (with ~8 rows for jumps)}, " +
      "and with x1,x2 (an arena's columns, at row y, default yours) arena {samples [{x, seen, enough}] every ~15 columns, minSeen, minAt, allEnough, countsForAll {x1,y1,x2,y2} (tiles there count for every sample), verdict}. " +
      "Arena samples count only tiles you have SEEN (a lower bound): stand at each end and call check_biome again to read the game's real count there. " +
      "Short of 140? plant Jungle Grass Seeds on exposed Mud near that end (each seed = 1 tile; " +
      "grass barely spreads underground), or move the arena toward the side that reads jungle. " +
      "get_state's jungleTiles shows the same count as 'N/140'.",
    shape: {
      x1: tileX().optional().describe("Arena's left column (with x2)"),
      x2: tileX().optional().describe("Arena's right column (with x1), at most 3000 wide"),
      y: tileY().optional().describe("Arena's standing (feet) row, default the player's"),
    },
    readOnly: true,
    check: (a) => ((a.x1 === undefined) === (a.x2 === undefined) ? undefined : "give both x1 and x2, or neither"),
  },
  {
    name: "check_bridge",
    description:
      "Wall of Flesh pre-fight check: is the bridge row x1..x2 (standing row y, default yours) clear to run and shoot along? " +
      "The fight runs flat out along one row and shoots back along it at a wall whose mouth is at the row's height; " +
      "instance 0 lost its first fight to a ruined house standing ON the bridge row 150 tiles from the summon spot (a solid column on the row under a roof 4 rows up: the run stopped there, the wall arrived 9 s later) after walls and single blocks on the row had hidden the wall from every shot. " +
      "Returns {y, x1, x2, clear, blocked, obstacles [{kind, x1, x2, rows?, blocks, protected? " +
      "(a tile of it is protected: no tool mines it), object? " +
      "(furniture or a chandelier sits in the row there)}], unseenColumns?, unseenFrom?, summary}. " +
      "Kinds: wall (solid in the body's height: the run stops; " +
      "blocks: true), block (one block standing on the row: stepped over, but it hides the wall from shots), " +
      "low_ceiling (rows = free rows over the floor, fewer than the 6 a dodge jump needs: a building or rock the bridge was tunnelled through), " +
      "gap (no floor; 2+ wide blocks the run), platform (a platform floor: lasers from below pass). " +
      "Only tiles you have SEEN count (unseenColumns: walk the bridge once, then check again). " +
      "Fix everything it lists before throwing the doll: mine_area {x1, y1: y-5, x2, y2: y} over each stretch (a protected leftover such as a door: inspect it, open or remove it by hand), fill gaps with place / build_platforms item \"Stone Block\", " +
      "then check again until clear is true. " +
      "doll: \"left\" / \"right\" also checks the throw: the 6 columns past that end must have lava under the row (doll {ok, rock [{x, y}], unseen?, summary}; " +
      "instance 0's third fight: a rock rib under the tip caught the first two throws); rock there makes clear false. " +
      "attack reports the same at the fight's start (recent event 'attack: BRIDGE row ...') and walks round a blocking obstacle (progress OBSTACLE on the bridge row), which costs seconds the wall uses.",
    shape: {
      x1: tileX().describe("One end of the bridge"),
      x2: tileX().describe("The other end, at most 3000 away"),
      y: tileY().optional().describe("The standing (feet) row on the bridge: one above the bridge's blocks; default the player's"),
      doll: z.enum(["left", "right"]).optional().describe("The end the Guide Voodoo Doll is thrown from (and the way): check that only lava is below the 6 columns past it"),
    },
    readOnly: true,
  },

  // Combat
  {
    name: "attack",
    description:
      "YOU choose the weapon, ammo and strategy (get_inventory shows damage, useTime, ammoType; " +
      "get_entities shows the enemy's defense): pass weapon (item name or slot), optionally ammo and strategy. " +
      "The mod then only does what must happen within a second: aiming, dodging, stepping. " +
      "Omitting weapon/strategy is a convenience (auto: highest damage-per-second after the target's defense, by weapon style; " +
      "never an explosive, a reserved stack or a magic weapon without mana for 4 shots), not a plan; " +
      "in a real boss fight auto once switched to a useless Wand of Sparking. " +
      "If the chosen weapon becomes unusable (gone, out of ammo/mana) it falls back to the best alternative and reports it (a weapon_switch event, a recent event and result.switches) and switches back once it works again; " +
      "fallback: false stops the task with the reason instead. " +
      "The chosen ammo is moved to the front of the ammo slots (vanilla fires the first matching stack in ammo slots 54-57, then the inventory) and put back when the task ends; " +
      "a named ammo is the only ammo fired while some is left; " +
      "when it runs out mid-fight the same weapon fires the first other ammo of the class not in set_reflexes reserve_ammo (weapon_switch event \"attack: <ammo> ran out, firing <other> …\"; " +
      "a weapons list moves to its next entry instead), and only with none left the weapon falls back / the task stops; " +
      "pass ammo \"auto\" (or omit it) to fire whatever matching ammo is left in vanilla order. " +
      "strategy: auto (melee closes in, ranged keeps 8-15 tiles), kite (ranged: keep keep_distance tiles, default 12, and keep running along the ground/arena), hit_and_run (melee: step in, swing, back off), hold (stand your ground; " +
      "only dodging moves you), flee_and_shoot (ranged: keep moving away, shooting backwards), fly_kite (ranged + wings, boss fights: kite in the air at keep_distance, hovering 7-13 tiles above the ground, dropping to a floor to refill the wings; " +
      "dodges fly up/down too and anticipate the Twins' dashes; " +
      "on the ground over 3 s (the takeoff fails) it kites on the ground, retrying the takeoff every 3 s, and progress says STUCK; " +
      "without wings it runs as kite). Dodging predicted contact is always on; " +
      "with wings or rocket boots the dodges also fly. " +
      'Fight hostile enemies: closes in for melee or keeps its distance for ranged/magic (per strategy), and does not trade hits — when an enemy is about to touch you (from its hitbox and velocity) it backs off or jumps, never into a hole or lava, ' +
      'still swinging/shooting (melee becomes hit-and-run). ' +
      'target: an entity id from get_entities, "nearest", "boss" (the nearest boss in sight, else a living boss not on screen yet: the boss list of get_state counts, see BOSS FIGHTS) or "all" = every visible hostile within radius, nearest first, until none remain (one call clears a group). ' +
      'With "all", a hostile it can\'t hit from where you are and whose body can\'t get at you (a Demon behind the terrain) is skipped after ~1.5 s and never picked (one its walk is still heading for is kept): the task then ends succeeded "no reachable hostiles left (N in sight …)" while any skipped one is still in sight within radius. ' +
      'With "all" and a ranged weapon, a target in a clear line of fire within 40 tiles is shot at once and approached only by plain steps along the floor you stand on (never off a platform row, down a drop or onto hot blocks). ' +
      'The weapon is used every tick on whatever can be hit right now, whatever the movement is doing (closing in, kiting, dodging, walking a path, retreating): the target when it is in reach (melee) or in line of sight and range (ranged), else the best other visible hostile that is (casters and shooters first, ' +
      'then the one nearest soon; never town NPCs or critters), and progress says \"hitting <name> on the way\"; ' +
      'target \"all\" also switches to a hostile that has been hittable for 1/3 s, or much nearer (8+ tiles) for 3/4 s, instead of walking on to a far or unreachable one. ' +
      'In boss fights other hostiles are hit only while the boss is out of sight or well out of range. ' +
      'Below retreat_below of max life with no healing potion available (quick-heal reflex handles the rest) it stops attacking, runs away for up to 3 s and fails with reason "low life". ' +
      'When it finishes, wait_for_task\'s report.result is {killed, kills: [names], damageTaken, durationS, dodges, retreated, potionsUsed, ammoLeft?, weapon, ammo?, strategy, switches?: [messages], dropsAt?: [{name, x, y}] (where kills were seen dying: their loot lies there; ' +
      'a worm drops it at its head (Souls of Flight from a Wyvern), often 30-50 tiles from the segment shot: pick_up_items there)}; ' +
      'progress shows the weapon + ammo in use (marked auto or fallback) and the strategy. ' +
      'Every attack dodges the other visible hostiles nearby (a flock, a crowd) and hostile shots coming in, not only its target. ' +
      'Worm enemies (Wyverns, Bone Serpents, Diggers: segments sharing one life): the head is the target, the shot goes at the segment worth most (led by its seen motion) and every segment is dodged. ' +
      'Never targets town NPCs or critters.' +
      " BOSS FIGHTS (the target is a boss, e.g. " +
      "target \"boss\"): START IT AT ONCE after the summon: right after use_item <summon item> (or as the next run_plan step) call attack target \"boss\"; " +
      "the boss is alive at once (get_state lists it) but still off screen, and attack takes it: the reply has waiting, it stands ready (hold, dodging the hostiles and shots in view, hitting minions in reach) and fights the moment it comes into view; " +
      "progress says \"not in view yet\", and it fails after 20 s without it. " +
      "Don't wait for it to show up first (two real Queen Bee fights took their first hits during such a wait). " +
      "It never pathfinds and never leaves the arena; " +
      "with a ranged weapon it kites back and forth across the arena (turning near the ends) shooting with lead aim, and dodges dashes sideways, by jumping, or by dropping through the platform underfoot. " +
      "Visible hostile projectiles coming at you (stingers) are dodged too (dodge_projectiles, default true). " +
      "Charging bosses (Queen Bee charges level with you, far faster than you run): it jumps over the charge. " +
      "That needs 5+ free rows above your head (or a platform to drop through onto an open floor): in any ground boss fight under a low ceiling the progress starts with CRAMPED and a recent event says so - cancel, move_to open floor, attack again. " +
      "HOLES in the arena floor (gaps 2-12 columns wide in the floor or platform row you stand on, inside the arena): progress starts with HOLES and a recent event lists them (\"HOLES in the arena floor at x6036-6038, x6046-6052 ... " +
      "fighting on x6039-6045 only\"): the fight then keeps to the unbroken stretch around you (the holes act as arena ends, for steps, kiting and dodges alike), and when that stretch is under 16 columns it first walks to the widest unbroken stretch of the floor in the arena (a recent event says where); " +
      "better: cancel and fill them (build_platforms over each) or move to an unbroken floor yourself. " +
      "A break in a platform row over a wide open floor is not a hole (a way down). " +
      "It never drops through a platform into a nook or pit below, and after a fall through a hole (a knockback) it walks back up (progress OFF THE FLOOR). " +
      "Queen Bee is ENRAGED while you are not in the jungle biome or above the surface layer (a room dug in plain mud reads biome caverns: check_biome with the arena before summoning, plant Jungle Grass Seeds around where it is short): progress then starts with ENRAGED and a recent event says why; " +
      "engine tests lost every such fight. Jumping bosses (King Slime): it predicts the landing from the jump, runs out from under it or UNDER it to the other side while it is high (its hitbox is huge), learns its jump rhythm and keeps a stance from which the next jump can be dodged, " +
      "and avoids being pinned at an arena end; " +
      "give it a wide flat arena (80+ tiles), progress says CORNERED when little arena is left behind you. " +
      "The boss is the target: a minion is shot only when it is right next to you, unless kill_minions: true (then any minion about to reach you is shot first). " +
      "A boss that leaves the screen stays the target: you don't see where it is, so it keeps kiting by the last sighting (carried along its last motion) and shoots again once it is back in view. " +
      "Skeletron: it watches the head's spin (its sprite spinning); " +
      "while the head hovers, auto stays in the arena's middle moving back and forth (so a spin never starts near an end), and while it spins every strategy but hold runs straight away from it, keeping keep_distance (it is slower than you); " +
      "progress says SPINS. Wall of Flesh (target \"boss\" as soon as get_state lists it, in view or not: not seen yet, it stands ready until the wall comes into view; " +
      "off screen, it goes by the last sighting, also one seen by the attack before: switching weapons needs no retry): it keeps keep_distance (default 44) tiles between the wall's front edge and you along the bridge (arena = the bridge's ends, up to 3000 wide; " +
      "the gap is capped so the wall never leaves the screen: a 1363x1360 window shows only ~37 tiles each way, and while it is out of sight the run waits for it instead of running on; " +
      "default scan 1500 each way): it runs ahead when the gap shrinks (sooner the faster the wall is), stands and shoots an eye (defense 0, else the mouth) when the gap is wide again (kite: walks back toward it instead of standing), never steps toward it while dodging, " +
      "leads with the wall's motion; progress shows the gap, the bridge left and END OF THE BRIDGE (and ON PLATFORMS: build the bridge of blocks, e.g. " +
      "Stone Block; eye lasers from below pass through platforms, benchmarked 4/6 kills vs 11/12 and ~200 more tiles used); " +
      "result.travelledTiles and outOfSightS (seconds the wall was out of view). " +
      "The bridge row must be clear (check_bridge before the doll is thrown): at the start a recent event 'attack: BRIDGE row ...' lists walls, blocks, low ceilings and gaps seen ahead on it; " +
      "something the run can't pass within 30 tiles ahead is walked round at once (dug through or climbed over; " +
      "progress OBSTACLE on the bridge row), as is a run that got stuck. " +
      "The Destroyer (target \"boss\" = its head; " +
      "it counts as seen while any segment is on screen): every shot goes at the visible segment worth most (head defense 0, body 30, tail 35; " +
      "nearer and more neighbours for piercing arrows), led by the segment's seen motion; " +
      "the Daedalus Stormbow's arrows are led from where its volleys start (high above the target), so it needs no line of sight; " +
      "kill_minions: true shoots Probes in sight within 30 tiles first (engine: the difference between losing and winning). " +
      "The Twins: after one eye dies it goes on with the other; " +
      "with wings the dodges anticipate their dashes (each eye in range is treated as if it dashed now) and it flies past an eye that pins you at an arena end (engine: kite keep_distance 28 spazmatism_first won 7 of 9). " +
      "Skeletron Prime: spin handling as for Skeletron, hands_first shoots its four arms first. " +
      "Plantera (target \"boss\" = her body): her three hooks are invincible and only dodged (never shot), tentacles and spores are minions (kill_minions shoots the ones about to reach you), seeds are dodged like any projectile; " +
      "progress says PLANTERA ENRAGED while you stand outside the Underground Jungle (double damage: go back in). " +
      "Engine: an arena 160 wide and 22-30 tall with NO platform rows, strategy kite, keep_distance 28 won every fight; " +
      "a 14-tall tunnel lost most. Golem (target \"boss\" = its body, which can't be hurt while the head is on): it shoots the head first, then the body (hands_first: a fist first, least life first; " +
      "the fists punch from across the room, so this halves their hits); " +
      "the invincible free head is only dodged; " +
      "fist punches are anticipated like dashes; " +
      "progress shows the head's life or 'head down, body N%' and GOLEM ENRAGED outside the Underground Jungle. " +
      "Engine: fought from a full-width platform row ~28 above the floor (Golem can't jump that high) with Venus Magnum + Chlorophyte Bullets, strategy auto, target_part hands_first won 6 of 7; " +
      "on the floor every fight was lost. Lunatic Cultist (target \"boss\"; " +
      "kill the Lunatic Devotees at the Dungeon entrance first, it rises when the last dies): it shoots only the real Cultist, never a decoy (a decoy hit summons a Phantasm Dragon or an Ancient Vision), out to 50 tiles; " +
      "during its RITUAL it goes to the far side of the real one and shoots it (that breaks the ritual), and when it teleported out of sight it flies up toward its last sighting; " +
      "progress says RITUAL and lists the summons; " +
      "kill_minions shoots the summons when the Cultist can't be shot. " +
      "Celestial Pillars (target \"pillar\" = the nearest one, map icons show them): a boss fight anchored on the pillar (kite around it inside arena, evasion against everything near); " +
      "while its shield holds it shoots the pillar's enemies (shooters first, then the nearest, never a rolling Selenian, out to 50 tiles; " +
      "other hostiles such as jungle Derplings only within 12 tiles: their kills don't count), then the pillar; " +
      "shield up with the pillar over 110 tiles away and none of its enemies in range, it walks toward it (pathfinding, shooting hostiles in the way without stopping) to 90 tiles, then fights from there (a given arena it walked out of is replaced by the one around the new stand). " +
      "progress shows the shield's kills left; get_state.lunar lists every pillar. " +
      "With a Selenian near the line of fire it holds that shot (they reflect bullets). " +
      "Engine: no pillar fell in one life; the shield count survives deaths, and the Solar Pillar fell over two lives (no wings, Venus Magnum + Crystal Bullets, auto), see docs/bosses/lunar-pillars.md. " +
      "Moon Lord (target \"boss\" = its core): it shoots an open eye (the head's first, hands_first: the hands'), then the core once the eyes are down, never the invincible True Eyes; " +
      "the Phantasmal Deathray is dodged as a sweeping beam (progress says DEATHRAY). " +
      "Engine: Beetle armour + Frozen Turtle Shell + Cross Necklace + Charm of Myths, Vortex Beater + Chlorophyte Bullets, kite keep_distance 24, hands_first won 3 of 3 on a 600-wide bridge; " +
      "Shroomite (damage) died every time. Ends with killed, or fails with \"boss fled\" when it despawns alive (e.g. " +
      "the Eye of Cthulhu at dawn). Boss results add {boss, bossKilled, bossLifeLeftPct (when not killed), enragedS (seconds Queen Bee was enraged, when she was)}; " +
      "progress shows boss life %, ammo, potions and dodges. " +
      "Before a boss: build an arena first (build_platforms: 2-3 rows of platforms 60-100 tiles long, spacing ~5 so you can jump between rows), stand on it, carry a bow + plenty of arrows and healing potions, then attack with heal_below ~0.5 and retreat_below 0 (running away from a flying boss doesn't help). " +
      "Use wait_for_task with a long timeout (fights take minutes) and check get_state between waits. " +
      "get_boss_info has summon/strategy facts." +
      STARTS_TASK,
    shape: {
      target: z
        // some MCP clients send a number in a string|number union as a string ("123")
        .union([int(), z.string().regex(/^\d+$/).transform(Number), z.literal("nearest"), z.literal("boss"), z.literal("all"), z.literal("pillar")])
        .describe('Entity id of a hostile enemy (a number; "123" also works), "nearest", "boss" (nearest living boss), "all" (clear every visible hostile within radius) ' +
          'or "pillar" (Lunar Events: the nearest Celestial Pillar: its enemies until the shield drops, then the pillar)'),
      radius: z.number().min(1).max(40).optional().describe('For target "all": search radius in tiles, default 25'),
      retreat_below: z
        .number()
        .min(0)
        .lt(1)
        .optional()
        .describe("Retreat (and fail with 'low life: retreated to (x,y) …' plus what to do next) below this life fraction when no healing is available (no potion, or Potion Sickness): it walks to the safest stand within 14 tiles (farthest from the attackers, touching nothing hot, " +
          "not over lava, under a roof if there is one), else runs along the floor away from them; " +
          "default 0.3, 0 = never. For a way out that works in every task see set_reflexes emergency_item"),
      heal_below: z
        .number()
        .min(0)
        .lt(1)
        .optional()
        .describe("Quick-heal below this life fraction while this attack runs (only raises the set_reflexes threshold), e.g. 0.5 for a boss"),
      arena: z
        .object({ x1: tileX(), x2: tileX() })
        .optional()
        .describe("Boss fights: the tile columns to stay within (6-3000 wide; " +
          "Wall of Flesh: the whole bridge). Default: the arena last given for this same boss while it lives (reply arenaNote says so), else the walkable ground/platform span around you, up to 50 tiles each way (Wall of Flesh: 1500)"),
      kill_minions: z
        .boolean()
        .optional()
        .describe("Boss fights: shoot any minion about to reach you before the boss (default false: the boss first, minions only when right next to you)"),
      dodge_projectiles: z
        .boolean()
        .optional()
        .describe("Boss fights: also dodge visible hostile projectiles coming at you (stingers, arrows), like contact (default true)"),
      weapon: z
        .union([z.string().min(1), int().min(0).max(57)])
        .optional()
        .describe('The weapon to fight with: item name or inventory slot 0-57 (get_inventory). ' +
          'Used exactly; omitted or "auto" = the mod picks (convenience only)'),
      weapons: z
        .array(z.object({
          weapon: z.union([z.string().min(1), int().min(0).max(57)]),
          ammo: z.string().min(1).optional(),
        }))
        .min(1)
        .max(6)
        .optional()
        .describe('Instead of weapon/ammo: an ordered list, e.g. [{weapon: "Beenade"}, {weapon: "Musket", ammo: "Musket Ball"}]. ' +
          "Each entry is used until it is gone or out of its ammo, then the next one takes over by itself (weapon_switch event, result.switches), never back; " +
          "fallback applies after the last one; a Grenade (its blast hurts you) is never thrown at anything within 10 tiles: the next entry takes that shot"),
      ammo: z
        .string()
        .min(1)
        .optional()
        .describe("Ammo item name to fire (must fit the weapon's ammoType, e.g. " +
          "Flaming Arrow for a bow); the only ammo fired while some is left, then other ammo of the class not in reserve_ammo. " +
          "omitted or \"auto\" = vanilla's ammo slot order"),
      strategy: z
        .enum(["auto", "kite", "hit_and_run", "hold", "flee_and_shoot", "fly_kite"])
        .optional()
        .describe("How to move: auto (default), kite, flee_and_shoot and fly_kite need a ranged/magic weapon (fly_kite also wings), hit_and_run a melee one, hold any. " +
          "A shooter target (Skeleton Archer, Demon…) is shot from up to 40 tiles; " +
          "with a ranged weapon and no clear straight shot (a lip or a ledge's corner in the way) the attack walks to the nearest stand within 10 tiles that has one, also under hold (hold otherwise never moves)"),
      keep_distance: z
        .number()
        .min(3)
        .max(60)
        .optional()
        .describe("kite / flee_and_shoot / fly_kite: distance to keep in tiles, default 12; " +
          "Skeletron: the gap kept from the spinning head; " +
          "Wall of Flesh: the gap kept ahead of its front edge (default 44)"),
      target_part: z
        .enum(["head", "hands_first", "spazmatism_first", "retinazer_first"])
        .optional()
        .describe(
          'Bosses with parts (Skeletron, Skeletron Prime, Golem): "head" (default) shoots the head; ' +
          '"hands_first" shoots a visible hand / arm (Prime: Cannon, Saw, Vice, Laser; ' +
          'Golem: its fists; least life first) while one is alive, then the head (Golem: the head, then the body). ' +
          'Movement and dodging always follow the head. ' +
          'The Twins: "spazmatism_first" targets Spazmatism (cursed flames) while it is alive and in sight, then Retinazer; ' +
          '"retinazer_first" the other way round (without either: the nearer eye first, then the other).',
        ),
      fallback: z
        .boolean()
        .optional()
        .describe("Default true: if the chosen weapon becomes unusable, use the best alternative (reported). " +
          "false = stop the task instead. A named ammo running out always stops it"),
    },
  },
  {
    name: "set_reflexes",
    description:
      "Configure automatic behaviour while you drive: auto_defend (hit hostile enemies in reach, or that just hit you, while idle, waiting, moving, exploring, chopping, mining, placing, picking up or walking to an NPC: the task pauses and resumes after the fight; " +
      "attack and an item use already under way keep the controls; " +
      "a ranged weapon engages from 25 tiles with line of sight, the enemy that will be nearest soonest first (a diving Eater of Souls before a slow zombie) and then kept as the target until it dies, leaves reach / range or another has been clearly more dangerous for half a second (no flipping between two of a crowd), " +
      "and it steps or jumps out of the way of a predicted contact instead of standing still (incoming shots — projectiles, and the Fire Imp's Burning Spheres, which fly through blocks — with a hop timed for when the shot arrives; " +
      "near a fatal drop such as a bridge's tip over lava it never hops, it steps away or stands); " +
      "teleporting casters (Fire Imp, Goblin Sorcerer, Dark Caster: a hit stops their volley) are shot first; " +
      "arrows and bullets don't pass blocks, a sword does; " +
      "only enemies that can actually get at you count: one behind a wall, a closed door it can't open (most fighters open doors, zombies and skeletons only in a Blood Moon), across a gap or under a floor is never fought, dodged or backed off from and never pauses the task (move_to's passing fire may still shoot it with a clear shot), " +
      "while ghosts and worms that pass through blocks, bosses, shooters with a clear shot or shots that pass blocks, and incoming projectiles always count; " +
      "wall spiders (Wall Creepers, Black Recluses, Blood Crawlers) crawl only over background walls, and rock or dark chasms you haven't seen are not a way through; " +
      "each engagement says why the enemy counted (reflex auto_defend `reach`, recent event \"auto-defend vs X: reachable by walk|fly|climb|dig|contact|boss|shot|unknown-cells\"); " +
      "near a fatal drop such as a chasm rim it first walks 5 tiles back from the edge (once: a hit or the attacker in the way ends it and the fight takes over; " +
      "if that keeps holding a task whose own way leads along the rim — 3 back-offs in 20 s, or 3 s held with nothing to hit — the rim is ignored for 30 s with a recent event \"the rim back-off kept holding …\"), never dodges toward it, and steers against a hit's knockback in the air; " +
      "a defence that can't do anything — enemies out of sight and reach, e.g. " +
      "hovering over a shelter roof, nothing closing in or landing hits — releases the paused task after ~4 s (never while it has an enemy in reach to hit or one touched you within 2 s) with a recent event \"auto-defend: … can't reach them (in shelter?) - task … resumed\" and re-engages when one closes in; " +
      "under fire — two or more projectile hits (e.g. " +
      "Jungle Spikes from a Spiked Jungle Slime in the dark) within 8 s with nothing hit back — it places a torch toward the shooter (so it can be seen and shot), shoots back blind along the way the shots came in while it stays unseen, and if nothing lands backs off ~16 tiles away from it (up to 3 times; " +
      "a hostile in reach on the way is still hit), with a sticky recent event \"under fire: repeated hits from … coming from the <side> …\" and reflex {kind: \"under_fire\"}: then light the area, attack the shooter or leave that spot; " +
      "line of fire — a visible shooter (Skeleton Archer, Goblin Archer, Demon…) that shoots at you while your straight shot can't reach it (its arrows arc over a lip or a ledge's corner your bullet would hit) — the paused task waits while it walks to the nearest stand within 10 tiles with a clear straight shot (safe, " +
      "off rims, no digging) and auto-defend shoots from there (reflex {kind: \"line_of_fire\", move: \"to_fire\"}); " +
      "with no such stand it steps out of the shooter's line and says so (sticky recent event \"line of fire: <name> at (x,y) shoots you and no stand within 10 tiles has a straight shot at it …\": dig toward it, attack from another side or leave); " +
      "a task that keeps walking back into its line (3 times in 90 s) is stopped once with that reason, then the reflex leaves that shooter alone for 30 s so a task you start next runs (the count also starts over for every new task and once the shooter is quiet); " +
      "a caster whose shots fly through blocks (Rune Wizard, Dark Caster, Fire Imp) has no cover: it moves away from it instead (reflex unseen_shooter / line_of_fire with through: true, \"leave its range\"); " +
      "falling sand / silt / slush balls, traps and boulders never count as shots; " +
      "these events come on a change, at most every 5 s per shooter; " +
      "an unseen shooter — 2 projectile hits within 5 s (or 4 shots dodged within 10 s) with no shooter in view (a Skeleton Archer in a dark cavern) — stops the running task at once and walks behind the nearest block between you and where the shots come from (within 10 tiles), " +
      "with a sticky recent event \"unseen shooter: … coming from direction (dx,dy) …\" and reflex {kind: \"unseen_shooter\"}: light toward it, go around or leave; " +
      "own arrows are aimed above far targets as much as they were seen to drop; " +
      "while a reflex pauses a task, its progress reads \"paused: auto-defend vs <enemy> (N s) | <progress>\"), emergency_item + emergency_below (your own way out: an item such as \"Recall Potion\" or \"Magic Mirror\" that is used by itself, like use_item, " +
      "when life is below emergency_below × max (default 0.12) after the quick-heal had its chance (so with Potion Sickness or no potions), whatever task runs; " +
      "also earlier when no quick-heal can help and life is within 2 of the biggest hits taken in the last 5 s (the use takes time; " +
      "hits of ~50 a second leave none at 26 life); " +
      "once per emergency (not again until life is out of danger); a use the game didn't make is retried after a quarter second; " +
      "teleports are refused while Horrified or with Queen Bee alive, like use_item; " +
      "a use cancels the running task and plan and leaves a sticky recent event \"emergency item … was used\" and reflex {kind: \"emergency_item\"}; " +
      "\"\" clears it; nothing is set by default: you decide; " +
      "keep_buffs (buff potion names, e.g. [\"Endurance Potion\"]: whatever task runs, a reflex drinks one again the moment its buff is gone, instantly like vanilla's Quick Buff key, so an attack never has to stop for a use_item; " +
      "reflex {kind: \"keep_buff\", item, left} and a recent event each time; the reply lists them with inInventory; [] clears; " +
      "Moon Lord engine: Endurance re-drunk this way won 19 of 20, re-drunk with use_item + a new attack call 31 of 40, not re-drunk 30 of 40), " +
      "it is the last resort — the walk-out reflexes (burn escape, lava escape, attack's retreat) come first and spend nothing, so set the threshold low and mind how many you have, the reply shows inInventory), quick_heal_threshold (quick-heal below this life fraction; " +
      "below it with no heal possible — Potion Sickness, no potion — and a hostile within 6 tiles, auto-defend runs away from the pack while it shoots, over the pack when a wall is close that way: reflex {kind: \"low_life_flee\"}), " +
      "pause_when_idle (singleplayer: pause the game while no task runs so you can think), weapon / ammo (what auto-defend fights with; " +
      "\"auto\" = the best weapon by damage per second after the threat's defense, the default; " +
      "auto never picks an explosive (Grenades, Beenades… hurt the thrower: only a weapon you name may be one), reserved stacks, or a magic weapon without mana for 4 shots (one in use keeps firing while a shot is left, then the next weapon takes over); " +
      "a yoyo counts as melee with ~8 tiles reach, and a hostile out of a melee weapon's reach (a Fire Imp, a Skeleton Archer) gets a ranged weapon; " +
      "idle (no task, wait) with a hostile the weapon can hit that the defence doesn't engage (it can't get at you: across a gap, on a roof), it is shot from where you stand (reflex {kind: \"idle_fire\"}); " +
      "without a chosen ammo auto-defend fires the CHEAPEST ammo of the class first (Wooden before Flaming before Jester's Arrows), so boss ammo isn't burned on zombies; " +
      "a chosen ammo is the only ammo it fires while some is left; " +
      "when it runs out the same weapon fires the cheapest other ammo of the class not in reserve_ammo (weapon_switch event \"auto-defend: Chlorophyte Bullet ran out, firing Musket Ball …\"; " +
      "list boss ammo in reserve_ammo to keep it out), " +
      "with none left it fights with fallback_weapon, else your best melee weapon (\"auto-defend: Wooden Arrow ran out, using Copper Broadsword\"), and goes back to the ammo once you restock; " +
      "below 50 left a recent event \"auto-defend: only N Wooden Arrow left (below 50) …\" and reflex {kind: \"ammo_low\"} warn early, and while it is low or gone get_state has autoDefend {ammo, ammoLeft, ammoLow?, ammoOut?, using, note}; " +
      "a chosen weapon that becomes unusable falls back to fallback_weapon / the best melee weapon / the best other one, with a weapon_switch event, and comes back once usable), fallback_weapon (what auto-defend fights with when its weapon is unusable, " +
      "e.g. its ammo ran out: item name or slot, \"auto\" = the best melee weapon, the default; " +
      "used only while usable), reserve_ammo (ammo and thrown weapons such as Beenades or Grenades auto-defend never fires or throws, e.g. " +
      "[\"Jester's Arrow\", \"Unholy Arrow\"], default []: a weapon with only reserved ammo left counts as out of ammo for auto-defend (it falls back to another weapon); " +
      "if that leaves auto-defend no weapon at all, nothing fights back and no walk shoots in passing (engine: 0 kills and 2-5x the damage on a jungle walk): the reply and get_state autoDefend then carry noWeapon with the reason, so carry cheap ammo that isn't reserved; " +
      "attack fires reserved ammo only when you name it with ammo, or when nothing else of that class is left; " +
      "works for ammo you don't carry yet; [] = reserve nothing), platform_reserve (platforms every walk — move_to and the walks of mine, collect, explore_caves … — keeps for later descents unless no route fits without them; " +
      "default 20, 0 = use all), trash_when_full (junk item names, default [] = never: while a task runs and fewer than 5 main slots are free, the largest listed stack is trashed at once so 5 slots stay free for real loot; " +
      "also, when a valuable item — coins, potions, ores, bars, gems, Life Crystal/Fruit, Mana Crystal, Fallen Star, anything above white rarity such as boss drops, or any drop selling for at least 1 silver and twice the listed stack — can't be picked up because the inventory is full, " +
      "one stack of a listed item, earliest in the list first and smallest stack first, " +
      "never favorited, goes to the trash slot (gone for good) so it fits; " +
      "at most 5 per task (more only for a drop worth twice the stack and at least 1 silver), each with a reflex {kind: \"auto_trash\"} event (repeats of one item within 60 s are one counted recent line, \"trashed Dirt Block 143 times (…) in the last 52 s\", " +
      "and only every 25th sends the event again with times/windowItems); " +
      "e.g. [\"Ebonstone Block\", \"Dirt Block\", \"Stone Block\", \"Mud Block\"]; " +
      "valuable names are refused), auto_pickup ({enabled, radius, max_detour_s, always, never, min_value}; " +
      "default OFF with empty lists: your standing order for drops always worth a short detour, e.g. " +
      "{enabled: true, always: [\"coins\", \"hearts\"]}; " +
      "always/never hold item names (any part, ignoring case) and the categories coins, hearts, stars (mana stars), potions, ores, bars, gems; " +
      "min_value (copper) also fetches anything worth at least that; " +
      "never wins over always, and items you threw away are never fetched. " +
      "While move_to, explore, explore_caves, mine, mine_area, mine_vein, chop_tree, collect or wait runs (never while idle), at a natural pause — standing, not swinging, e.g. " +
      "right after a fight — it pauses the task, walks to a listed visible drop within radius (default 12) that fits, waits for the grab, walks back to the exact tile it left and resumes the task; " +
      "only with a safe route there and back (no digging/building, no lava, drowning or deadly falls) estimated within max_detour_s (default 5; " +
      "a task spends at most 4x that in all); never during a boss fight, with a hostile within 15 tiles, within 3 s of a hit or below half life; " +
      "it never trashes anything (a listed drop that doesn't fit is reported). " +
      "Events reflex {kind: \"auto_pickup\" | \"auto_pickup_skip\" …}, recent events, and the task's reason ends with \"auto-picked up: …\" / \"auto-pickup skipped: <item> at (x,y): <why>\"; " +
      "while it runs the task's progress reads \"paused: auto-pickup (<item>) …\". " +
      "Everything else stays your call: see get_state nearbyDrops and pick_up_items). " +
      "Omitted fields keep their value; returns the current settings." +
      INSTANT_ACTION,
    shape: {
      auto_defend: z.boolean().optional(),
      quick_heal_threshold: z.number().min(0).max(1).optional().describe("Life fraction 0..1, e.g. 0.35"),
      emergency_item: z.string().optional().describe('Item used by itself at very low life, e.g. "Recall Potion" ("" = none)'),
      emergency_below: z.number().gt(0).lt(1).optional().describe("Life fraction below which the emergency item is used, default 0.12"),
      keep_buffs: z.array(z.string()).optional().describe('Buff potions drunk again by a reflex the moment their buff is gone, e.g. ' +
        '["Endurance Potion"] ([] = none)'),
      pause_when_idle: z.boolean().optional(),
      weapon: z
        .union([z.string().min(1), int().min(0).max(57)])
        .optional()
        .describe('Auto-defend weapon: item name or inventory slot 0-57, or "auto"'),
      ammo: z.string().min(1).optional().describe('Auto-defend ammo item name (must fit the weapon; the only ammo it fires while some is left), or "auto"'),
      fallback_weapon: z
        .union([z.string().min(1), int().min(0).max(57)])
        .optional()
        .describe('Weapon auto-defend uses when its own is unusable (e.g. its ammo ran out): item name or slot, or "auto" = best melee (default)'),
      platform_reserve: int().min(0).max(9999).optional().describe("Platforms walks keep for descents, default 20"),
      reserve_ammo: z
        .array(z.string().min(1))
        .optional()
        .describe('Ammo and thrown weapons auto-defend never fires or throws (kept for attack), e.g. ["Jester\'s Arrow", "Beenade"]; [] = none (default)'),
      trash_when_full: z
        .array(z.string().min(1))
        .optional()
        .describe('Junk (or common ores you no longer need, e.g. ' +
          '"Copper Ore"; not bars, potions, gems or Demonite/Crimtane Ore) to trash when a valuable drop does not fit, e.g. ' +
          '["Ebonstone Block", "Dirt Block"]; [] = never (default)'),
      auto_pickup: z
        .object({
          enabled: z.boolean().optional(),
          radius: int().min(1).max(30).optional().describe("Tiles, default 12"),
          max_detour_s: z.number().positive().max(20).optional().describe("Longest detour there and back, default 5 s"),
          always: z.array(z.string().min(1)).optional().describe('Names or categories (coins, hearts, stars, potions, ores, bars, gems), e.g. ' +
            '["coins", "hearts"]; default []'),
          never: z.array(z.string().min(1)).optional().describe("Names or categories never fetched (wins over always)"),
          min_value: int().min(0).nullable().optional().describe("Also fetch anything worth at least this many copper; 0/null = off (default)"),
        })
        .optional()
        .describe("Standing order for drops worth a short detour; default off"),
      on_respawn: z
        .array(planStep())
        .max(20)
        .optional()
        .describe(
          "Commands the mod runs the moment you respawn, in order: a run_plan started by the respawn (same steps, guards and methods; " +
          "a step that starts a task runs until it ends, then the next is sent; " +
          "each step shows as a recent event 'on_respawn: <method> started/done', and the end as 'on_respawn succeeded/failed: …'). " +
          "Your calls are seconds slow: a spawn bed camped by an invasion kills you before the first lands. " +
          "Max 20 steps; dying again restarts it; the user taking control, a new run_plan or a task call other than wait stops it (a wait leaves it running and starts nothing); " +
          "get_plan shows it. [] = none (default). E.g. " +
          "Goblin Army at the bed: [{method:'move_to',params:{x,y,defend:false}}, {method:'set_reflexes',params:{weapon:'Platinum Bow',ammo:\"Jester's Arrow\"}}] (defend:false walks without stopping to fight and still fires in passing; " +
          "do not switch auto_defend off for it). A plan that switched auto_defend off itself and does not run to its end (a failed step, a stop condition, replaced, a death) gets it switched back on by the mod, with a recent event.",
        ),
    },
  },
  {
    name: "wait",
    description:
      "Stand still for N seconds (max 60), with reflexes still active (auto-defend shoots and dodges, quick-heal heals). " +
      "It ends when its time is up even while auto-defend is busy (a turret wait in a bunker). " +
      "report.result is {damageTaken, potionsUsed, life, lifeMax}: if a wait cost life, don't just wait again. " +
      "While the set_reflexes on_respawn plan runs, wait starts nothing and leaves that plan running (use wait_for_task to wait for it). " +
      "While a use_item task runs, wait starts nothing and leaves it running (note says so: wait_for_task first); " +
      "any other running task is cancelled and named in cancelled. " +
      "At night in the wild don't wait in the open (flyers such as Eaters of Souls and Demon Eyes keep coming): build a shelter first (shelter) or go home, then wait until morning (dawn = 4:30 AM)." +
      STARTS_TASK,
    shape: { seconds: z.number().positive().max(60) },
  },

  {
    name: "shelter",
    description:
      'Make a safe spot right where you stand, with real controls, e.g. ' +
      'before waiting out a night away from home. ' +
      'mode "auto" (default) tries box, then hole, then pillbox and uses the first that fits (report.result.fallback says why the earlier ones did not). ' +
      'mode "box" blocks in your 2x3 body (8-9 blocks on flat ground, fewer against a wall; ' +
      'blocks are placed as a chain from what they can attach to, as vanilla requires: on a 1-wide pillar, a narrow ledge over a gap or a lone platform it first lays a footing beside the floor, and on a platform bridge it also seals under the platform and mines the neighbouring platforms to replace them with blocks); ' +
      'mode "hole" digs 4 rows down with your best pickaxe, drops in and puts 2 blocks back as the roof (needs diggable ground: no liquid or gap under the feet); ' +
      'mode "pillbox" builds what it can of a box: roof first, then the side walls, leaving protected cells, cells with nothing to attach to or what too few blocks cannot cover open (listed in report.result.open: enemies can still get in there). ' +
      'Walkers cannot reach you and flyers cannot pass blocks; ' +
      'diggers (Devourers, worms) and some projectiles still can, and arrows/bullets cannot leave the shelter: set_reflexes weapon to a sword while inside (it hits through blocks; ' +
      'in tests this halved the damage Devourers did). ' +
      'Uses item (a plain solid block) or the cheapest one you carry enough of (dirt, stone, mud, ash, clay, ebonstone, wood...); ' +
      'never platforms, sand, ores or gems; never breaks protected tiles and never builds in NPC houses, but empty tiles near the spawn are fine (a box at the spawn for Martian Madness works). ' +
      'Called in the air (a jump, knockback, an auto-defend dodge) it waits up to ~1.5 s for the landing, auto-defend still active, then plans; ' +
      'still airborne then (falling into a pit, on a hook) the task fails saying so. ' +
      'Refused at once (or, after a landing wait, failed) with the reason when impossible: no blocks / too few, no pickaxe for a hole, no floor, nothing for blocks to attach to, lava, an NPC house or protected tiles in the shell; ' +
      'in auto the reason lists every mode. Uninterruptible while building (a few seconds); ' +
      'quick-heal still works. report.result: {mode, block, blocksUsed, dug, shell: {x1,y1,x2,y2}, open?, fallback?, leave (how to get out: mine a wall/roof block, or just move_to, which digs), note}. ' +
      'Then wait (repeatedly) until morning. window (box only): a 1-tile gap mined out of the finished shell to shoot through (report.result.window {x, y, side, depth}); ' +
      'the Underworld arrival uses window "down" at the shaft bottom on the cavern roof (get_playbook underworld-arrival). ' +
      'A left / right / sides window that would face a wall within 6 tiles is refused when a box spot with clear windows lies within 8 tiles (the refusal names it: move_to it and shelter again); ' +
      'with none it builds and says so in the start reply (warning).' +
      STARTS_TASK,
    shape: {
      mode: z
        .enum(["auto", "box", "hole", "pillbox"])
        .optional()
        .describe('"auto" (default): box, else hole, else pillbox; ' +
          '"box": wall yourself in; "hole": dig down 4 and roof over; ' +
          '"pillbox": as much of a box as can be built'),
      item: z.string().min(1).optional().describe("Block to build with, e.g. 'Dirt Block' (default: the cheapest plain block)"),
      window: z
        .enum(["none", "down", "left", "right", "up", "sides"])
        .optional()
        .describe('Box only (auto then builds a box): leave a 1-tile window in the shell, mined out last: "down" = the floor tile under your left column (you stand on the right one), dug up to 3 deep until it opens onto air, e.g. ' +
          'at the bottom of a shaft on the Underworld roof to shoot flyers in the cavern below; ' +
          '"left"/"right" = beside your middle row; ' +
          '"up" = above your head (shoots straight up: enemies standing or idling on the roof, e.g. pirates); ' +
          'a left/right window whose row meets a solid tile within 6 tiles shoots nothing: the reason ends with "WARNING: window right faces a wall at x …" and report.result.warning says it (rebuild with "up" or elsewhere). ' +
          '"sides" = left and right (the invasion bunker: get_playbook invasions). ' +
          'Bullets/arrows go out, Hellbats and bigger flyers cannot get in; ' +
          'vanilla shooters (Pirate Deadeyes, Goblin Archers) treat a 1-tall gap as closed and do not fire in; ' +
          'Demon Sickles and Burning Spheres still pass blocks. ' +
          'Default "none"'),
    },
  },

  // NPCs
  {
    name: "talk_to_npc",
    description:
      "Walk within talk range of a visible town NPC and open its chat. " +
      "Pick the NPC by entity_id or by name (personal name like 'Demetrius' or profession like 'Arms Dealer', case-insensitive; " +
      "the nearest visible match). Talk range is vanilla's (about 5 tiles across and 4 up/down from your centre) and works through walls: the walk goes to the nearest reachable spot within range, e.g. " +
      "outside the NPC's house when its door is shut off. " +
      "Fails with a hint if no such spot is reachable (wait for the NPC to come outside, or build a way/platform). " +
      "When the task succeeds, wait_for_task's report.result is {name, chat, shop?: [{name, price}]} (shop only if the NPC sells things; " +
      "price after happiness discounts, e.g. '1 gold 50 silver'). " +
      "Use buy to purchase. option \"curse\" (Old Man, night only) presses his Curse button: Skeletron spawns right away, so stand on your prepared arena first. " +
      "option \"quest\" (Angler) presses his Quest button as a player does: chat = today's quest text, which names the fish and where it is caught; " +
      "if that fish is in your inventory it is turned in and report.result.rewards lists what you got (bait, fishing gear, potions, crates, coins); " +
      "one quest a day, a new one each morning at 4:30 AM." +
      STARTS_TASK,
    shape: {
      entity_id: int().optional().describe("Town NPC id from get_entities"),
      name: z.string().min(1).optional().describe("Instead of entity_id: the NPC's name or profession, e.g. 'Demetrius' or 'Arms Dealer'"),
      option: z
        .enum(["curse", "quest"])
        .optional()
        .describe(
          'Press a chat button after the chat opens: "curse" = the Old Man\'s Curse button at the Dungeon entrance, which SUMMONS SKELETRON at once (night only; ' +
          'be on your arena, buffed, first); "quest" = the Angler\'s Quest button (shows today\'s fish, turns it in when carried)',
        ),
    },
    check: oneNpc,
  },
  {
    name: "buy",
    description:
      "Buy `count` of an item from a visible town NPC's shop with your own coins: walks within talk range of the NPC (as talk_to_npc: through walls, from the nearest reachable spot), opens its shop, buys through the game's normal shop purchase (price includes happiness and discounts), " +
      "then closes the shop. All of the NPC's shops are searched. " +
      "Stops early if money or inventory space runs out (still succeeds if at least one was bought). " +
      "report.result: {npc, item, bought, requested, spent, stopped}. " +
      "Use talk_to_npc first to see the shop and prices; " +
      "sell sells to an NPC." +
      STARTS_TASK,
    shape: {
      entity_id: int().optional().describe("Town NPC id from get_entities"),
      name: z.string().min(1).optional().describe("Instead of entity_id: the NPC's name or profession, e.g. 'Merchant'"),
      item: z.string().min(1).describe("Item name as the shop lists it (case-insensitive)"),
      count: int().min(1).max(999).optional().describe("How many, default 1"),
    },
    check: oneNpc,
  },
  {
    name: "sell",
    description:
      "Sell an item from your inventory to a visible town NPC that has a shop (any shopkeeper buys anything): walks within talk range (as buy), opens the shop and sells through the game's normal sell (vanilla shift-click): you get 1/5 of the item's value, " +
      "times the NPC's happiness (67% unhappy / homeless / far from home .. " +
      "133% very happy), at least 1 copper; the sold items go into the shop's buy-back slots. " +
      "Refused: coins, favorited items (vanilla never sells them; " +
      "all copies favorited = refused), items worth nothing, items only in ammo slots. " +
      "count defaults to every unfavorited one (stack by stack); " +
      "fewer than asked still succeeds. report.result: {npc, item, sold, requested, gained, gainedCopper, stopped}. " +
      "Worth selling for money (Minishark 35 gold, Nurse heals, pylons, reforges): spare gems (a Ruby fetched ~23 silver in tests), spare bars and ore beyond the next crafts, banners, duplicate or off-class weapons and accessories from chests (a second Band of Regeneration, " +
      "Flare Gun, Mace, Shoe Spikes; Golden Key chest items you won't use), Life Crystals once at 400 max life, Fallen Stars and Gel you don't need. " +
      "Keep keys, the weapons and ammo you fight with, healing/buff potions and boss summon materials. " +
      "get_inventory shows what you carry." +
      STARTS_TASK,
    shape: {
      entity_id: int().optional().describe("Town NPC id from get_entities"),
      name: z.string().min(1).optional().describe("Instead of entity_id: the NPC's name or profession, e.g. 'Merchant'"),
      item: z.string().min(1).describe("Inventory item name (case-insensitive)"),
      count: int().min(1).max(9999).optional().describe("How many, default all unfavorited ones"),
    },
    check: oneNpc,
  },
  {
    name: "nurse_heal",
    description:
      "Walk within talk range of the Nurse, open her chat and press Heal (the game's own button rules): restores all missing life and removes every debuff she can (not Potion Sickness) for coins (inventory, then Piggy Bank / Safe). " +
      "Price (vanilla): 1 copper per missing life + 1 silver per debuff, times the world's progress (only the highest: Eye of Cthulhu 3, Eater of Worlds / Brain 10, Skeletron or Queen Bee 25, Hardmode 60, a mechanical boss 100, Plantera 150, Golem 200), " +
      "x2 in Expert/Master, times her happiness (0.75 happy .. " +
      "1.5 unhappy; she loves the Arms Dealer as a neighbour). " +
      "E.g. 100 life after Skeletron, Classic: ~25 silver. " +
      "She heals during boss fights too (no surcharge): fight near her house and run in between waves. " +
      "Fails without paying: nothing to heal, price above max_cost, or too poor (reason has the price). " +
      "Omit entity_id/name for the nearest visible Nurse. " +
      "report.result: {npc, lifeBefore, lifeAfter, lifeMax, healed, debuffsRemoved, cost, costCopper, tier, expert, happiness}." +
      STARTS_TASK,
    shape: {
      entity_id: int().optional().describe("The Nurse's id from get_entities"),
      name: z.string().min(1).optional().describe("Instead of entity_id: her name or 'Nurse'"),
      max_cost: int().min(0).optional().describe("Refuse if the heal costs more than this many copper (100 copper = 1 silver, 10000 = 1 gold)"),
    },
    check: (a) => (a.entity_id !== undefined && a.name !== undefined ? "give at most one of entity_id or name" : undefined),
  },
  {
    name: "reforge",
    description:
      "Reforge an item at the Goblin Tinkerer with real clicks: walks within talk range (as talk_to_npc), opens his chat, presses Reforge, puts the item in the reforge slot, clicks the reforge button and puts the item back where it was (its inventory slot or accessory slot). " +
      "Without until: one reforge. " +
      "With until (needs max_cost_gold): reforges again until the prefix is one of them, the budget is spent or the money runs out. " +
      "An item that already has one of them is not rolled (stopped \"already <prefix>\", spent 0). " +
      "A name matching an equipped accessory reforges that one, a pack copy only when none is worn. " +
      "Price (vanilla): a third of the item's value, -20% with a Discount Card, times his happiness. " +
      "Good prefixes: accessories Warding (+4 defense), Menacing (+4% damage), Lucky (+4% crit), Quick (+4% speed); " +
      "ranged Unreal, magic Mythical, melee Legendary (Godly for those that can't), summon Ruthless. " +
      "Omit entity_id/name for the nearest visible Goblin Tinkerer. " +
      "report.result: {npc, item, prefix, rolls: [{prefix, cost}], spent, stopped}." +
      STARTS_TASK,
    shape: {
      item: z.string().min(1).describe("Item name in the inventory or an accessory slot (case-insensitive), or an inventory slot number"),
      until: z.array(z.string().min(1)).max(20).optional().describe("Stop at the first of these prefixes, e.g. [\"Warding\", \"Menacing\"]"),
      max_cost_gold: z.number().positive().max(10000).optional().describe("Most gold to spend in all (required with until)"),
      entity_id: int().optional().describe("The Goblin Tinkerer's id from get_entities"),
      name: z.string().min(1).optional().describe("Instead of entity_id: his name or 'Goblin Tinkerer'"),
    },
    check: (a) =>
      a.entity_id !== undefined && a.name !== undefined
        ? "give at most one of entity_id or name"
        : a.until !== undefined && a.max_cost_gold === undefined
          ? "give max_cost_gold with until"
          : undefined,
  },

  // Chests, beds
  {
    name: "open_chest",
    description:
      "Walk within reach of a chest (or dresser, piggy bank, safe, defender's forge, void vault, modded container) and open it like a right-click. " +
      "Give any tile of it as x,y, or omit both for the nearest visible one you can open. " +
      "A chest seen before but not in view now is walked into sight first, and one with nowhere to stand right at it is opened from any spot within interaction reach (5 across, 4 up/down) or by digging a stand, as loot_chest. " +
      "When the task succeeds, wait_for_task's report.result is {x, y, name, items: [{slot, name, stack}]} — contents are only visible once opened. " +
      "The chest stays open (get_state shows openChest) for chest_deposit / chest_withdraw until close_chest, another task starts, you walk out of reach (vanilla closes it; " +
      "chest_deposit / chest_withdraw open it again once you are back in reach) or control goes back to the user. " +
      "Fails on locked chests without their key in the inventory ('locked'; " +
      "with the key — Golden Key for a Locked Gold Chest, used up like vanilla; " +
      "Shadow Key kept — it unlocks and opens), trapped Dead Man's Chests ('rigged') and chests another player has open ('in_use')." +
      COORDS +
      STARTS_TASK,
    shape: { x: tileX().optional(), y: tileY().optional() },
    check: (a) => ((a.x === undefined) === (a.y === undefined) ? undefined : "give both x and y, or neither"),
  },
  {
    name: "chest_deposit",
    description:
      "Put items into the open chest. Exactly one of: item (+ optional count, default the whole amount; " +
      "like shift-clicking stacks into the chest, fills partial stacks first; " +
      "favorited items are never moved), items (a list of names or {name, count}: several items in one call; " +
      "missing?: [why] lists the ones you don't have, error only when none moved), all: true (vanilla 'Deposit All': main inventory and coins, never the hotbar or favorites), quick_stack: true (vanilla 'Quick Stack': only items the chest already holds). " +
      "Returns {moved: [{name, count}], chest: {x, y, name} (x,y = the chest's origin, its top-left tile: any of its tiles names the same chest), freeSlots, notMoved?: [{name, count}] (what didn't fit once the chest is full), note?, items: [{slot, " +
      "name, stack}]}; " +
      "what doesn't fit stays in the inventory (error chest_full if nothing fit: no empty slot and no stack of it with room; " +
      "it says how many slots are free)." +
      INSTANT_ACTION,
    shape: {
      item: z.string().min(1).optional().describe("Item name (case-insensitive)"),
      items: z.array(ITEM_ENTRY).min(1).optional().describe("Several items: a name (all of it) or {name, count}"),
      count: int().min(1).optional().describe("How many, default all of them (only with item)"),
      all: z.boolean().optional().describe("Deposit All"),
      quick_stack: z.boolean().optional().describe("Quick Stack onto matching stacks"),
    },
    check: (a) => {
      const modes = [a.item !== undefined, a.items !== undefined, a.all === true, a.quick_stack === true].filter(Boolean).length;
      if (modes !== 1) return "give exactly one of item, items, all: true or quick_stack: true";
      if (a.count !== undefined && a.item === undefined) return "count only goes with item";
      return undefined;
    },
  },
  {
    name: "chest_withdraw",
    description:
      "Take items out of the open chest into the inventory. " +
      "Exactly one of: item (+ optional count, default all of it), items (a list of names, all of each, or {name, count}) or all: true (vanilla 'Loot All'). " +
      "Items go in the way vanilla picks things up (stacking onto existing stacks first); " +
      "whatever doesn't fit stays in the chest — nothing is ever dropped or deleted (error inventory_full if nothing fit). " +
      "Returns {moved: [{name, count}], chest, items, missing?: [why]} like chest_deposit (missing: listed items the chest lacks; " +
      "error only when none of them moved)." +
      INSTANT_ACTION,
    shape: {
      item: z.string().min(1).optional().describe("Item name (case-insensitive)"),
      items: z.array(ITEM_ENTRY).min(1).optional().describe("Several items: a name (all of it) or {name, count}"),
      count: int().min(1).optional().describe("How many, default all of them (only with item)"),
      all: z.boolean().optional().describe("Loot All"),
    },
    check: (a) => {
      if ([a.item !== undefined, a.items !== undefined, a.all === true].filter(Boolean).length !== 1)
        return "give exactly one of item, items or all: true";
      if (a.count !== undefined && a.item === undefined) return "count only goes with item";
      return undefined;
    },
  },
  {
    name: "close_chest",
    description: "Close the open chest (and the inventory, if opening the chest opened it). " +
      "Returns {closed, chest}; closed is false if none was open." + INSTANT_ACTION,
  },
  {
    name: "use_bed",
    description:
      "Walk to a bed and set your spawn point there, like right-clicking the bed's foot (vanilla rules: the bed must be in valid housing and not obstructed). " +
      "Give any tile of the bed as x,y, or omit both for the nearest visible bed. " +
      "When the task succeeds, report.result is {spawnX, spawnY, message}; " +
      "on failure the reason is vanilla's (e.g. " +
      "obstructed, room too small, not valid housing). " +
      "sleep: true instead lies down in it (the head half; " +
      "no housing needed) to fast-forward time: after ~2 s falling asleep the world runs 5x (an in-game hour in ~12 s; " +
      "dusk to dawn ~110 s), then you get up at `until` (dawn, dusk, noon, midnight or a clock time like '19:30' / '7:30 PM') or after `seconds` (game seconds asleep, max 300; " +
      "one call sleeps at most 300 s). When `until` is now or passed less than 3 in-game hours ago (woken early and called again, a run_plan retry after dawn), it does not sleep a whole cycle to the next one: the task succeeds at once with \"already past dawn (53 in-game minutes ago, " +
      "it is 5:23 AM)\" (targetReached true, sleptSeconds 0); " +
      "next: true sleeps to the next one on purpose. " +
      "Refused when time can't speed up: a boss alive, an invasion, Blood Moon, Solar Eclipse, Pumpkin/Frost Moon, lunar events, or an enemy within 25 tiles. " +
      "Wakes early (task fails with the reason, result still filled) when hit, when a visible hostile comes within 25 tiles, or when such an event starts. " +
      "report.result {sleptSeconds, worldMinutes, clockStart, clockEnd, wokeBecause, targetReached, life, lifeMax}. " +
      "Use it to wait for night (the Eye, mechanical bosses, star nights) or dawn, and for herbs to grow; " +
      "build the bed in a closed house so nothing walks up." +
      COORDS +
      STARTS_TASK,
    shape: {
      x: tileX().optional(),
      y: tileY().optional(),
      sleep: z.boolean().optional().describe("Lie down and sleep (fast-forward time) instead of setting the spawn point"),
      until: z.string().min(1).optional().describe("With sleep: get up at 'dawn', 'dusk', 'noon', 'midnight' or a clock time 'H:MM' (24 h, or with AM/PM)"),
      seconds: z.number().positive().max(300).optional().describe("With sleep: get up after this many game seconds asleep (max 300)"),
      next: z.boolean().optional().describe("With until: sleep to the NEXT occurrence even when that time passed less than 3 in-game hours ago (default false: such a call succeeds at once, 'already past dawn')"),
    },
    check: (a) => {
      if ((a.x === undefined) !== (a.y === undefined)) return "give both x and y, or neither";
      if (a.sleep !== true && (a.until !== undefined || a.seconds !== undefined || a.next !== undefined)) return "until / seconds / next only go with sleep: true";
      if (a.next !== undefined && a.until === undefined) return "next only goes with until";
      if (a.sleep === true && a.until === undefined && a.seconds === undefined) return "sleep: true needs until or seconds";
      return undefined;
    },
  },

  // Caves: loot and exploration
  {
    name: "collect",
    description:
      "Break one piece of natural cave loot with your best pickaxe and pick up what drops: a Pot (one hit; " +
      "coins, potions, torches…), a Life Crystal (+20 max life when used: use_item 'Life Crystal'), Life Fruit, or the sword in stone of an Enchanted Sword shrine. " +
      "Give any tile of it (find category=valuable). " +
      "Walks within reach like mine. Refused for chests (use loot_chest), Shadow Orbs / Crimson Hearts (world effects; " +
      "only with allow_orb), a Bee Larva (one hit summons Queen Bee right there; " +
      "only with allow_boss_summon), Plantera's Bulb (breaking it summons Plantera nearby; " +
      "only with allow_boss_summon), Demon / Crimson Altars (only in Hardmode with allow_altar and a hammer of power 80+, the Pwnhammer: each smash adds one tier of hardmode ore to the world in turn — Cobalt/Palladium, then Mythril/Orichalcum, then Adamantite/Titanium, " +
      "then again with less — and may spawn Wraiths; " +
      "report.reason and report.result.blessing name the ore), and orbs/altars or anything holding up furniture inside an NPC house or near spawn (pots, crystals, fruit and the sword in stone are fine there too: breaking one never harms a house; " +
      "a refusal names the rule, e.g. \"is part of the Arms Dealer's house (home tile (x,y), columns …)\"). " +
      "The Lihzahrd Altar (Jungle Temple) is not broken but used: with allow_boss_summon it walks within reach and uses one Lihzahrd Power Cell from the inventory on it (Hardmode, after Plantera, no Golem alive; " +
      "refused with the reason otherwise): Golem appears over the altar; " +
      "report.result {summoned, altarX, altarY, powerCellsLeft}. " +
      "Walks there lighting dark tunnels like move_to (torches). " +
      "When the task succeeds, report.result is {broke, x, y, pickedUp: [{name, count}], torchesPlaced}. " +
      FULL_INVENTORY +
      COORDS +
      STARTS_TASK,
    shape: {
      x: tileX(),
      y: tileY(),
      allow_orb: z.boolean().optional().describe("Break a Shadow Orb / Crimson Heart with your best hammer (first one drops a Musket + 100 Musket Balls; " +
        "meteorite/goblin effects follow)"),
      allow_boss_summon: z.boolean().optional().describe("Also allow breaking the 3rd orb, which summons the Eater of Worlds / Brain of Cthulhu, a Bee Larva, which summons Queen Bee at once, or Plantera's Bulb, which summons Plantera; " +
        "on the Lihzahrd Altar it uses a Lihzahrd Power Cell (summons Golem)"),
      allow_altar: z.boolean().optional().describe("Smash a Demon / Crimson Altar with your best hammer (Hardmode and hammer power 80+ only, e.g. " +
        "the Pwnhammer; refused otherwise, since a weaker hit hurts you): adds hardmode ore to the world, may spawn Wraiths"),
      torches: z.boolean().optional().describe("Light the walk: place torches from the inventory in the dark (underground or in a dug tunnel, about every 10 tiles), default true"),
    },
  },
  {
    name: "blast",
    description:
      "Blow up the block at x,y with a thrown explosive from your inventory — the only way the AI uses explosives (use_item, attack and auto-defend never do). " +
      "Use it for rock your pickaxe can't break: the Ebonstone / Crimstone around a Shadow Orb / Crimson Heart (pick power 65), or other hard rock. " +
      "Default explosive: the smallest blast that works, sticky first (Sticky Bomb, Bomb, Sticky Dynamite, Dynamite; " +
      "Bomb/Sticky Bomb: radius 4 tiles, 3 s fuse; " +
      "Dynamite: radius 7, 5 s; bouncy variants aren't supported). " +
      "Before throwing it checks the real tiles within the blast radius + 2 tiles of both the target and the predicted landing spot and refuses (protected_tile) if anything there is furniture, a chest, door, bed or crafting station, inside an NPC house or the spawn area, " +
      "a Life Crystal / Life Fruit / sword in stone (collect it first), or a Shadow Orb / Crimson Heart without allow_orb (and the 3rd orb without allow_boss_summon, like collect). " +
      "Altars and other explosion-proof blocks are fine; " +
      "pots are fine too: the blast breaks them (listed in expectedDestroyed as 'Pot') and their loot is picked up with the other drops. " +
      "Explosives hurt you: it walks to a spot outside the damage area + a margin with a predicted throw (real throw speed and gravity, only through tiles you can see) that explodes at the target, throws with real controls, stays clear (backs off if it rolls close) until it explodes, " +
      "retries once if the target survived, then picks up the drops. " +
      "Auto-defend can't interrupt from the throw to the explosion. " +
      "A buried target (e.g. an orb deep in rock) is refused with the closest reachable spot: blast the exposed rock nearest to you first (a block next to open space you can see) and work inward, a layer per blast. " +
      "Also refused when no safe spot to stand exists (a cramped cave: Dynamite needs ~10 tiles of room). " +
      "Throwing spots the pathfinder proves unreachable are skipped; " +
      "a spot whose walk fails is remembered for 5 minutes (it and its neighbours are not picked again) and the next best spot is tried. " +
      "Reply: {item, stand, predictedExplosion, radius, fuseSeconds, expectedDestroyed: {count, byName, tiles, unseen, wallsInRadius, orbs}} — blocks and background walls in the radius are lost. " +
      "When the task succeeds, report.result is {item, x, y, target, targetDestroyed, blasts, destroyed, destroyedByName, pickedUp: [{name, count}]}. " +
      FULL_INVENTORY +
      COORDS +
      STARTS_TASK,
    shape: {
      x: tileX(),
      y: tileY(),
      item: z.string().min(1).optional().describe("Explosive to throw (e.g. 'Sticky Bomb', 'Bomb', 'Dynamite'); " +
        "default: the smallest that can be thrown safely"),
      allow_orb: z.boolean().optional().describe("Allow a Shadow Orb / Crimson Heart in the blast (breaking it on purpose: the first drops a Musket)"),
      allow_boss_summon: z.boolean().optional().describe("Also allow breaking the 3rd orb, which summons the Eater of Worlds / Brain of Cthulhu"),
    },
  },
  {
    name: "loot_chest",
    description:
      "open_chest + chest_withdraw all + close_chest in one: walks to the chest, opens it like a right-click, presses vanilla 'Loot All' and closes it. " +
      "Give any tile of it, or omit both for the nearest visible chest you can open. " +
      "Whatever doesn't fit stays in the chest (nothing is dropped). " +
      "A tile you have seen before this session (on a get_map, from find / inspect / explore_caves) but that is not in view now needs no move_to first: it walks within sight of it, then checks it and acts as usual (the reply has a note; " +
      "a check that fails then fails the task with its reason). " +
      "A tile you have never seen is still refused with not_visible. " +
      "A chest with nowhere to stand right at it (walled into rock, a pocket too low for the body) is opened from any spot within vanilla's interaction reach (5 tiles across, 4 up/down, walls don't matter), and if there is none the walk digs itself a place at the chest; " +
      "if that can't be done either the reason says \"no place to stand within reach ...\" instead of goal_not_standable. " +
      "Taking an Encumbering Stone is flagged in the reason (it blocks every item pickup while carried). " +
      "Locked chests open when their key is in the inventory (dungeon 'Locked Gold Chest' + Golden Key, used up as in vanilla; " +
      "Shadow Key kept), else they are refused; " +
      "trapped Dead Man's Chests and chests in use are refused. " +
      "When the task succeeds, report.result is {x, y, name, looted: [{name, count}], left: [{slot, name, stack}]}. " +
      "Use open_chest instead to see the contents and take only some items." +
      COORDS +
      STARTS_TASK,
    shape: { x: tileX().optional(), y: tileY().optional() },
    check: (a) => ((a.x === undefined) === (a.y === undefined) ? undefined : "give both x and y, or neither"),
  },
  {
    name: "explore_caves",
    description:
      "Explore caves systematically through their open space, revealing the map, to find Life Crystals and other cave loot. " +
      "Started in the surface layer it first goes underground (walks down, or digs a 2-wide shaft like explore down: liquid under you → a dry column within 20 tiles; " +
      "a failed shaft is not dug again by the next call; " +
      "when no column works from the start, e.g. " +
      "a pocket over a lake, it digs a leg sideways (30 tiles, the steered side first, else left, then the other way past the start) and tries the way down again from there, with a recent event \"explore_caves: couldn't get underground at … trying again …\"). " +
      "Then it repeatedly walks to a known ledge next to the nearest reachable edge between known open space and unknown tiles (digging only through walls up to 3 tiles thick to reach the next cave), lights the dark opening with a torch from your inventory (also underground whenever it's dark and no torch is within ~10 tiles), " +
      "looks, and moves on. A dark cave whose floor isn't known yet is lit from its edge first. " +
      "Its walks shoot in passing like move_to's passing_fire (auto-defend's weapon and target, without stopping), also at enemies across a gap that auto-defend leaves alone. " +
      "When the cave pocket is exhausted it tunnels toward the nearest large unrevealed region (down preferred, else left/right): a 2-wide shaft or 3-tall tunnel of at most 40 tiles per tunnel (max 10 per area; " +
      "an attempt that dug nothing — its start unreachable — doesn't count and another start is tried) through rock your pickaxe can break, never toward known lava, through water/honey, protected or too-hard tiles, never into an unsafe drop, torches in the dark; " +
      "as soon as it breaks into open space it explores again (radius then counts from there). " +
      "When the whole neighbourhood is exhausted (no opening, no short tunnel, or 6 walks in a row failed) it relocates: travels to the nearest large unexplored region on the map ('?' country, up to ~250 tiles left/right at the current depth or down), " +
      "walking through known caves and tunnelling through rock with the same safety rules and torches, then explores there (max 4 relocations per call). " +
      "Failed walks and tunnel starts are remembered across calls (per world, ~20 min), so the next call doesn't retry them. " +
      "Avoids lava (never walks through it, skips openings within 3 tiles of it) and unsafe drops. " +
      "Stops (succeeded) when something in stop_on that wasn't visible at the start comes into view — report.reason says what and where (a Life Crystal: 'found a Life Crystal at (x,y): collect it for +20 max life'), report.result.stoppedAt has it; " +
      "each thing stops only one call (later calls just list it in found, for ~20 min), and rigged Dead Man's Chests and chests you opened before that are empty now never stop it — or when max_seconds is up or no reachable opening, no safe tunnel and no relocation is left (the reason says why each direction was refused); " +
      "fails when walks keep failing and neither a tunnel nor a relocation is possible, or if it can't get underground. " +
      "Kinds: life_crystal, life_fruit, pot, chest, enchanted_sword, altar (Demon / Crimson Altars and the Lihzahrd Altar), orb, ore, fallen_star, larva (Bee Larva in a Bee Hive), plantera_bulb (Plantera's Bulb, Underground Jungle, after the three mechanical bosses) (default stop_on: life_crystal, " +
      "chest, enchanted_sword, life_fruit; [] = only time/radius). " +
      "ore stops on every ore; \"ore:Cobalt,Palladium\" (ore names) or \"ore:hardmode\" (Cobalt, Palladium, Mythril, Orichalcum, Adamantite, Titanium, Chlorophyte) stops only on those, and found then lists only those ores. " +
      "collect_pots: true breaks visible pots within 12 tiles on the way. " +
      "Result: {revealedTiles (approximate), found: [{kind, name, x, y}] (everything newly seen, max 30), torchesPlaced, potsBroken, legs, descended (tiles dug getting underground), tunnels (that dug or moved), tunnelled (tiles dug in tunnels and relocations), " +
      "failedTunnels (attempts that couldn't start), relocations, relocated (tiles travelled relocating), lifeCrystals: [{kind, name, x, y}] (every Life Crystal seen, also ones in view at the start), stoppedBecause, stoppedAt?, platformsUsed, blocksUsed, " +
      "platformsLeft, maxPlatforms, built: {bridgePlatforms, climbPlatforms, descentPlatforms, bridgeBlocks, climbBlocks, descentBlocks} (what its walks placed, by use), deferred (openings put off because their walk needed building or a dive), hazards? " +
      "(visible traps), damageTaken, avoided?, platformNote? " +
      "(the budget ran out), steer? (only with direction/bounds: {direction, bias, bounds, legsToward, legsAway (walks that ended ≥2 tiles farther that way / back), tunnelsToward (tunnels and relocations dug that way), progress (tiles from the start along the direction; " +
      "negative = went the other way)})}. " +
      "Steering: direction ('left'|'right'|'up'|'down') weights every choice toward that side — openings behind you cost more (bias x 4 per tile) and ahead a little less, openings more than (1 − bias) x radius (at least 10) tiles behind the farthest point reached are skipped, " +
      "tunnels and relocations that way are preferred and the opposite way is penalized (refused at bias 1, or when it would end that far back); " +
      "bias 0..1, default 0.7 (0 = as without direction). " +
      "Without direction it prefers down, nearest first. " +
      "Bounds x_min/x_max/y_min/y_max (inclusive tiles, any subset): openings, stands, tunnels and relocations outside them are skipped (tunnels are cut short at the edge; " +
      "unknown country outside doesn't count), and it stops (\"nothing left to explore … inside the bounds\") when nothing is left inside; " +
      "you must start inside them (else bad_params: move_to first); " +
      "the walk between two spots inside may still cut a corner outside, and a fall into a cave can drop below y_max. " +
      "The mod can't tell biomes of unseen tiles: to reach e.g. " +
      "the Jungle, give its side as direction (and bounds to keep out of where you don't want to go). " +
      "Safety: visible traps are listed in result.hazards [{kind: pressure_plate|explosives|trap|boulder|land_mine, name, x, y}] (only what you could see: wire is never looked at; " +
      "a Dangersense Potion shows more); it never steps on a pressure plate or Land Mine, and its stands and openings keep 12 tiles away from visible Explosives (their blast; " +
      "any plate wired to them sets them off, also under an enemy) — walks may still pass closer. " +
      "avoid: biomes to keep out of (underground_desert, desert, jungle, corruption, crimson, hallow, snow, dungeon, glowing_mushroom, hive, underworld, meteorite, shimmer): on entering one it drops the walk, keeps 30 tiles away from that spot and goes elsewhere (result.avoided lists where); " +
      "for desert/underground_desert (Hardened Sand, Sandstone), jungle (Mud, Jungle Grass), snow, corruption, crimson, hallow, dungeon and glowing_mushroom it also works out from the blocks you have seen where the biome lies, and no stand, opening, " +
      "tunnel or relocation lies in or heads into it and no walk passes through it (a walk that starts inside leads out). " +
      "Lava: a fall of more than 4 rows through or onto unseen tiles is never planned (it could end in an unseen lava lake); " +
      "once the player touches lava, that lava and the openings near it are off limits for the rest of the call (result.hazards lists it as kind lava). " +
      "started inside one, it leads out: within 30 tiles of the start (and of each spot inside it on the way out) only openings leading out count (none deeper, none back toward where it started), and walks may cross the biome. " +
      "max_damage: fails with 'took N damage during this call …' once the life lost in this call reaches it (default 40% of max life; " +
      "0 = no limit) instead of wandering on — heal, leave or steer away, then call again. " +
      "Full inventory: set_reflexes trash_when_full keeps 5 slots free as in every task (listed junk goes first); " +
      "ignore_junk (default true) leaves the common dug blocks (Dirt/Mud/Sand/Silt/Stone/Sandstone… and Cobweb) that don't fit lying without an event or note; " +
      "a valuable drop (ore, gem, potion, coins, anything above white rarity) that still doesn't fit FAILS it with 'paused at (x,y): inventory full: <item> at (x,y) not picked up … cheapest stacks: …' — free a slot (drop_item {trash: true} or trash_when_full), " +
      "pick_up_items it, call again; it never trashes anything beyond your trash_when_full list. " +
      "Platforms: its walks bridge and climb with cheap blocks (dirt, stone … dug on the way) before platforms, keep platforms for descents, try openings that need no building and no dive (over 3 steps with the head under water) first, and place at most max_platforms platforms per call (then blocks only). " +
      "Then: collect for life crystals/pots, loot_chest for chests, mine_vein for ore." +
      STARTS_TASK,
    shape: {
      radius: int().min(10).max(200).optional().describe("Max distance in tiles from the start (after a tunnel: from where it broke through), default 80"),
      max_seconds: int().min(5).max(600).optional().describe("Time limit, default 120"),
      stop_on: z
        .array(z.union([
          z.enum(["life_crystal", "life_fruit", "pot", "chest", "enchanted_sword", "altar", "orb", "ore", "fallen_star", "larva", "plantera_bulb"]),
          z.string().regex(/^ore:.+/i),
        ]))
        .optional()
        .describe("Stop when one of these comes into view; default life_crystal, chest, enchanted_sword, life_fruit; " +
          "\"ore:Cobalt,Mythril\" or \"ore:hardmode\" = only those ores"),
      collect_pots: z.boolean().optional().describe("Break pots seen on the way (within 12 tiles), default false"),
      torches: z.boolean().optional().describe("Place torches in the dark, default true; " +
        "false only stops the routine lighting: a tile its tunnels must dig that is too dark to see still gets a torch when you have one"),
      max_platforms: int().min(0).max(9999).optional().describe("Most platforms this call may place (bridges, climbs, descents; then blocks only), default 30"),
      ignore_junk: z.boolean().optional().describe("Full inventory: leave dug Dirt/Mud/Sand/Silt/Stone/Cobweb… lying without a note; default true"),
      avoid: z
        .array(z.enum(["underground_desert", "desert", "jungle", "corruption", "crimson", "hallow", "snow", "dungeon", "glowing_mushroom", "hive", "underworld", "meteorite", "shimmer"]))
        .optional()
        .describe("Biomes to keep out of (see Safety); default none"),
      max_damage: int().min(0).max(100000).optional().describe("Stop (failed) once this much life was lost during the call; " +
        "default 40% of max life, 0 = no limit"),
      direction: z.enum(["left", "right", "up", "down"]).optional().describe("Steer the exploration toward this side (see Steering); default none"),
      bias: z.number().min(0).max(1).optional().describe("How strongly direction steers, 0..1, default 0.7; needs direction"),
      x_min: tileX().optional().describe("Bound: explore only at x >= this"),
      x_max: tileX().optional().describe("Bound: explore only at x <= this"),
      y_min: tileY().optional().describe("Bound: explore only at y >= this (y grows downward)"),
      y_max: tileY().optional().describe("Bound: explore only at y <= this"),
      ignore: z
        .array(z.object({ x: tileX(), y: tileY() }))
        .max(50)
        .optional()
        .describe("Valuables (within 2 tiles of these) that never stop the call, e.g. " +
          "a known Life Crystal you can't safely reach (under deep water); " +
          "still listed in found"),
    },
  },
  // Bosses
  {
    name: "get_boss_info",
    description:
      "Short static facts for preparing a boss fight (Classic mode, 1.4.4), currently Eye of Cthulhu, King Slime, Skeletron, Queen Bee, Wall of Flesh, The Destroyer, The Twins, Skeletron Prime, Plantera, Golem, Lunatic Cultist, the Celestial Pillars (lunar events) and Moon Lord: {bosses: [{key, " +
      "name, defeated (this world), summon, recipe, summonWhen, naturalSpawn, leaves, stats, tips}], isNight}. " +
      "Omit boss for all. Use before summoning: craft the summon item (craft with_intermediates), build an arena (build_platforms), then attack target \"boss\".",
    shape: {
      boss: z.string().min(1).optional().describe('"Eye of Cthulhu", "eoc", "King Slime", "Skeletron", "Queen Bee", ...; omit for all'),
    },
    readOnly: true,
  },
];

/** The params each tool sends to the mod: its schema keys without the MCP-side verbose / wake / wait_s. The mod refuses
 * any other key (npm run docs writes this table into mod/Core/Bridge/CommandParams.Tools.g.cs). */
export function modParams(): Record<string, string[]> {
  return Object.fromEntries(
    TOOLS.map((d) => [d.name, Object.keys(d.shape ?? {}).filter((k) => k !== "verbose" && !(d.waits && (k === "wake" || k === "wait_s")))]),
  );
}

function stripUndefined(args: Record<string, unknown>): Record<string, unknown> {
  return Object.fromEntries(Object.entries(args).filter(([, v]) => v !== undefined));
}

function withEvents(value: unknown, events: ModEvent[]): unknown {
  if (events.length === 0) return value;
  if (value !== null && typeof value === "object" && !Array.isArray(value)) return { ...value, events };
  return { result: value, events };
}

function ok(conn: ModClient, value: unknown): CallToolResult {
  return { content: [{ type: "text", text: JSON.stringify(withEvents(value, conn.drainEvents())) }] };
}

function fail(conn: ModClient, code: string, message: string): CallToolResult {
  let text = `${code}: ${message}`;
  if (code === "user_has_control") text += `\n${TOGGLE_HINT}`;
  const events = conn.drainEvents();
  if (events.length) text += `\nevents: ${JSON.stringify(events)}`;
  return { isError: true, content: [{ type: "text", text }] };
}

function failFrom(conn: ModClient, err: unknown): CallToolResult {
  if (err instanceof ModError) return fail(conn, err.code, err.message);
  return fail(conn, "internal", err instanceof Error ? err.message : String(err));
}

interface TaskReport {
  status?: unknown;
  [key: string]: unknown;
}

/** The mod may serialize the status enum as a string or as its ordinal. */
function normalizeReport(report: unknown): TaskReport | null {
  if (!report || typeof report !== "object") return null;
  const r = { ...(report as TaskReport) };
  if (typeof r.status === "number") r.status = TASK_STATUSES[r.status] ?? r.status;
  else if (typeof r.status === "string") r.status = r.status.toLowerCase();
  return r;
}

const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));

interface WakeReply {
  early?: boolean;
  why?: string | null;
  marks?: unknown;
}

/** The plan version in a running plan's report (report.result is the plan view). */
function planVersion(report: TaskReport): number | undefined {
  const v = (report.result as { version?: unknown } | undefined)?.version;
  return typeof v === "number" ? v : undefined;
}

async function waitForTask(conn: ModClient, timeoutS: number, wake = "task_done"): Promise<unknown> {
  const deadline = Date.now() + timeoutS * 1000;
  const early = wake !== "task_done" && wake !== "plan_paused";
  let since: unknown;
  for (;;) {
    const params = early ? (since !== undefined ? { wake, since } : { wake }) : {};
    const res = (await conn.call("get_task", params)) as
      | { current?: unknown; lastFinished?: unknown; instantActionSince?: string | null; wake?: WakeReply | null }
      | null;
    const current = normalizeReport(res?.current);
    if (current && current.status === "running") {
      // The first poll's marks are where the plan stood when the wait began (the mod compares with them).
      if (early && since === undefined && res?.wake?.marks) since = res.wake.marks;
      if (res?.wake?.early) {
        const v = planVersion(current);
        return {
          timed_out: false,
          woke: res.wake.why ?? wake,
          plan_running: true,
          report: current,
          next:
            `still running: edit_plan {if_version: ${v ?? "<version>"}, append: [...], wake: "${wake}"} before it runs dry`,
        };
      }
      const remaining = deadline - Date.now();
      if (remaining <= 0) return { timed_out: true, report: current };
      await sleep(Math.min(POLL_MS, remaining));
      continue;
    }
    const report = current ?? normalizeReport(res?.lastFinished);
    // The last action was instant (sell, craft, equip...): it started no task, its own reply was its result. The
    // report still lying there belongs to an EARLIER task; never hand it out as this call's outcome.
    if (!current && res?.instantActionSince) {
      return {
        timed_out: false,
        report: null,
        note:
          `no task running: your last action (${res.instantActionSince}) was instant, its reply was its result` +
          (report ? `; the last finished task was ${report.name} (${report.status}), before that action (see last_finished)` : ""),
        last_finished: report,
      };
    }
    return report ? { timed_out: false, report } : { timed_out: false, report: null, note: "no task has run" };
  }
}

export function registerTools(server: McpServer, conn: ModClient): void {
  const plans = new PlanMemory(); // what this session has seen of each plan (compact plan views)
  for (const def of TOOLS) {
    server.registerTool(
      def.name,
      {
        description: def.description + (def.compact ? COMPACT_DOC : ""),
        // strict: an unknown or misspelled key is refused instead of dropped silently (the reply would show the old value).
        inputSchema: z.object(def.shape ?? {}).strict(),
        annotations: def.readOnly ? { readOnlyHint: true } : { readOnlyHint: false, destructiveHint: false },
      },
      async (args: Record<string, unknown>) => {
        const all = stripUndefined(args ?? {});
        const problem = def.check?.(all);
        if (problem) return fail(conn, "bad_params", problem);
        const { verbose, ...params } = def.compact ? (all as { verbose?: boolean } & Record<string, unknown>) : { verbose: true, ...all };
        const shape = (v: unknown) => compactPlans(v, plans, verbose === true);
        try {
          if (!def.waits || (params.wake === undefined && params.wait_s === undefined)) return ok(conn, shape(await conn.call(def.name, params)));
          // run_plan / edit_plan with wake / wait_s: the call, then a wait_for_task in the same tool call.
          const { wake: w, wait_s, ...rest } = params as { wake?: string; wait_s?: number } & Record<string, unknown>;
          const reply = await conn.call(def.name, rest);
          const wait = await waitForTask(conn, wait_s ?? 60, w ?? "task_done");
          return ok(conn, shape({ ...(reply && typeof reply === "object" ? reply : { reply }), wait }));
        } catch (err) {
          return failFrom(conn, err);
        }
      },
    );
  }

  server.registerTool(
    "get_playbook",
    {
      description:
        "How-to playbooks for multi-step jobs you compose from the other tools (e.g. " +
        "hellevator: dig_column, drain, place, use_item): how real players do it and the decision procedure. " +
        "Without name: {playbooks: [{name, title}]}; " +
        "with name: {name, title, text} (Markdown). " +
        "Read the matching one before such a job.",
      inputSchema: { name: z.string().min(1).optional().describe('Playbook name, e.g. "hellevator"; omit to list them') },
      annotations: { readOnlyHint: true },
    },
    async ({ name }) => {
      if (name === undefined) return ok(conn, { playbooks: listPlaybooks().map((p) => ({ name: p.name, title: p.title })) });
      const p = getPlaybook(name);
      if (!p) return fail(conn, "bad_params", `no playbook "${name}" (have: ${listPlaybooks().map((x) => x.name).join(", ") || "none"})`);
      return ok(conn, { name: p.name, title: p.title, text: p.text });
    },
  );

  server.registerTool(
    "wait_for_task",
    {
      description:
        `Block until the current task (or run_plan) finishes (succeeded, failed or cancelled; a plan also returns when it pauses: status paused) or timeout_s passes (default 30, max ${MAX_WAIT_S}). Returns {timed_out, report: {name, status, reason, progress, result?}}; result carries data from tasks like talk_to_npc and attack. After an instant action (sell, craft, equip, drop_item, set_reflexes...: no task, the reply was the result) it returns {report: null, note: \"no task running: your last action (X) was instant...\", last_finished} instead of the earlier task's report. If timed_out, the task is still running: call again, or cancel_task. Call this after every task-starting action.` +
        WAKE_DOC +
        COMPACT_DOC +
        ' Loop: run_plan -> wait_for_task {wake: "steps_left:1"} -> think -> edit_plan {if_version, append} -> wait_for_task {wake: "steps_left:1"} -> ... ' +
        '(waiting with the default task_done and thinking afterwards leaves the character standing idle for your whole think).',
      inputSchema: {
        timeout_s: z.number().min(0).max(MAX_WAIT_S).default(30).describe("Seconds to wait, default 30"),
        wake: wake(),
        verbose: z.boolean().optional().describe("Full plan view (every step with its result) instead of the compact one"),
      },
      annotations: { readOnlyHint: true },
    },
    async ({ timeout_s, wake: w, verbose }) => {
      try {
        return ok(conn, compactPlans(await waitForTask(conn, timeout_s, w), plans, verbose === true));
      } catch (err) {
        return failFrom(conn, err);
      }
    },
  );
}
