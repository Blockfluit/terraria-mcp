/**
 * Compact plan views. Seen in real play: "tool outputs from long run_plans were eating my context" and "run_plan
 * wait_for_task reports repeat every step each time". Every plan view in a reply (wait_for_task's report, get_plan,
 * edit_plan's view, run_plan's report, get_task, observe) is shortened unless the call says verbose: true:
 * - each step becomes one line "3 done mine 4.2s: <reason clipped>" (status, method, seconds, short reason);
 * - only steps that changed since this session last showed that plan are listed (unchangedSteps counts the rest);
 * - step results only for the last finished step and failed ones, when they are new (results: {"<step>": result});
 * - the drop line a step's reason ends with ("drops left: 5 within 12 tiles, top …; 3 auto-pickup skips") only on the
 *   last finished step: seen in real play, coin notes repeated in every step made a run_plan reply ~2.5k tokens.
 * The server remembers what it showed per plan (by its id, the tick it began) for the session it serves.
 */

type Json = Record<string, unknown>;

interface StepView {
  step: number;
  method: string;
  status: string;
  reason?: string | null;
  result?: unknown;
  seconds?: number | null;
}

const REASON_MAX = 100;

const clip = (s: string, n: number) => (s.length <= n ? s : s.slice(0, n - 3) + "...");

/** A plan view from the mod: {name, version, state, total, steps: [...]}. */
export function isPlanView(v: unknown): v is Json & { steps: StepView[] } {
  if (!v || typeof v !== "object" || Array.isArray(v)) return false;
  const o = v as Json;
  return Array.isArray(o.steps) && typeof o.version === "number" && typeof o.total === "number" && "state" in o;
}

export function stepLine(s: StepView): string {
  const secs = typeof s.seconds === "number" ? ` ${s.seconds}s` : "";
  const why = s.reason ? `: ${clip(String(s.reason), REASON_MAX)}` : "";
  return `${s.step} ${s.status} ${s.method}${secs}${why}`;
}

const FINISHED = new Set(["done", "failed", "skipped", "stopped"]);

/** Parts of a step reason about drops lying around (the mod's step drop line and the older full notes). */
const DROP_PART = /^(drops left: |left behind: |\d+ auto-pickup skips?$)/;

/** The reason without its drop parts (null when nothing else is left). */
export function withoutDrops(reason: string | null | undefined): string | null {
  if (!reason) return null;
  const kept = reason.split("; ").filter((p) => !DROP_PART.test(p));
  return kept.length ? kept.join("; ") : null;
}

/** What the session has shown: per plan key, each step's line. Only the latest few plans are kept. */
export class PlanMemory {
  private plans = new Map<string, Map<number, string>>();

  /** The compact view, remembering its lines as shown. */
  compact(view: Json & { steps: StepView[] }): Json {
    const key = `${view.id ?? view.name}`;
    let shown = this.plans.get(key);
    if (!shown) {
      shown = new Map();
      this.plans.set(key, shown);
      while (this.plans.size > 4) this.plans.delete(this.plans.keys().next().value as string);
    }
    const lines: string[] = [];
    const changed = new Set<number>();
    let unchanged = 0;
    const lastDone = view.steps.filter((s) => FINISHED.has(s.status)).at(-1);
    for (const s of view.steps) {
      const line = stepLine(s === lastDone ? s : { ...s, reason: withoutDrops(s.reason) });
      if (shown.get(s.step) === line) unchanged++;
      else {
        lines.push(line);
        changed.add(s.step);
      }
      shown.set(s.step, line);
    }
    for (const k of [...shown.keys()]) if (k > view.steps.length) shown.delete(k); // steps removed by an edit
    const results: Json = {};
    const finished = view.steps.filter((s) => FINISHED.has(s.status));
    const last = finished.at(-1);
    for (const s of view.steps)
      if ((s === last || s.status === "failed") && changed.has(s.step) && s.result !== undefined && s.result !== null) results[String(s.step)] = s.result;
    const out: Json = {};
    for (const [k, v] of Object.entries(view)) {
      if (k === "steps") continue;
      if (v === null || (Array.isArray(v) && v.length === 0)) continue; // empty stopOn / pauseOn, null stoppedBy ...
      out[k] = v;
    }
    out.steps = lines;
    if (unchanged) out.unchangedSteps = unchanged;
    if (Object.keys(results).length) out.results = results;
    return out;
  }
}

/** Replace every plan view inside a reply by its compact form (no-op when verbose). */
export function compactPlans(value: unknown, memory: PlanMemory, verbose = false): unknown {
  if (verbose) return value;
  const walk = (v: unknown, depth: number): unknown => {
    if (depth > 6 || !v || typeof v !== "object") return v;
    if (Array.isArray(v)) return v.map((x) => walk(x, depth + 1));
    if (isPlanView(v)) return memory.compact(v);
    const out: Json = {};
    for (const [k, x] of Object.entries(v as Json)) out[k] = walk(x, depth + 1);
    return out;
  };
  return walk(value, 0);
}
