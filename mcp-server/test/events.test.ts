import { describe, expect, it } from "vitest";
import { compactEvents, MAX_EVENTS, trimBuffer } from "../src/events.js";
import type { ModEvent } from "../src/connection.js";

const defend = (name: string): ModEvent => ({ event: "reflex", kind: "auto_defend", target: 1, name, paused: null });
const defendEnd: ModEvent = { event: "reflex", kind: "auto_defend_end", resumed: null };
const hit = (amount: number, source: string, life: number): ModEvent => ({
  event: "took_damage",
  amount,
  source,
  life,
  lifeMax: 100,
});

describe("compactEvents", () => {
  it("keeps one inventory_full event per item, the latest with times", () => {
    const full = (item: string, x: number): ModEvent => ({ event: "inventory_full", item, x, y: 5 });
    const evs = [full("Golden Clock", 1), full("Cutlass", 2), full("Golden Clock", 3), full("Golden Clock", 4)];
    expect(compactEvents(evs)).toEqual([{ event: "inventory_full", item: "Golden Clock", x: 4, y: 5, times: 3 }, full("Cutlass", 2)]);
  });

  it("passes small streams through unchanged", () => {
    const evs = [hit(5, "Zombie", 95), { event: "task_finished", name: "mine", status: "succeeded" }];
    expect(compactEvents(evs)).toEqual(evs);
  });

  it("folds auto-defend start/end flapping into one summary at the first position", () => {
    const evs: ModEvent[] = [{ event: "task_finished", name: "mine" }];
    for (let i = 0; i < 30; i++) evs.push(defend(i % 3 === 0 ? "Flying Fish" : "Umbrella Slime"), defendEnd);
    const out = compactEvents(evs);
    expect(out).toEqual([
      { event: "task_finished", name: "mine" },
      { event: "reflex", kind: "auto_defend", engagements: 30, targets: { "Flying Fish": 10, "Umbrella Slime": 20 } },
    ]);
  });

  it("folds a flood of auto_trash reflexes into one count per item", () => {
    const t = (name: string, count: number, extra: Record<string, unknown> = {}): ModEvent => ({ event: "reflex", kind: "auto_trash", trashed: name, count, ...extra });
    const evs: ModEvent[] = [t("Dirt Block", 999), t("Mud Block", 40), hit(5, "Zombie", 95), t("Dirt Block", 30, { times: 25, windowItems: 2000 })];
    const out = compactEvents(evs);
    expect(out).toHaveLength(2);
    expect(out[0]).toEqual({ event: "reflex", kind: "auto_trash", trashed: { "Dirt Block": { times: 25, items: 2000 }, "Mud Block": { times: 1, items: 40 } } });
    expect(compactEvents([t("Dirt Block", 5)])).toEqual([t("Dirt Block", 5)]);
  });

  it("keeps quick_heal reflexes", () => {
    const heal = { event: "reflex", kind: "quick_heal", item: "Mushroom", lifeBefore: 45, life: 60 };
    expect(compactEvents([defend("Slime"), heal, defendEnd])).toContainEqual(heal);
  });

  it("lists up to 3 hits, folds more into a summary", () => {
    expect(compactEvents([hit(5, "A", 95), hit(5, "A", 90), hit(5, "B", 85)])).toHaveLength(3);
    const out = compactEvents([hit(10, "Fish", 90), hit(8, "Fish", 82), hit(9, "Slime", 73), hit(9, "Fish", 64)]);
    expect(out).toEqual([
      { event: "took_damage", hits: 4, total: 36, sources: { Fish: 27, Slime: 9 }, minLife: 64, life: 64, lifeMax: 100 },
    ]);
  });

  it("caps the list but never drops control or task events", () => {
    const evs: ModEvent[] = [{ event: "control_changed", driver: "ai", reason: "hotkey" }];
    for (let i = 0; i < 60; i++) evs.push({ event: "picked_up", item: `thing${i}` });
    evs.push({ event: "task_finished", name: "explore" });
    const out = compactEvents(evs);
    expect(out).toHaveLength(MAX_EVENTS);
    expect(out[0]).toMatchObject({ event: "omitted" });
    expect(out).toContainEqual({ event: "control_changed", driver: "ai", reason: "hotkey" });
    expect(out[out.length - 1]).toEqual({ event: "task_finished", name: "explore" });
    expect(out[out.length - 2]).toEqual({ event: "picked_up", item: "thing59" }); // newest kept
  });

  it("never drops weapon_switch events (the LLM chose that weapon)", () => {
    const sw = { event: "weapon_switch", by: "attack", from: "Wooden Bow", to: "Copper Shortsword", message: "attack: Wooden Bow unusable (out of ammo), switched to Copper Shortsword" };
    const evs: ModEvent[] = [sw];
    for (let i = 0; i < 60; i++) evs.push({ event: "picked_up", item: `thing${i}` });
    expect(compactEvents(evs)).toContainEqual(sw);
  });

  it("folds auto-pickup skips into one count per item and succeeded plan steps into one list", () => {
    const skip = (item: string): ModEvent => ({ event: "reflex", kind: "auto_pickup_skip", item, x: 1, y: 2, why: "detour ~2 s > max_detour_s 0.5" });
    const step = (n: number, status = "succeeded"): ModEvent => ({ event: "plan_step", plan: "ten", step: n, of: 4, method: "move_to", status, reason: "drops left: 3" });
    const out = compactEvents([skip("Silver Coin x40"), step(1), skip("Silver Coin x40"), skip("Gold Coin x3"), step(2), step(3), step(4, "failed")]);
    expect(out).toEqual([
      { event: "reflex", kind: "auto_pickup_skip", skips: 3, items: { "Silver Coin x40": 2, "Gold Coin x3": 1 } },
      { event: "plan_step", plan: "ten", steps: [1, 2, 3], status: "succeeded" },
      step(4, "failed"),
    ]);
    // Two steps or a single skip stay as they are.
    expect(compactEvents([step(1), step(2)])).toEqual([step(1), step(2)]);
    expect(compactEvents([skip("Lens")])).toEqual([skip("Lens")]);
  });

  it("drops the result payload from task_finished (the report carries it)", () => {
    const evs = [{ event: "task_finished", name: "talk_to_npc", status: "succeeded", result: { chat: "hi" } }];
    expect(compactEvents(evs)).toEqual([{ event: "task_finished", name: "talk_to_npc", status: "succeeded" }]);
  });
});

describe("trimBuffer", () => {
  it("keeps a death that a plain oldest-first trim would drop", () => {
    const death: ModEvent = { event: "player_died", text: "Bot was slain by a Zombie", killer: "Zombie", x: 1, y: 2 };
    const evs: ModEvent[] = [death];
    for (let i = 0; i < 50; i++) evs.push(defend("Zombie"));
    const out = trimBuffer(evs, 10);
    expect(out).toHaveLength(10);
    expect(out[0]).toEqual(death);
    expect(compactEvents(out)[0]).toEqual(death);
  });

  it("returns short buffers unchanged and caps a buffer of only must-keep events", () => {
    const evs: ModEvent[] = [hit(1, "Zombie", 99)];
    expect(trimBuffer(evs, 10)).toBe(evs);
    const deaths: ModEvent[] = Array.from({ length: 5 }, (_, i) => ({ event: "player_died", n: i }));
    expect(trimBuffer(deaths, 3).map((e) => e.n)).toEqual([2, 3, 4]);
  });
});
