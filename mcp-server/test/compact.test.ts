import { describe, expect, it } from "vitest";
import { compactPlans, isPlanView, PlanMemory, stepLine, withoutDrops } from "../src/compact.js";

/** A 12-step plan view as the mod sends it, k steps done and step k+1 running. */
function view(k: number, version = 1) {
  const steps = Array.from({ length: 12 }, (_, i) => ({
    step: i + 1,
    method: i % 3 === 0 ? "move_to" : i % 3 === 1 ? "mine_vein" : "craft",
    status: i < k ? "done" : i === k ? "running" : "pending",
    kind: i <= k ? "task" : null,
    reason: i < k ? `finished step ${i + 1}: walked 34 tiles, 2 replans, auto-picked up: Iron Ore x3` : null,
    result: i < k ? { mined: 7, ore: "Iron Ore", pickedUp: [{ name: "Iron Ore", stack: 7 }], damageTaken: 0, life: 380, lifeMax: 400 } : null,
    seconds: i < k ? 4.2 + i : null,
    when: null,
    onGuardFail: null,
    onFail: null,
    at: i <= k ? i * 5 : null,
  }));
  return { name: "iron trip", version, state: k >= 12 ? "succeeded" : "running", current: Math.min(k + 1, 12), total: 12, done: k, steps,
    stopOn: ["life_below:0.4"], pauseOn: [], stoppedBy: null, pausedBy: null, failedStep: null, seconds: k * 5, onRespawn: null, skipped: null, id: 123456 };
}

describe("compact plan views", () => {
  it("keeps the drop line only on the last finished step", () => {
    const drops = "drops left: 3 within 12 tiles, top Silver Coin x40 (40 s) at (7206,291), Lens x2 (2 s) at (7208,292); 2 auto-pickup skips";
    expect(withoutDrops(drops)).toBeNull();
    expect(withoutDrops(`arrived; ${drops}`)).toBe("arrived");
    expect(withoutDrops("left behind: Lens (2 s) at (1,2) 3 tiles — pick_up_items {items: [names or ids]} if worth it")).toBeNull();
    const v = view(4);
    for (const st of v.steps) if (st.reason) st.reason = `walked; ${drops}`;
    const out = (compactPlans({ report: { result: v } }, new PlanMemory()) as { report: { result: { steps: string[] } } }).report.result.steps;
    expect(out[0]).toBe("1 done move_to 4.2s: walked");
    expect(out[3]).toContain("drops left: 3");
  });

  it("recognizes plan views and writes one line per step", () => {
    expect(isPlanView(view(0))).toBe(true);
    expect(isPlanView({ steps: [], version: 1 })).toBe(false);
    expect(stepLine({ step: 3, method: "mine", status: "done", reason: "x".repeat(300), seconds: 4.2 })).toHaveLength("3 done mine 4.2s: ".length + 100);
  });

  it("lists only the steps that changed since the last view of the plan; results only when newly finished or failed", () => {
    const m = new PlanMemory();
    const first = compactPlans({ report: { name: "run_plan", status: "running", result: view(2) } }, m) as { report: { result: Record<string, unknown> } };
    const r1 = first.report.result;
    expect(r1.steps).toHaveLength(12);
    expect(r1.results).toEqual({ 2: view(2).steps[1].result });
    expect(r1.pauseOn).toBeUndefined(); // empty / null fields dropped
    expect(r1.stopOn).toEqual(["life_below:0.4"]);
    const r2 = (compactPlans({ report: { result: view(3) } }, m) as { report: { result: Record<string, unknown> } }).report.result;
    expect(r2.steps).toEqual([stepLine(view(3).steps[2]), "4 running move_to"]);
    expect(r2.unchangedSteps).toBe(10);
    expect(Object.keys(r2.results as object)).toEqual(["3"]);
    const r3 = (compactPlans({ plan: view(3) }, m) as { plan: Record<string, unknown> }).plan;
    expect(r3.steps).toEqual([]);
    expect(r3.results).toBeUndefined(); // already shown
    const failed = view(4);
    failed.steps[4] = { ...failed.steps[4], status: "failed", reason: "stuck", result: { why: "stuck" }, seconds: 20 } as never;
    const r4 = (compactPlans({ plan: failed }, m) as { plan: Record<string, unknown> }).plan;
    expect(Object.keys(r4.results as object)).toEqual(["5"]); // the failed step is also the last finished one
    expect(compactPlans({ plan: view(5) }, m, true)).toEqual({ plan: view(5) }); // verbose: untouched
  });

  it("bytes per wake for a 12-step plan: full view vs compact (step_done wakes)", () => {
    const m = new PlanMemory();
    let full = 0, compact = 0;
    for (let k = 1; k <= 12; k++) {
      const reply = { timed_out: false, woke: "step_done", plan_running: k < 12, report: { name: "run_plan", status: k < 12 ? "running" : "succeeded", result: view(k) } };
      full += JSON.stringify(reply).length;
      compact += JSON.stringify(compactPlans(reply, m)).length;
    }
    console.log(`12-step plan, 12 wakes: full ${Math.round(full / 12)} bytes/wake, compact ${Math.round(compact / 12)} bytes/wake`);
    expect(compact * 4).toBeLessThan(full);
  });
});
