import { afterEach, describe, expect, it } from "vitest";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { InMemoryTransport } from "@modelcontextprotocol/sdk/inMemory.js";
import { ModError, type ModEvent } from "../src/connection.js";
import { registerTools, SERVER_INSTRUCTIONS, type ModClient } from "../src/tools.js";

type Responder = (method: string, params: Record<string, unknown>) => unknown;

class FakeConn implements ModClient {
  calls: { method: string; params: Record<string, unknown> }[] = [];
  events: ModEvent[] = [];
  constructor(private respond: Responder = () => ({})) {}
  async call(method: string, params: object = {}): Promise<unknown> {
    const p = params as Record<string, unknown>;
    this.calls.push({ method, params: p });
    return this.respond(method, p);
  }
  drainEvents(): ModEvent[] {
    return this.events.splice(0);
  }
}

const clients: Client[] = [];
afterEach(async () => {
  for (const c of clients.splice(0)) await c.close();
});

async function setup(conn: ModClient) {
  const server = new McpServer({ name: "terraria", version: "test" });
  registerTools(server, conn);
  const [a, b] = InMemoryTransport.createLinkedPair();
  const client = new Client({ name: "test", version: "test" });
  await Promise.all([server.connect(a), client.connect(b)]);
  clients.push(client);
  return client;
}

type CallResult = { isError?: boolean; content: { type: string; text: string }[] };
async function call(client: Client, name: string, args: Record<string, unknown> = {}) {
  return (await client.callTool({ name, arguments: args })) as CallResult;
}

describe("registerTools", () => {
  it("registers every protocol method except ping, plus wait_for_task", async () => {
    const client = await setup(new FakeConn());
    const names = (await client.listTools()).tools.map((t) => t.name).sort();
    expect(names).toEqual(
      [
        "get_control", "request_control", "set_nameplate", "get_state", "get_map", "get_entities", "find",
        "get_inventory", "observe", "get_task", "cancel_task", "move_to", "explore", "dig_shaft", "mine", "mine_area",
        "chop_tree", "pick_up_items", "select_hotbar", "equip", "use_item", "place", "craft",
        "list_recipes", "attack", "set_reflexes", "wait", "talk_to_npc", "wait_for_task",
        "build_platforms", "unequip", "buy", "sell", "nurse_heal", "mine_vein", "reforge", "catch", "cut_plants",
        "open_chest", "chest_deposit", "chest_withdraw", "close_chest", "use_bed",
        "collect", "loot_chest", "explore_caves", "blast",
        "get_boss_info", "inspect", "door", "drop_item", "swap_slots",
        "build_house", "check_housing", "shelter", "check_biome", "check_bridge", "plant", "get_metrics", "save_game",
        "dig_column", "clear_column", "drain", "get_playbook", "fish",
        "run_plan", "edit_plan", "cancel_plan", "resume_plan", "get_plan",
      ].sort(),
    );
  });

  it("observation tools describe the boss/threat/projectile/item-tag fields", async () => {
    const client = await setup(new FakeConn());
    const tools = (await client.listTools()).tools;
    const desc = (name: string) => tools.find((t) => t.name === name)?.description ?? "";
    for (const word of ["nearbyHostiles", "boss", "worldEvents", "breath"]) expect(desc("get_state")).toContain(word);
    for (const word of ["projectile", "boss: true", "vx/vy", "damage", "defense"]) expect(desc("get_entities")).toContain(word);
    for (const word of ["weapon", "damage", "heal", "ammo", "consumable", "placeable", "pick/axe/hammer"])
      expect(desc("get_inventory")).toContain(word);
    for (const name of ["get_state", "get_entities", "get_inventory"])
      expect(tools.find((t) => t.name === name)?.annotations?.readOnlyHint).toBe(true);
  });

  it("set_nameplate forwards text and subtitle, rejects empty or over-long text, and is in the instructions", async () => {
    const conn = new FakeConn((_m, p) => ({ ...p, saved: true, shown: true }));
    const client = await setup(conn);
    const body = JSON.parse((await call(client, "set_nameplate", { text: "Claude Opus 5.5" })).content[0].text);
    expect(conn.calls).toEqual([{ method: "set_nameplate", params: { text: "Claude Opus 5.5" } }]);
    expect(body).toEqual({ text: "Claude Opus 5.5", saved: true, shown: true });
    await call(client, "set_nameplate", { text: "Claude Opus 5.5", subtitle: "AI" });
    expect(conn.calls[1].params).toEqual({ text: "Claude Opus 5.5", subtitle: "AI" });
    for (const text of ["", "x".repeat(41)]) expect((await call(client, "set_nameplate", { text })).isError).toBe(true);
    expect(conn.calls).toHaveLength(2);
    expect(SERVER_INSTRUCTIONS).toContain("Call set_nameplate once with your model name (e.g. 'Claude Opus 5.5').");
  });

  it("get_map forwards a centre or a rectangle and refuses bad windows without calling the mod", async () => {
    const conn = new FakeConn(() => ({ map: "origin: x=0 y=0\n" }));
    const client = await setup(conn);
    expect((await call(client, "get_map", { x: 900, y: 400, radius: 10 })).isError).toBeFalsy();
    expect((await call(client, "get_map", { x1: 859, y1: 380, x2: 1018, y2: 399 })).isError).toBeFalsy();
    expect(conn.calls).toEqual([
      { method: "get_map", params: { x: 900, y: 400, radius: 10 } },
      { method: "get_map", params: { x1: 859, y1: 380, x2: 1018, y2: 399 } },
    ]);
    for (const bad of [{ x: 5 }, { x1: 1, y1: 1, x2: 5 }, { x1: 0, y1: 0, x2: 160, y2: 10 }, { x1: 0, y1: 0, x2: 10, y2: 100 },
      { x1: 0, y1: 0, x2: 10, y2: 10, radius: 5 }])
      expect((await call(client, "get_map", bad)).isError).toBe(true);
    expect(conn.calls).toHaveLength(2);
  });

  it("get_entities passes optional entity fields through unchanged", async () => {
    const entity = { id: 2003, name: "Slime Spike", kind: "projectile", x: 10, y: 20, distance: 4.1, vx: -7.5, vy: 1.2, damage: 18 };
    const conn = new FakeConn(() => ({ entities: [entity] }));
    const client = await setup(conn);
    const body = JSON.parse((await call(client, "get_entities", { radius: 30 })).content[0].text);
    expect(conn.calls).toEqual([{ method: "get_entities", params: { radius: 30 } }]);
    expect(body).toEqual({ entities: [entity] });
  });

  it("move_to forwards x,y,allow_dig", async () => {
    const conn = new FakeConn(() => ({ started: "move_to" }));
    const client = await setup(conn);
    const res = await call(client, "move_to", { x: 100, y: 250, allow_dig: false });
    expect(res.isError).toBeFalsy();
    expect(conn.calls).toEqual([{ method: "move_to", params: { x: 100, y: 250, allow_dig: false } }]);
    expect(JSON.parse(res.content[0].text)).toEqual({ started: "move_to" });
  });

  it("move_to and the walking gather tools forward torches and describe it", async () => {
    const conn = new FakeConn(() => ({ started: true }));
    const client = await setup(conn);
    expect((await call(client, "move_to", { x: 1, y: 2, torches: false })).isError).toBeFalsy();
    expect((await call(client, "mine_vein", { x: 1, y: 2, torches: false })).isError).toBeFalsy();
    expect((await call(client, "collect", { x: 1, y: 2, torches: true })).isError).toBeFalsy();
    expect(conn.calls.map((c) => c.params.torches)).toEqual([false, false, true]);
    const tools = (await client.listTools()).tools;
    for (const name of ["move_to", "mine", "mine_area", "mine_vein", "collect"]) {
      const t = tools.find((x) => x.name === name)!;
      expect(Object.keys(t.inputSchema.properties ?? {})).toContain("torches");
    }
    expect(tools.find((t) => t.name === "move_to")?.description).toContain("torchesPlaced");
  });

  it("move_to and explore explain walking over lakes with Water Walking", async () => {
    const client = await setup(new FakeConn(() => ({ started: true })));
    const tools = (await client.listTools()).tools;
    for (const name of ["move_to", "explore"]) {
      const d = tools.find((t) => t.name === name)?.description ?? "";
      for (const word of ["Water Walking", "use_item"]) expect(d).toContain(word);
    }
    expect(tools.find((t) => t.name === "move_to")?.description).toContain("water walking would run out");
  });

  it("explore forwards allow_dig/torches and describes digging, torches and the result", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "explore" }));
    const client = await setup(conn);
    const res = await call(client, "explore", { direction: "down", distance: 25, allow_dig: true, torches: false });
    expect(res.isError).toBeFalsy();
    expect(conn.calls).toEqual([
      { method: "explore", params: { direction: "down", distance: 25, allow_dig: true, torches: false } },
    ]);
    const tool = (await client.listTools()).tools.find((t) => t.name === "explore");
    for (const word of ["shaft", "tunnel", "torch", "lava", "pick power", "too dark: no torches", "torchesPlaced", "stoppedBecause"])
      expect(tool?.description).toContain(word);
    const props = (tool?.inputSchema as { properties: Record<string, unknown> }).properties;
    expect(Object.keys(props).sort()).toEqual(["allow_dig", "direction", "distance", "ignore_junk", "surface", "torches"]);
  });

  it("explore forwards surface and explains following the terrain", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "explore" }));
    const client = await setup(conn);
    const res = await call(client, "explore", { direction: "left", distance: 100, surface: true });
    expect(res.isError).toBeFalsy();
    expect(conn.calls).toEqual([{ method: "explore", params: { direction: "left", distance: 100, surface: true } }]);
    const tool = (await client.listTools()).tools.find((t) => t.name === "explore");
    for (const word of ["surface", "hills", "never tunnels", "no visible surface"]) expect(tool?.description).toContain(word);
  });

  it("user_has_control becomes isError with toggle-key hint text", async () => {
    const conn = new FakeConn(() => {
      throw new ModError("user_has_control", "the user is driving");
    });
    const client = await setup(conn);
    const res = await call(client, "move_to", { x: 1, y: 2 });
    expect(res.isError).toBe(true);
    expect(res.content[0].text).toMatch(/^user_has_control: the user is driving/);
    expect(res.content[0].text).toContain("Insert");
  });

  it("get_playbook lists the playbooks and returns one's Markdown, without calling the mod", async () => {
    const conn = new FakeConn();
    const client = await setup(conn);
    const list = JSON.parse((await call(client, "get_playbook")).content[0].text);
    expect(list.playbooks).toContainEqual({ name: "hellevator", title: expect.stringContaining("hellevator") });
    const pb = JSON.parse((await call(client, "get_playbook", { name: "Hellevator" })).content[0].text);
    expect(pb.name).toBe("hellevator");
    for (const w of ["dig_column", "drain", "Recall Potion", "caisson", "clear_column", "rope_bottom"]) expect(pb.text).toContain(w);
    const bad = await call(client, "get_playbook", { name: "nope" });
    expect(bad.isError).toBe(true);
    expect(bad.content[0].text).toContain("hellevator");
    expect(conn.calls).toHaveLength(0);
  });

  it("dig_column and drain point to the playbook and forward their params", async () => {
    const conn = new FakeConn(() => ({ started: true }));
    const client = await setup(conn);
    const tools = (await client.listTools()).tools;
    for (const n of ["dig_column", "drain"]) expect(tools.find((t) => t.name === n)!.description).toContain("get_playbook");
    await call(client, "dig_column", { x: 100, to_y: 900, width: 3, drops: "rope", liquid: "caisson" });
    expect(conn.calls.at(-1)).toEqual({ method: "dig_column", params: { x: 100, to_y: 900, width: 3, drops: "rope", liquid: "caisson" } });
    await call(client, "clear_column", { x: 100, from_y: 500, to_y: 900 });
    expect(conn.calls.at(-1)).toEqual({ method: "clear_column", params: { x: 100, from_y: 500, to_y: 900 } });
    const half = await call(client, "drain", { x: 1, y: 2, dump_x: 5 });
    expect(half.isError).toBe(true);
    await call(client, "drain", { x: 1, y: 2, method: "channel", column_x: 100 });
    expect(conn.calls.at(-1)).toEqual({ method: "drain", params: { x: 1, y: 2, method: "channel", column_x: 100 } });
  });

  it("wait_for_task polls until succeeded", async () => {
    let polls = 0;
    const conn = new FakeConn((method) => {
      if (method !== "get_task") return {};
      polls++;
      if (polls < 3) {
        return { current: { name: "move_to", status: "running", progress: "5 tiles remaining" }, lastFinished: null };
      }
      return { current: null, lastFinished: { name: "move_to", status: "succeeded", reason: null } };
    });
    const client = await setup(conn);
    const res = await call(client, "wait_for_task", { timeout_s: 5 });
    expect(res.isError).toBeFalsy();
    expect(polls).toBe(3);
    const body = JSON.parse(res.content[0].text);
    expect(body.timed_out).toBe(false);
    expect(body.report).toMatchObject({ name: "move_to", status: "succeeded" });
  });

  it("wait_for_task after an instant action does not hand out the earlier task's report as its result", async () => {
    const conn = new FakeConn((method) =>
      method === "get_task"
        ? { current: null, lastFinished: { name: "move_to", status: "succeeded", reason: null }, instantActionSince: "sell" }
        : {},
    );
    const client = await setup(conn);
    const res = await call(client, "wait_for_task", { timeout_s: 5 });
    expect(res.isError).toBeFalsy();
    const body = JSON.parse(res.content[0].text);
    expect(body.report).toBeNull();
    expect(body.note).toContain("no task running: your last action (sell) was instant");
    expect(body.last_finished).toMatchObject({ name: "move_to", status: "succeeded" });
  });

  it("run_plan forwards steps, guards and conditions; refuses unknown methods without calling the mod", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "run_plan", steps: 2, version: 1 }));
    const client = await setup(conn);
    const steps = [
      { method: "move_to", params: { x: 10, y: 20 } },
      { method: "mine_vein", params: { x: 11, y: 22 }, when: { life_above: 0.5, max_age_s: 60 }, on_guard_fail: "skip" },
    ];
    const res = await call(client, "run_plan", { steps, stop_on: ["life_below:0.4"], pause_on: ["hit"], name: "iron" });
    expect(res.isError).toBeFalsy();
    expect(conn.calls[0]).toEqual({ method: "run_plan", params: { steps, stop_on: ["life_below:0.4"], pause_on: ["hit"], name: "iron" } });
    const bad = await call(client, "run_plan", { steps: [{ method: "dev_setup" }] });
    expect(bad.isError).toBe(true);
    expect(conn.calls.length).toBe(1);
  });

  it("run_plan forwards on_fail (per step and as the plan default) and refuses unknown values", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "run_plan", steps: 3, version: 1 }));
    const client = await setup(conn);
    const steps = [
      { method: "move_to", params: { x: 10, y: 20 }, on_fail: "stop" },
      { method: "sell", params: { item: "Lens" } },
      { method: "sell", params: { item: "Dirt Block" }, on_fail: "pause" },
    ];
    const args = { steps, on_fail: "skip", pause_on: ["life_below:0.5", "damage_above:80", "hits_above:5"] };
    const res = await call(client, "run_plan", args);
    expect(res.isError).toBeFalsy();
    expect(conn.calls[0]).toEqual({ method: "run_plan", params: args });
    expect((await call(client, "run_plan", { steps: [{ method: "sell", params: { item: "Lens" }, on_fail: "ignore" }] })).isError).toBe(true);
    expect(conn.calls.length).toBe(1);
    const d = (await client.listTools()).tools.find((t) => t.name === "run_plan")!.description!;
    expect(d).toContain("on_fail");
    expect(d).toContain("damage_above");
    expect(d).toContain("skipped");
  });

  it("run_plan and the prompts tell the LLM to batch obvious sequences", async () => {
    const client = await setup(new FakeConn());
    const tools = (await client.listTools()).tools;
    const d = tools.find((t) => t.name === "run_plan")!.description!;
    expect(d).toContain("NO round trip");
    expect(d).toContain("dig_shaft");
    expect(d).toContain("pause_on");
    expect(tools.find((t) => t.name === "get_plan")!.annotations?.readOnlyHint).toBe(true);
    expect(SERVER_INSTRUCTIONS).toContain("run_plan");
  });

  it("edit_plan needs steps with replace_from/insert_at and forwards if_version", async () => {
    const conn = new FakeConn(() => ({ edited: true, version: 2 }));
    const client = await setup(conn);
    expect((await call(client, "edit_plan", { if_version: 1, replace_from: 3 })).isError).toBe(true);
    expect((await call(client, "edit_plan", { if_version: 1, replace_from: 3, insert_at: 3, steps: [] })).isError).toBe(true);
    expect(conn.calls.length).toBe(0);
    const ok = await call(client, "edit_plan", { if_version: 1, replace_from: 3, steps: [{ method: "wait", params: { seconds: 2 } }] });
    expect(ok.isError).toBeFalsy();
    expect(conn.calls[0].params).toMatchObject({ if_version: 1, replace_from: 3 });
  });

  it("wait_for_task wake steps_left:1 returns early while the plan runs, passing the first poll's marks as since", async () => {
    const running = { name: "run_plan", status: "running", progress: "step 1/3: wait", result: { version: 2, steps: [] } };
    const marks = { plan: 100, finished: 0, pending: 2 };
    let polls = 0;
    const conn = new FakeConn((method) => {
      if (method !== "get_task") return {};
      polls++;
      return polls < 3
        ? { current: running, lastFinished: null, wake: { wake: "steps_left:1", early: false, why: null, marks: polls === 1 ? marks : { ...marks, pending: 2 } } }
        : { current: running, lastFinished: null, wake: { wake: "steps_left:1", early: true, why: "steps_left: 1 step(s) left to start (<= 1)", marks: { ...marks, finished: 1, pending: 1 } } };
    });
    const client = await setup(conn);
    const body = JSON.parse((await call(client, "wait_for_task", { timeout_s: 5, wake: "steps_left:1" })).content[0].text);
    expect(body).toMatchObject({ timed_out: false, plan_running: true, woke: "steps_left: 1 step(s) left to start (<= 1)" });
    expect(body.report).toMatchObject({ name: "run_plan", status: "running" });
    expect(body.next).toContain("edit_plan {if_version: 2, append");
    expect(conn.calls[0].params).toEqual({ wake: "steps_left:1" });
    expect(conn.calls[1].params).toEqual({ wake: "steps_left:1", since: marks });
    expect(conn.calls[2].params).toEqual({ wake: "steps_left:1", since: marks });
  });

  it("wait_for_task with the default wake sends no wake; a mod without wake support just waits for the end", async () => {
    let polls = 0;
    const conn = new FakeConn((method) => {
      if (method !== "get_task") return {};
      polls++;
      return polls < 2
        ? { current: { name: "run_plan", status: "running" }, lastFinished: null }
        : { current: null, lastFinished: { name: "run_plan", status: "succeeded", reason: "all 3 steps done" } };
    });
    const client = await setup(conn);
    const body = JSON.parse((await call(client, "wait_for_task", { timeout_s: 5, wake: "step_done" })).content[0].text);
    expect(body).toMatchObject({ timed_out: false, report: { status: "succeeded" } });
    expect(body.plan_running).toBeUndefined();
    await call(client, "wait_for_task", { timeout_s: 1 });
    expect(conn.calls.at(-1)!.params).toEqual({});
    expect((await call(client, "wait_for_task", { wake: "steps_left:x" })).isError).toBe(true);
  });

  it("edit_plan / run_plan with wake: the call (without wake / wait_s), then a wait in the same tool call", async () => {
    const conn = new FakeConn((method) =>
      method === "get_task"
        ? { current: { name: "run_plan", status: "running", result: { version: 3 } }, wake: { early: true, why: "step_done: 1 step(s) finished, 2 left to start", marks: {} } }
        : { edited: true, version: 3 },
    );
    const client = await setup(conn);
    const append = [{ method: "wait", params: { seconds: 1 } }];
    const body = JSON.parse((await call(client, "edit_plan", { if_version: 2, append, wake: "step_done", wait_s: 10 })).content[0].text);
    expect(conn.calls[0]).toEqual({ method: "edit_plan", params: { if_version: 2, append } });
    expect(body).toMatchObject({ edited: true, version: 3, wait: { plan_running: true, woke: "step_done: 1 step(s) finished, 2 left to start" } });
    await call(client, "run_plan", { steps: append, wake: "steps_left:0" });
    expect(conn.calls.find((c) => c.method === "run_plan")!.params).toEqual({ steps: append });
    const tools = (await client.listTools()).tools;
    for (const n of ["run_plan", "edit_plan", "wait_for_task"]) expect(tools.find((t) => t.name === n)!.description).toContain("steps_left:1");
    expect(SERVER_INSTRUCTIONS).toContain("Think ahead");
  });

  it("observe forwards include / radius / since_version as one read-only call and refuses unknown parts", async () => {
    const conn = new FakeConn(() => ({ state: { x: 1 }, plan: null, inventoryVersion: 4 }));
    const client = await setup(conn);
    const res = await call(client, "observe", { include: ["state", "inventory", "plan"], radius: 30, since_version: 3 });
    expect(res.isError).toBeFalsy();
    expect(conn.calls[0]).toEqual({ method: "observe", params: { include: ["state", "inventory", "plan"], radius: 30, since_version: 3 } });
    expect((await call(client, "observe", { include: ["map"] })).isError).toBe(true);
    const t = (await client.listTools()).tools.find((x) => x.name === "observe")!;
    expect(t.annotations?.readOnlyHint).toBe(true);
    expect(t.description).toContain("ONE message");
    expect(SERVER_INSTRUCTIONS).toContain("observe");
  });

  it("plan views are compact by default (changed steps as lines), verbose: true gives the full view; verbose isn't sent to the mod", async () => {
    const plan = { name: "p", id: 7, version: 1, state: "running", current: 2, total: 2, done: 1, stopOn: [], pauseOn: [], stoppedBy: null,
      steps: [{ step: 1, method: "wait", status: "done", reason: null, result: { life: 1 }, seconds: 1 }, { step: 2, method: "wait", status: "running", reason: null, result: null, seconds: null }] };
    const conn = new FakeConn(() => ({ active: true, plan }));
    const client = await setup(conn);
    const a = JSON.parse((await call(client, "get_plan", {})).content[0].text);
    expect(a.plan.steps).toEqual(["1 done wait 1s", "2 running wait"]);
    expect(a.plan.results).toEqual({ 1: { life: 1 } });
    const b = JSON.parse((await call(client, "get_plan", {})).content[0].text);
    expect(b.plan.steps).toEqual([]);
    expect(b.plan.unchangedSteps).toBe(2);
    const c = JSON.parse((await call(client, "get_plan", { verbose: true })).content[0].text);
    expect(c.plan).toEqual(plan);
    expect(conn.calls.map((x) => x.params)).toEqual([{}, {}, {}]);
  });

  it("wait_for_task returns a paused plan's report", async () => {
    const conn = new FakeConn(() => ({ current: null, lastFinished: { name: "run_plan", status: "paused", reason: "paused: hit" } }));
    const client = await setup(conn);
    const body = JSON.parse((await call(client, "wait_for_task", { timeout_s: 1 })).content[0].text);
    expect(body.report).toMatchObject({ name: "run_plan", status: "paused" });
  });

  it("wait_for_task returns running report on timeout", async () => {
    const conn = new FakeConn(() => ({
      current: { name: "explore", status: "running", progress: "40 tiles remaining" },
      lastFinished: null,
    }));
    const client = await setup(conn);
    const started = Date.now();
    const res = await call(client, "wait_for_task", { timeout_s: 0.5 });
    expect(Date.now() - started).toBeLessThan(2000);
    expect(res.isError).toBeFalsy();
    const body = JSON.parse(res.content[0].text);
    expect(body.timed_out).toBe(true);
    expect(body.report).toMatchObject({ name: "explore", status: "running" });
  });

  it("attack forwards target all with radius and retreat_below", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "attack", all: true }));
    const client = await setup(conn);
    const res = await call(client, "attack", { target: "all", radius: 20, retreat_below: 0.25 });
    expect(res.isError).toBeFalsy();
    expect(conn.calls).toEqual([{ method: "attack", params: { target: "all", radius: 20, retreat_below: 0.25 } }]);
  });

  it("attack accepts an entity id and nearest, rejects other strings and bad retreat_below", async () => {
    const conn = new FakeConn(() => ({ started: true }));
    const client = await setup(conn);
    expect((await call(client, "attack", { target: 7 })).isError).toBeFalsy();
    expect((await call(client, "attack", { target: "nearest" })).isError).toBeFalsy();
    expect((await call(client, "attack", { target: "12" })).isError).toBeFalsy();
    expect((await call(client, "attack", { target: "king" })).isError).toBe(true);
    expect((await call(client, "attack", { target: "all", retreat_below: 1 })).isError).toBe(true);
    expect(conn.calls.map((c) => c.params)).toEqual([{ target: 7 }, { target: "nearest" }, { target: 12 }]);
  });

  it("attack description explains evasion, all and the result", async () => {
    const client = await setup(new FakeConn());
    const tool = (await client.listTools()).tools.find((t) => t.name === "attack")!;
    expect(tool.description).toContain('"all"');
    expect(tool.description).toContain("low life");
    expect(tool.description).toContain("damageTaken");
    expect(tool.inputSchema.properties).toHaveProperty("retreat_below");
  });

  it("attack forwards boss-fight params: target boss, arena, heal_below, kill_minions", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "attack", boss: true }));
    const client = await setup(conn);
    const args = { target: "boss", arena: { x1: 100, x2: 180 }, heal_below: 0.5, kill_minions: false, dodge_projectiles: false, retreat_below: 0 };
    const res = await call(client, "attack", args);
    expect(res.isError).toBeFalsy();
    expect(conn.calls).toEqual([{ method: "attack", params: args }]);
  });

  it("attack rejects a bad arena or heal_below", async () => {
    const conn = new FakeConn(() => ({ started: true }));
    const client = await setup(conn);
    expect((await call(client, "attack", { target: "boss", arena: { x1: 100 } })).isError).toBe(true);
    expect((await call(client, "attack", { target: "boss", arena: { x1: 1.5, x2: 9 } })).isError).toBe(true);
    expect((await call(client, "attack", { target: "boss", heal_below: 1 })).isError).toBe(true);
    expect((await call(client, "attack", { target: "boss", heal_below: -0.1 })).isError).toBe(true);
    expect(conn.calls).toEqual([]);
  });

  it("attack description explains boss fights: arena, kiting, heal_below, boss fled", async () => {
    const client = await setup(new FakeConn());
    const tool = (await client.listTools()).tools.find((t) => t.name === "attack")!;
    for (const word of ["BOSS FIGHTS", "build_platforms", "heal_below", "boss fled", "bossLifeLeftPct", "kill_minions", "dodge_projectiles", "potionsUsed"])
      expect(tool.description).toContain(word);
    for (const prop of ["arena", "heal_below", "kill_minions", "dodge_projectiles"]) expect(tool.inputSchema.properties).toHaveProperty(prop);
  });

  it("attack forwards the LLM's weapon, ammo, strategy, keep_distance and fallback", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "attack", weapon: "Wooden Bow", strategy: "kite" }));
    const client = await setup(conn);
    const args = { target: "boss", weapon: "Wooden Bow", ammo: "Flaming Arrow", strategy: "kite", keep_distance: 14, fallback: false };
    expect((await call(client, "attack", args)).isError).toBeFalsy();
    expect((await call(client, "attack", { target: 3, weapon: 12, strategy: "hit_and_run" })).isError).toBeFalsy();
    for (const strategy of ["auto", "hold", "flee_and_shoot"])
      expect((await call(client, "attack", { target: "nearest", strategy })).isError).toBeFalsy();
    expect(conn.calls[0]).toEqual({ method: "attack", params: args });
    expect(conn.calls[1].params).toEqual({ target: 3, weapon: 12, strategy: "hit_and_run" });
  });

  it("attack rejects a bad strategy, keep_distance, weapon slot or ammo", async () => {
    const conn = new FakeConn(() => ({ started: true }));
    const client = await setup(conn);
    expect((await call(client, "attack", { target: "boss", strategy: "charge" })).isError).toBe(true);
    expect((await call(client, "attack", { target: "boss", strategy: "kite", keep_distance: 2 })).isError).toBe(true);
    expect((await call(client, "attack", { target: "boss", keep_distance: 61 })).isError).toBe(true);
    expect((await call(client, "attack", { target: "boss", weapon: 58 })).isError).toBe(true);
    expect((await call(client, "attack", { target: "boss", weapon: 1.5 })).isError).toBe(true);
    expect((await call(client, "attack", { target: "boss", weapon: "" })).isError).toBe(true);
    expect((await call(client, "attack", { target: "boss", ammo: 54 })).isError).toBe(true);
    expect((await call(client, "attack", { target: "boss", fallback: "no" })).isError).toBe(true);
    expect(conn.calls).toEqual([]);
  });

  it("attack description makes the LLM responsible for weapon, ammo and strategy", async () => {
    const client = await setup(new FakeConn());
    const tool = (await client.listTools()).tools.find((t) => t.name === "attack")!;
    for (const word of ["YOU choose", "fallback", "weapon_switch", "kite", "hit_and_run", "hold", "flee_and_shoot", "keep_distance", "ammo slots", "switches"])
      expect(tool.description).toContain(word);
    for (const prop of ["weapon", "ammo", "strategy", "keep_distance", "fallback"]) expect(tool.inputSchema.properties).toHaveProperty(prop);
  });

  it("refuses an unknown or misspelled key instead of dropping it silently", async () => {
    const conn = new FakeConn(() => ({ quickHealThreshold: 0.35 }));
    const client = await setup(conn);
    const bad = await call(client, "set_reflexes", { quick_heal: 0.5, emergency_item: "Magic Mirror" });
    expect(bad.isError).toBe(true);
    expect(bad.content[0].text).toContain("quick_heal");
    expect(conn.calls).toEqual([]);
  });

  it("list_recipes forwards the name filter and refuses query (seen in play: query was dropped, every recipe came back)", async () => {
    const conn = new FakeConn(() => ({ recipes: [], total: 0 }));
    const client = await setup(conn);
    expect((await call(client, "list_recipes", { name: "Chlorophyte Bullet" })).isError).toBeFalsy();
    expect((await call(client, "list_recipes", { name: "potion", craftable_only: false })).isError).toBeFalsy();
    const bad = await call(client, "list_recipes", { query: "Chlorophyte Bullet" });
    expect(bad.isError).toBe(true);
    expect(bad.content[0].text).toContain("query");
    expect(conn.calls.map((c) => c.params)).toEqual([{ name: "Chlorophyte Bullet" }, { name: "potion", craftable_only: false }]);
  });

  it("set_reflexes forwards the auto-defend weapon and ammo", async () => {
    const conn = new FakeConn(() => ({ autoDefend: true, weapon: "Wooden Bow", ammo: "auto" }));
    const client = await setup(conn);
    expect((await call(client, "set_reflexes", { weapon: "Wooden Bow", ammo: "auto" })).isError).toBeFalsy();
    expect((await call(client, "set_reflexes", { weapon: 3 })).isError).toBeFalsy();
    expect((await call(client, "set_reflexes", { weapon: -1 })).isError).toBe(true);
    expect(conn.calls.map((c) => c.params)).toEqual([{ weapon: "Wooden Bow", ammo: "auto" }, { weapon: 3 }]);
  });

  it("set_reflexes forwards fallback_weapon and describes the chosen-ammo rule", async () => {
    const conn = new FakeConn(() => ({ autoDefend: true, fallbackWeapon: "Copper Broadsword" }));
    const client = await setup(conn);
    expect((await call(client, "set_reflexes", { ammo: "Wooden Arrow", fallback_weapon: "Copper Broadsword" })).isError).toBeFalsy();
    expect((await call(client, "set_reflexes", { fallback_weapon: 4 })).isError).toBeFalsy();
    expect(conn.calls.map((c) => c.params)).toEqual([{ ammo: "Wooden Arrow", fallback_weapon: "Copper Broadsword" }, { fallback_weapon: 4 }]);
    const tool = (await client.listTools()).tools.find((t) => t.name === "set_reflexes")!;
    for (const word of ["only ammo it fires while some is left", "ran out, firing Musket Ball", "ran out, using", "ammo_low", "autoDefend"]) expect(tool.description).toContain(word);
  });

  it("dig_shaft forwards ignore_junk and describes the full-inventory pause", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "dig_shaft" }));
    const client = await setup(conn);
    expect((await call(client, "dig_shaft", { ignore_junk: false })).isError).toBeFalsy();
    expect(conn.calls[0]).toEqual({ method: "dig_shaft", params: { ignore_junk: false } });
    const tool = (await client.listTools()).tools.find((t) => t.name === "dig_shaft")!;
    for (const word of ["trash_when_full", "ignore_junk", "paused so it isn't lost", "cheapest stacks"]) expect(tool.description).toContain(word);
  });

  it("get_inventory description lists the weapon/ammo facts for choosing", async () => {
    const client = await setup(new FakeConn());
    const tool = (await client.listTools()).tools.find((t) => t.name === "get_inventory")!;
    for (const word of ["useTime", "ammoType", "defense"]) expect(tool.description).toContain(word);
  });

  it("get_boss_info is read-only and forwards the boss name", async () => {
    const info = { bosses: [{ key: "eye_of_cthulhu", name: "Eye of Cthulhu", defeated: false }], isNight: true };
    const conn = new FakeConn(() => info);
    const client = await setup(conn);
    const tool = (await client.listTools()).tools.find((t) => t.name === "get_boss_info")!;
    expect(tool.annotations?.readOnlyHint).toBe(true);
    expect(tool.description).toContain("Eye of Cthulhu");
    const body = JSON.parse((await call(client, "get_boss_info", { boss: "eoc" })).content[0].text);
    expect(conn.calls).toEqual([{ method: "get_boss_info", params: { boss: "eoc" } }]);
    expect(body).toEqual(info);
  });

  it("wait_for_task passes a boss attack's result through", async () => {
    const result = { killed: 5, kills: ["Servant of Cthulhu"], damageTaken: 180, durationS: 140.2, dodges: 31, retreated: false,
      potionsUsed: 3, boss: "Eye of Cthulhu", bossKilled: false, bossLifeLeftPct: 34, ammoLeft: 120 };
    const conn = new FakeConn(() => ({ current: null, lastFinished: { name: "attack", status: 2, reason: "boss fled", result } }));
    const client = await setup(conn);
    const body = JSON.parse((await call(client, "wait_for_task", { timeout_s: 1 })).content[0].text);
    expect(body.report).toMatchObject({ name: "attack", status: "failed", result });
  });

  it("wait_for_task passes attack's result through", async () => {
    const result = { killed: 3, kills: ["Zombie", "Zombie", "Demon Eye"], damageTaken: 12, durationS: 9.5, dodges: 4, retreated: false };
    const conn = new FakeConn(() => ({ current: null, lastFinished: { name: "attack", status: 1, reason: "no hostiles left", result } }));
    const client = await setup(conn);
    const body = JSON.parse((await call(client, "wait_for_task", { timeout_s: 1 })).content[0].text);
    expect(body.report).toMatchObject({ name: "attack", status: "succeeded", result });
  });

  it("events are appended to results", async () => {
    const conn = new FakeConn(() => ({ x: 5, y: 6 }));
    conn.events.push({ event: "took_damage", amount: 7 });
    const client = await setup(conn);
    const res = await call(client, "get_state");
    const body = JSON.parse(res.content[0].text);
    expect(body).toEqual({ x: 5, y: 6, events: [{ event: "took_damage", amount: 7 }] });

    const again = JSON.parse((await call(client, "get_state")).content[0].text);
    expect(again).toEqual({ x: 5, y: 6 });
  });

  it("shelter forwards mode and item and tells how to use it at night", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "shelter", mode: "hole" }));
    const client = await setup(conn);
    const res = await call(client, "shelter", { mode: "hole", item: "Dirt Block" });
    expect(res.isError).toBeFalsy();
    expect(conn.calls.at(-1)).toEqual({ method: "shelter", params: { mode: "hole", item: "Dirt Block" } });
    const desc = (await client.listTools()).tools.find((t) => t.name === "shelter")?.description ?? "";
    for (const w of ["box", "hole", "Devourers", "leave", "wait"]) expect(desc).toContain(w);
    const bad = await call(client, "shelter", { mode: "tent" });
    expect(bad.isError).toBe(true);
  });

  it("shelter defaults to auto, accepts pillbox and documents the landing wait and fallback", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "shelter", mode: "pillbox", fallback: "box: ...; hole: ..." }));
    const client = await setup(conn);
    const res = await call(client, "shelter", { mode: "pillbox" });
    expect(res.isError).toBeFalsy();
    expect(conn.calls.at(-1)).toEqual({ method: "shelter", params: { mode: "pillbox" } });
    expect((await call(client, "shelter", { mode: "auto" })).isError).toBeFalsy();
    await call(client, "shelter", {});
    expect(conn.calls.at(-1)).toEqual({ method: "shelter", params: {} });
    const tool = (await client.listTools()).tools.find((t) => t.name === "shelter");
    const desc = tool?.description ?? "";
    for (const w of ["auto", "pillbox", "fallback", "open", "1.5 s", "in the air", "pillar"]) expect(desc).toContain(w);
    const mode = (tool?.inputSchema.properties as Record<string, { enum?: string[] }>).mode;
    expect(mode.enum).toEqual(["auto", "box", "hole", "pillbox"]);
  });

  it("build_platforms forwards row parameters", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "build_platforms" }));
    const client = await setup(conn);
    const res = await call(client, "build_platforms", { x1: 100, x2: 140, y: 250, rows: 3, spacing: 8 });
    expect(res.isError).toBeFalsy();
    expect(conn.calls).toEqual([
      { method: "build_platforms", params: { x1: 100, x2: 140, y: 250, rows: 3, spacing: 8 } },
    ]);
  });

  it("build_platforms rejects rows out of range before calling the mod", async () => {
    const conn = new FakeConn();
    const client = await setup(conn);
    const res = await call(client, "build_platforms", { x1: 1, x2: 2, y: 3, rows: 0 });
    expect(res.isError).toBe(true);
    expect(conn.calls).toEqual([]);
  });

  it("unequip needs exactly one of item or slot", async () => {
    const conn = new FakeConn(() => ({ unequipped: "Hermes Boots" }));
    const client = await setup(conn);
    const both = await call(client, "unequip", { item: "Hermes Boots", slot: 3 });
    expect(both.isError).toBe(true);
    expect(both.content[0].text).toMatch(/^bad_params: give exactly one of item or slot/);
    const neither = await call(client, "unequip", {});
    expect(neither.isError).toBe(true);
    expect(conn.calls).toEqual([]);
    const ok = await call(client, "unequip", { slot: 3 });
    expect(ok.isError).toBeFalsy();
    expect(conn.calls).toEqual([{ method: "unequip", params: { slot: 3 } }]);
  });

  it("equip forwards an optional accessory slot and validates its range", async () => {
    const conn = new FakeConn(() => ({ equipped: "Cloud in a Bottle", armorSlot: 4 }));
    const client = await setup(conn);
    const res = await call(client, "equip", { item: "Cloud in a Bottle", slot: 4 });
    expect(res.isError).toBeFalsy();
    expect(conn.calls).toEqual([{ method: "equip", params: { item: "Cloud in a Bottle", slot: 4 } }]);
    const bad = await call(client, "equip", { item: "Cloud in a Bottle", slot: 1 });
    expect(bad.isError).toBe(true);
    expect(conn.calls).toHaveLength(1);
  });

  it("craft forwards with_intermediates", async () => {
    const conn = new FakeConn(() => ({ item: "Lesser Healing Potion", crafted: 1, intermediates: [] }));
    const client = await setup(conn);
    await call(client, "craft", { item: "Lesser Healing Potion", count: 2, with_intermediates: true });
    expect(conn.calls).toEqual([
      { method: "craft", params: { item: "Lesser Healing Potion", count: 2, with_intermediates: true } },
    ]);
  });

  it("buy forwards npc, item and count; item is required", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "buy" }));
    const client = await setup(conn);
    const res = await call(client, "buy", { entity_id: 7, item: "Lesser Healing Potion", count: 5 });
    expect(res.isError).toBeFalsy();
    expect(conn.calls).toEqual([
      { method: "buy", params: { entity_id: 7, item: "Lesser Healing Potion", count: 5 } },
    ]);
    const missing = await call(client, "buy", { entity_id: 7 });
    expect(missing.isError).toBe(true);
    expect(conn.calls).toHaveLength(1);
  });

  it("reforge needs max_cost_gold with until; catch forwards name and count", async () => {
    const conn = new FakeConn(() => ({ started: true }));
    const client = await setup(conn);
    expect((await call(client, "reforge", { item: "Shackle" })).isError).toBeFalsy();
    expect((await call(client, "reforge", { item: "Shackle", until: ["Warding"], max_cost_gold: 5 })).isError).toBeFalsy();
    expect((await call(client, "reforge", { item: "Shackle", until: ["Warding"] })).isError).toBe(true);
    expect((await call(client, "catch", { name: "Worm", count: 3 })).isError).toBeFalsy();
    expect(conn.calls).toEqual([
      { method: "reforge", params: { item: "Shackle" } },
      { method: "reforge", params: { item: "Shackle", until: ["Warding"], max_cost_gold: 5 } },
      { method: "catch", params: { name: "Worm", count: 3 } },
    ]);
  });

  it("talk_to_npc and buy take exactly one of entity_id or name", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "talk_to_npc" }));
    const client = await setup(conn);
    expect((await call(client, "talk_to_npc", { name: "Arms Dealer" })).isError).toBeFalsy();
    expect((await call(client, "buy", { name: "Demetrius", item: "Musket Ball", count: 10 })).isError).toBeFalsy();
    expect(conn.calls).toEqual([
      { method: "talk_to_npc", params: { name: "Arms Dealer" } },
      { method: "buy", params: { name: "Demetrius", item: "Musket Ball", count: 10 } },
    ]);
    expect((await call(client, "talk_to_npc", {})).isError).toBe(true);
    expect((await call(client, "talk_to_npc", { entity_id: 3, name: "Guide" })).isError).toBe(true);
    expect((await call(client, "buy", { item: "Torch" })).isError).toBe(true);
    expect(conn.calls).toHaveLength(2);
  });

  it("sell forwards npc, item and count; coins and favorites are the mod's to refuse", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "sell" }));
    const client = await setup(conn);
    expect((await call(client, "sell", { name: "Merchant", item: "Ruby", count: 3 })).isError).toBeFalsy();
    expect((await call(client, "sell", { entity_id: 4, item: "Iron Bar" })).isError).toBeFalsy();
    expect(conn.calls).toEqual([
      { method: "sell", params: { name: "Merchant", item: "Ruby", count: 3 } },
      { method: "sell", params: { entity_id: 4, item: "Iron Bar" } },
    ]);
    expect((await call(client, "sell", { item: "Ruby" })).isError).toBe(true); // no NPC
    expect((await call(client, "sell", { name: "Merchant" })).isError).toBe(true); // no item
    expect((await call(client, "sell", { name: "Merchant", item: "Ruby", count: 0 })).isError).toBe(true);
    expect(conn.calls).toHaveLength(2);
  });

  it("nurse_heal takes an optional NPC and max_cost", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "nurse_heal" }));
    const client = await setup(conn);
    expect((await call(client, "nurse_heal", {})).isError).toBeFalsy();
    expect((await call(client, "nurse_heal", { name: "Nurse", max_cost: 5000 })).isError).toBeFalsy();
    expect(conn.calls).toEqual([
      { method: "nurse_heal", params: {} },
      { method: "nurse_heal", params: { name: "Nurse", max_cost: 5000 } },
    ]);
    expect((await call(client, "nurse_heal", { name: "Nurse", entity_id: 2 })).isError).toBe(true);
    expect((await call(client, "nurse_heal", { max_cost: -1 })).isError).toBe(true);
    expect(conn.calls).toHaveLength(2);
    const tools = (await client.listTools()).tools;
    const desc = tools.find((t) => t.name === "nurse_heal")?.description ?? "";
    for (const word of ["Potion Sickness", "Skeletron or Queen Bee 25", "max_cost", "happiness"]) expect(desc).toContain(word);
  });

  it("use_item forwards force; the description names the teleport guard", async () => {
    const conn = new FakeConn(() => ({ started: true, task: "use_item" }));
    const client = await setup(conn);
    expect((await call(client, "use_item", { item: "Recall Potion", force: true })).isError).toBeFalsy();
    expect(conn.calls).toEqual([{ method: "use_item", params: { item: "Recall Potion", force: true } }]);
    const desc = (await client.listTools()).tools.find((t) => t.name === "use_item")?.description ?? "";
    for (const word of ["Horrified", "Queen Bee", "force: true"]) expect(desc).toContain(word);
  });

  describe("chests and beds", () => {
    it("use_bed sleep needs until or seconds, which need sleep", async () => {
      const conn = new FakeConn(() => ({ started: true, task: "use_bed" }));
      const client = await setup(conn);
      expect((await call(client, "use_bed", { x: 5, y: 6, sleep: true, until: "dawn" })).isError).toBeFalsy();
      expect((await call(client, "use_bed", { sleep: true, seconds: 30 })).isError).toBeFalsy();
      expect(conn.calls).toEqual([
        { method: "use_bed", params: { x: 5, y: 6, sleep: true, until: "dawn" } },
        { method: "use_bed", params: { sleep: true, seconds: 30 } },
      ]);
      expect((await call(client, "use_bed", { sleep: true })).isError).toBe(true);
      expect((await call(client, "use_bed", { until: "dusk" })).isError).toBe(true);
      expect((await call(client, "use_bed", { sleep: true, seconds: 301 })).isError).toBe(true);
      expect(conn.calls).toHaveLength(2);
    });

    it("open_chest forwards x,y or nothing, and rejects a lone coordinate", async () => {
      const conn = new FakeConn(() => ({ started: true, task: "open_chest" }));
      const client = await setup(conn);
      expect((await call(client, "open_chest", { x: 10, y: 20 })).isError).toBeFalsy();
      expect((await call(client, "open_chest")).isError).toBeFalsy();
      const bad = await call(client, "open_chest", { x: 10 });
      expect(bad.isError).toBe(true);
      expect(bad.content[0].text).toMatch(/^bad_params: give both x and y/);
      expect(conn.calls).toEqual([
        { method: "open_chest", params: { x: 10, y: 20 } },
        { method: "open_chest", params: {} },
      ]);
    });

    it("chest_deposit needs exactly one mode and count only with item", async () => {
      const conn = new FakeConn(() => ({ moved: [{ name: "Wood", count: 50 }] }));
      const client = await setup(conn);
      expect((await call(client, "chest_deposit", { item: "Wood", count: 50 })).isError).toBeFalsy();
      expect((await call(client, "chest_deposit", { all: true })).isError).toBeFalsy();
      expect((await call(client, "chest_deposit", { quick_stack: true })).isError).toBeFalsy();
      expect((await call(client, "chest_deposit", { items: ["Gel", { name: "Wood", count: 5 }] })).isError).toBeFalsy();
      for (const args of [{}, { item: "Wood", all: true }, { all: true, quick_stack: true }, { all: true, count: 3 },
        { items: ["Wood"], all: true }]) {
        const res = await call(client, "chest_deposit", args);
        expect(res.isError).toBe(true);
        expect(res.content[0].text).toMatch(/^bad_params:/);
      }
      expect(conn.calls.map((c) => c.params)).toEqual([{ item: "Wood", count: 50 }, { all: true }, { quick_stack: true },
        { items: ["Gel", { name: "Wood", count: 5 }] }]);
    });

    it("chest_withdraw takes item or all, and passes mod errors through", async () => {
      const conn = new FakeConn((_m, p) => {
        if (p.item === "Gel") throw new ModError("bad_params", "inventory_full: no room in the inventory for that item");
        return { moved: [] };
      });
      const client = await setup(conn);
      expect((await call(client, "chest_withdraw", { all: true })).isError).toBeFalsy();
      expect((await call(client, "chest_withdraw", { item: "Wood" })).isError).toBeFalsy();
      expect((await call(client, "chest_withdraw", { item: "Wood", all: true })).isError).toBe(true);
      expect((await call(client, "chest_withdraw", {})).isError).toBe(true);
      expect((await call(client, "chest_withdraw", { items: ["Wood", "Gel"] })).isError).toBeFalsy();
      expect((await call(client, "chest_withdraw", { items: ["Wood"], item: "Gel" })).isError).toBe(true);
      expect(conn.calls.at(-1)?.params).toEqual({ items: ["Wood", "Gel"] });
      const full = await call(client, "chest_withdraw", { item: "Gel" });
      expect(full.isError).toBe(true);
      expect(full.content[0].text).toContain("inventory_full");
    });

    it("close_chest and use_bed forward to the mod", async () => {
      const conn = new FakeConn((m) => (m === "close_chest" ? { closed: true } : { started: true }));
      const client = await setup(conn);
      expect(JSON.parse((await call(client, "close_chest")).content[0].text)).toEqual({ closed: true });
      expect((await call(client, "use_bed", { x: 5, y: 6 })).isError).toBeFalsy();
      expect((await call(client, "use_bed", { y: 6 })).isError).toBe(true);
      expect(conn.calls.map((c) => c.method)).toEqual(["close_chest", "use_bed"]);
    });

    it("descriptions mention doors, openChest and the bed find category", async () => {
      const client = await setup(new FakeConn());
      const tools = (await client.listTools()).tools;
      const desc = (name: string) => tools.find((t) => t.name === name)?.description ?? "";
      expect(desc("get_state")).toContain("openChest");
      expect(desc("get_map")).toContain("'D' closed door");
      expect(JSON.stringify(tools.find((t) => t.name === "find")?.inputSchema)).toContain("bed");
      expect(desc("open_chest")).toContain("locked");
    });
  });
  describe("caves", () => {
    it("find accepts the valuable category and describes life crystals, pots and orbs", async () => {
      const conn = new FakeConn(() => [{ name: "Life Crystal", x: 10, y: 300, distance: 12 }]);
      const client = await setup(conn);
      expect((await call(client, "find", { category: "valuable" })).isError).toBeFalsy();
      expect(conn.calls).toEqual([{ method: "find", params: { category: "valuable" } }]);
      const desc = (await client.listTools()).tools.find((t) => t.name === "find")?.description ?? "";
      for (const s of ["Life Crystal", "Pot", "Locked Gold Chest", "Enchanted Sword", "Demon Altar", "Shadow Orb", "Fallen Star"])
        expect(desc).toContain(s);
    });

    it("collect needs x and y and forwards them", async () => {
      const conn = new FakeConn(() => ({ started: true, task: "collect" }));
      const client = await setup(conn);
      expect((await call(client, "collect", { x: 3, y: 400 })).isError).toBeFalsy();
      expect((await call(client, "collect", { x: 3 })).isError).toBe(true);
      expect(conn.calls).toEqual([{ method: "collect", params: { x: 3, y: 400 } }]);
    });

    it("blast needs x and y, forwards item and the orb flags, and explains when to use it", async () => {
      const conn = new FakeConn(() => ({ started: true, task: "blast" }));
      const client = await setup(conn);
      expect((await call(client, "blast", { x: 5377, y: 693, item: "Sticky Bomb", allow_orb: true })).isError).toBeFalsy();
      expect((await call(client, "blast", { x: 5377 })).isError).toBe(true);
      expect((await call(client, "blast", { x: 1, y: 2, item: "" })).isError).toBe(true);
      expect(conn.calls).toEqual([{ method: "blast", params: { x: 5377, y: 693, item: "Sticky Bomb", allow_orb: true } }]);
      const desc = (await client.listTools()).tools.find((t) => t.name === "blast")?.description ?? "";
      for (const s of ["Ebonstone", "Crimstone", "Shadow Orb", "allow_orb", "allow_boss_summon", "hurt", "furniture", "radius", "protected_tile", "expectedDestroyed", "pots are fine"])
        expect(desc).toContain(s);
    });

    it("use_item's description doesn't offer explosives", async () => {
      const client = await setup(new FakeConn());
      const desc = (await client.listTools()).tools.find((t) => t.name === "use_item")?.description ?? "";
      expect(desc).toContain("blast");
    });

    it("loot_chest forwards x,y or nothing, rejects a lone coordinate", async () => {
      const conn = new FakeConn(() => ({ started: true, task: "loot_chest" }));
      const client = await setup(conn);
      expect((await call(client, "loot_chest", { x: 1, y: 2 })).isError).toBeFalsy();
      expect((await call(client, "loot_chest")).isError).toBeFalsy();
      const bad = await call(client, "loot_chest", { y: 2 });
      expect(bad.isError).toBe(true);
      expect(bad.content[0].text).toMatch(/^bad_params: give both x and y/);
      expect(conn.calls.map((c) => c.params)).toEqual([{ x: 1, y: 2 }, {}]);
    });

    it("explore_caves forwards stop_on, collect_pots and limits, and rejects unknown kinds", async () => {
      const conn = new FakeConn(() => ({ started: true, task: "explore_caves" }));
      const client = await setup(conn);
      const args = { radius: 60, max_seconds: 90, stop_on: ["life_crystal", "chest"], collect_pots: true, max_platforms: 10 };
      expect((await call(client, "explore_caves", args)).isError).toBeFalsy();
      expect((await call(client, "explore_caves", { stop_on: [] })).isError).toBeFalsy();
      expect((await call(client, "explore_caves", { stop_on: ["diamonds"] })).isError).toBe(true);
      expect((await call(client, "explore_caves", { radius: 500 })).isError).toBe(true);
      expect((await call(client, "explore_caves", { max_platforms: -1 })).isError).toBe(true);
      expect(conn.calls).toEqual([
        { method: "explore_caves", params: args },
        { method: "explore_caves", params: { stop_on: [] } },
      ]);
    });

    it("explore_caves describes frontiers, torches, lava, stop_on and the result", async () => {
      const client = await setup(new FakeConn());
      const tool = (await client.listTools()).tools.find((t) => t.name === "explore_caves");
      for (const s of ["unknown", "torches", "lava", "stop_on", "revealedTiles", "found", "stoppedBecause", "collect_pots",
        "surface layer", "tunnels", "tunnelled", "40 tiles", "descended", "lifeCrystals", "found a Life Crystal at (x,y)",
        "relocates", "relocations", "failedTunnels", "remembered across calls"])
        expect(tool?.description).toContain(s);
      expect(Object.keys((tool?.inputSchema as { properties: object }).properties).sort()).toEqual(
        ["avoid", "bias", "collect_pots", "direction", "ignore", "ignore_junk", "max_damage", "max_platforms", "max_seconds", "radius", "stop_on", "torches",
          "x_max", "x_min", "y_max", "y_min"],
      );
      for (const s of ["Steering", "legsToward", "progress", "inside the bounds", "default 0.7"]) expect(tool?.description).toContain(s);
    });

    it("explore_caves forwards direction, bias and bounds, and rejects bad ones", async () => {
      const conn = new FakeConn(() => ({ started: true, task: "explore_caves" }));
      const client = await setup(conn);
      const args = { direction: "right", bias: 0.9, x_min: 100, x_max: 900, y_min: 300, y_max: 800 };
      expect((await call(client, "explore_caves", args)).isError).toBeFalsy();
      expect((await call(client, "explore_caves", { direction: "east" })).isError).toBe(true);
      expect((await call(client, "explore_caves", { direction: "left", bias: 1.5 })).isError).toBe(true);
      expect((await call(client, "explore_caves", { x_min: 1.5 })).isError).toBe(true);
      expect(conn.calls).toEqual([{ method: "explore_caves", params: args }]);
    });

    it("wait_for_task passes loot and exploration results through", async () => {
      const result = { looted: [{ name: "Band of Regeneration", count: 1 }], left: [] };
      const conn = new FakeConn(() => ({ current: null, lastFinished: { name: "loot_chest", status: "succeeded", result } }));
      const client = await setup(conn);
      const res = JSON.parse((await call(client, "wait_for_task", { timeout_s: 1 })).content[0].text);
      expect(res.report.result).toEqual(result);
    });
  });

  describe("housing", () => {
    it("build_house forwards an explicit spot or nothing, and rejects a lone coordinate", async () => {
      const conn = new FakeConn(() => ({ started: true }));
      const client = await setup(conn);
      await call(client, "build_house", {});
      await call(client, "build_house", { x: 100, y: 250, width: 12, height: 6, door: "right" });
      const bad = await call(client, "build_house", { x: 100 });
      expect(bad.isError).toBe(true);
      expect(bad.content[0].text).toContain("both x and y");
      expect(conn.calls).toEqual([
        { method: "build_house", params: {} },
        { method: "build_house", params: { x: 100, y: 250, width: 12, height: 6, door: "right" } },
      ]);
    });

    it("build_house forwards place_bed and documents reruns, the inside work bench and fix suggestions", async () => {
      const conn = new FakeConn(() => ({ started: true }));
      const client = await setup(conn);
      await call(client, "build_house", { x: 100, y: 250, place_bed: true });
      expect(conn.calls).toEqual([{ method: "build_house", params: { x: 100, y: 250, place_bed: true } }]);
      expect((await call(client, "build_house", { place_bed: "yes" })).isError).toBe(true);
      const tool = (await client.listTools()).tools.find((t) => t.name === "build_house")!;
      for (const word of ["place_bed", "Reruns are safe", "on the new floor inside", "cheapest fix", "build_platforms {x1, x2, y", "chop_tree {x, y}", "replaced by a full block", "spawnSet"])
        expect(tool.description).toContain(word);
      expect(Object.keys((tool.inputSchema as { properties: object }).properties)).toContain("place_bed");
    });

    it("build_house validates size and door side before calling the mod", async () => {
      const conn = new FakeConn();
      const client = await setup(conn);
      expect((await call(client, "build_house", { height: 9 })).isError).toBe(true);
      expect((await call(client, "build_house", { width: 5 })).isError).toBe(true);
      expect((await call(client, "build_house", { door: "up" })).isError).toBe(true);
      expect(conn.calls).toEqual([]);
    });

    it("build_house passes missing_item through with the counts", async () => {
      const conn = new FakeConn(() => {
        throw new ModError("missing_item", "Missing: Wood x12 (chop trees)");
      });
      const client = await setup(conn);
      const res = await call(client, "build_house", {});
      expect(res.isError).toBe(true);
      expect(res.content[0].text).toContain("missing_item: Missing: Wood x12");
    });

    it("check_bridge is read-only, needs x1 and x2 (y optional) and forwards them", async () => {
      const conn = new FakeConn(() => ({ clear: false, blocked: true, summary: "BLOCKED at x2842" }));
      const client = await setup(conn);
      const tool = (await client.listTools()).tools.find((t) => t.name === "check_bridge")!;
      expect(tool.annotations?.readOnlyHint).toBe(true);
      for (const word of ["low_ceiling", "mine_area", "SEEN", "blocked", "doll"]) expect(tool.description).toContain(word);
      const res = await call(client, "check_bridge", { x1: 2682, x2: 4087, y: 2251 });
      expect(JSON.parse(res.content[0].text).blocked).toBe(true);
      await call(client, "check_bridge", { x1: 1, x2: 9 });
      expect((await call(client, "check_bridge", { x1: 3 })).isError).toBe(true);
      expect(conn.calls).toEqual([
        { method: "check_bridge", params: { x1: 2682, x2: 4087, y: 2251 } },
        { method: "check_bridge", params: { x1: 1, x2: 9 } },
      ]);
    });

    it("check_biome is read-only, takes x1,x2 together (y optional) and forwards them", async () => {
      const conn = new FakeConn(() => ({ here: { zoneJungle: false, jungleTiles: 108, threshold: 140 } }));
      const client = await setup(conn);
      const tool = (await client.listTools()).tools.find((t) => t.name === "check_biome")!;
      expect(tool.annotations?.readOnlyHint).toBe(true);
      for (const word of ["Mud", "140", "seen", "plant", "ENRAGED"]) expect(tool.description).toContain(word);
      const res = await call(client, "check_biome", { x1: 10, x2: 99, y: 700 });
      expect(JSON.parse(res.content[0].text).here.jungleTiles).toBe(108);
      await call(client, "check_biome", {});
      expect((await call(client, "check_biome", { x1: 3 })).isError).toBe(true);
      expect(conn.calls).toEqual([
        { method: "check_biome", params: { x1: 10, x2: 99, y: 700 } },
        { method: "check_biome", params: {} },
      ]);
    });

    it("get_metrics is read-only and forwards window/reset", async () => {
      const conn = new FakeConn(() => ({ window: "10m", flags: ["move_to: 22% of path ticks below half speed on flat ground"] }));
      const client = await setup(conn);
      const tool = (await client.listTools()).tools.find((t) => t.name === "get_metrics")!;
      expect(tool.annotations?.readOnlyHint).toBe(true);
      for (const word of ["flags", "uptimePct", "slowPct", "routeSwitches", "deadSwings", "10m", "reset"]) expect(tool.description).toContain(word);
      const res = await call(client, "get_metrics", { window: "10m", reset: true });
      expect(JSON.parse(res.content[0].text).flags[0]).toContain("half speed");
      await call(client, "get_metrics", {});
      expect((await call(client, "get_metrics", { window: "1h" })).isError).toBe(true);
      expect(conn.calls).toEqual([
        { method: "get_metrics", params: { window: "10m", reset: true } },
        { method: "get_metrics", params: {} },
      ]);
    });

    it("save_game forwards to the mod with no params", async () => {
      const conn = new FakeConn(() => ({ started: true, lastSave: { saving: true } }));
      const client = await setup(conn);
      const res = await call(client, "save_game", {});
      expect(JSON.parse(res.content[0].text).started).toBe(true);
      expect(conn.calls).toEqual([{ method: "save_game", params: {} }]);
    });

    it("plant starts a task, bounds the area and forwards spacing/max", async () => {
      const conn = new FakeConn();
      const client = await setup(conn);
      const tool = (await client.listTools()).tools.find((t) => t.name === "plant")!;
      expect(tool.annotations?.readOnlyHint).toBe(false);
      await call(client, "plant", { item: "Jungle Grass Seeds", x1: 0, y1: 0, x2: 40, y2: 25, spacing: 2 });
      expect((await call(client, "plant", { item: "Jungle Grass Seeds", x1: 0, y1: 0, x2: 300, y2: 5 })).isError).toBe(true);
      expect(conn.calls).toEqual([
        { method: "plant", params: { item: "Jungle Grass Seeds", x1: 0, y1: 0, x2: 40, y2: 25, spacing: 2 } },
      ]);
    });

    it("check_housing is read-only, takes x,y or nothing, and returns the verdict unchanged", async () => {
      const verdict = { housing: { valid: true, message: "This housing is suitable for a new resident." }, homeless: [] };
      const conn = new FakeConn(() => verdict);
      const client = await setup(conn);
      const tool = (await client.listTools()).tools.find((t) => t.name === "check_housing")!;
      expect(tool.annotations?.readOnlyHint).toBe(true);
      const res = await call(client, "check_housing", { x: 10, y: 20 });
      expect(JSON.parse(res.content[0].text)).toEqual(verdict);
      await call(client, "check_housing", {});
      expect((await call(client, "check_housing", { y: 3 })).isError).toBe(true);
      expect(conn.calls).toEqual([
        { method: "check_housing", params: { x: 10, y: 20 } },
        { method: "check_housing", params: {} },
      ]);
    });

    it("descriptions cover the bill of materials, the door exit, vanilla's verdict and NPC conditions", async () => {
      const client = await setup(new FakeConn());
      const tools = (await client.listTools()).tools;
      const build = tools.find((t) => t.name === "build_house")!.description!;
      for (const s of ["missing_item", "Work Bench", "door", "valid", "60 tiles"]) expect(build).toContain(s);
      const check = tools.find((t) => t.name === "check_housing")!.description!;
      for (const s of ["Merchant", "Nurse", "Life Crystal", "canMoveIn", "homeless"]) expect(check).toContain(s);
      expect(tools.find((t) => t.name === "get_state")!.description).toContain("housing");
    });
  });
});
