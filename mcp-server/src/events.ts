import type { ModEvent } from "./connection.js";

/** At most this many events reach the LLM per tool result (summaries and must-keep events included). */
export const MAX_EVENTS = 25;
/** Up to this many hits are listed one by one; more are folded into one took_damage summary. */
export const DAMAGE_DETAIL_LIMIT = 3;
/** Up to this many plan_step events are listed one by one; more fold their succeeded steps into one summary. */
export const PLAN_STEP_DETAIL_LIMIT = 2;

/** Events that change what the LLM should do next: never folded or dropped by the cap. */
const MUST_KEEP = new Set(["control_changed", "task_finished", "player_died", "died", "respawned", "weapon_switch"]);

/** True for events that must reach the LLM however many others arrive (the mod emits deaths as `player_died`). */
export const isMustKeep = (e: ModEvent) => MUST_KEEP.has(e.event);

/**
 * Cap a raw event buffer at `max` entries by dropping the oldest droppable events first; must-keep events (deaths,
 * control changes, finished tasks) only go when nothing else is left to drop. Seen in play: a long wait under
 * auto-defend produced hundreds of reflex events and a plain oldest-first trim could push a death out.
 */
export function trimBuffer(events: ModEvent[], max: number): ModEvent[] {
  if (events.length <= max) return events;
  let excess = events.length - max;
  const out: ModEvent[] = [];
  for (const e of events) {
    if (excess > 0 && !isMustKeep(e)) {
      excess--;
      continue;
    }
    out.push(e);
  }
  return out.length > max ? out.slice(out.length - max) : out;
}

const isAutoDefend = (e: ModEvent) =>
  e.event === "reflex" && (e.kind === "auto_defend" || e.kind === "auto_defend_end");

/**
 * Shrink the raw event stream the mod sends between two tool calls into what an LLM needs.
 * Seen in play: one get_state carried ~100 events, nearly all auto-defend start/end pairs from a slime bouncing in
 * and out of reach.
 * - Auto-defend start/end events become one `{event:"reflex", kind:"auto_defend", engagements, targets}` summary
 *   (targets: name -> times engaged), at the position of the first one.
 * - More than DAMAGE_DETAIL_LIMIT took_damage events become one
 *   `{event:"took_damage", hits, total, sources, minLife, life, lifeMax}` summary at the first hit's position.
 * - Several auto_trash reflex events become one `{event:"reflex", kind:"auto_trash", trashed: {name: {times, items}}}`.
 * - Several auto_pickup_skip reflex events become one `{event:"reflex", kind:"auto_pickup_skip", skips, items: {name: times}}`.
 * - More than PLAN_STEP_DETAIL_LIMIT plan_step events: the succeeded ones become one
 *   `{event:"plan_step", plan, steps: [numbers], status:"succeeded"}` (no reasons: the plan view in the same reply has
 *   them); other statuses stay as they are. Seen in real play: coin notes in every step's reason made a run_plan
 *   reply ~2.5k tokens.
 * - inventory_full events: one per item, the latest one with `times` when it came more than once.
 * - task_finished events lose their `result` payload (e.g. a whole shop list): wait_for_task / get_task already
 *   return it in the report, so it was sent twice.
 * - Everything else is kept in order. Then, past MAX_EVENTS, the oldest events not in MUST_KEEP are dropped and an
 *   `{event:"omitted", count}` marker leads the list.
 */
export function compactEvents(events: ModEvent[]): ModEvent[] {
  if (events.length === 0) return events;

  const out: ModEvent[] = [];
  let defend: { event: string; kind: string; engagements: number; targets: Record<string, number> } | null = null;
  const hits = events.filter((e) => e.event === "took_damage");
  const foldDamage = hits.length > DAMAGE_DETAIL_LIMIT;
  let damagePlaced = false;

  const trashes = events.filter(isAutoTrash);
  const foldTrash = trashes.length > 1;
  let trashPlaced = false;

  const skips = events.filter(isPickupSkip);
  const foldSkips = skips.length > 1;
  let skipsPlaced = false;

  const okSteps = events.filter(isOkStep);
  const foldSteps = events.filter((e) => e.event === "plan_step").length > PLAN_STEP_DETAIL_LIMIT && okSteps.length > 1;
  let stepsPlaced = false;

  // inventory_full: one entry per item (the latest, with times when repeated), at the position of the first.
  const fullByItem = new Map<unknown, ModEvent>();

  for (const e of events) {
    if (e.event === "inventory_full") {
      const prev = fullByItem.get(e.item);
      if (prev) {
        Object.assign(prev, e, { times: (typeof prev.times === "number" ? prev.times : 1) + 1 });
      } else {
        const copy = { ...e };
        fullByItem.set(e.item, copy);
        out.push(copy);
      }
      continue;
    }
    if (isPickupSkip(e) && foldSkips) {
      if (!skipsPlaced) {
        skipsPlaced = true;
        const items: Record<string, number> = {};
        for (const k of skips) {
          const name = typeof k.item === "string" ? k.item : "unknown";
          items[name] = (items[name] ?? 0) + 1;
        }
        out.push({ event: "reflex", kind: "auto_pickup_skip", skips: skips.length, items });
      }
      continue;
    }
    if (isOkStep(e) && foldSteps) {
      if (!stepsPlaced) {
        stepsPlaced = true;
        out.push({ event: "plan_step", plan: e.plan, steps: okSteps.map((k) => k.step), status: "succeeded" });
      }
      continue;
    }
    if (isAutoTrash(e) && foldTrash) {
      if (!trashPlaced) {
        trashPlaced = true;
        out.push(trashSummary(trashes));
      }
      continue;
    }
    if (isAutoDefend(e)) {
      if (!defend) {
        defend = { event: "reflex", kind: "auto_defend", engagements: 0, targets: {} };
        out.push(defend);
      }
      if (e.kind === "auto_defend") {
        defend.engagements++;
        const name = typeof e.name === "string" ? e.name : "unknown";
        defend.targets[name] = (defend.targets[name] ?? 0) + 1;
      }
      continue;
    }
    if (e.event === "took_damage" && foldDamage) {
      if (!damagePlaced) {
        damagePlaced = true;
        out.push(damageSummary(hits));
      }
      continue;
    }
    if (e.event === "task_finished" && "result" in e) {
      const { result: _dropped, ...rest } = e;
      out.push(rest as ModEvent);
      continue;
    }
    out.push(e);
  }

  if (out.length <= MAX_EVENTS) return out;

  // Drop the oldest droppable events until the list (plus the marker) fits.
  let excess = out.length + 1 - MAX_EVENTS;
  const kept: ModEvent[] = [];
  let omitted = 0;
  for (const e of out) {
    if (excess > 0 && !MUST_KEEP.has(e.event)) {
      excess--;
      omitted++;
      continue;
    }
    kept.push(e);
  }
  return omitted > 0 ? [{ event: "omitted", count: omitted, note: "older events dropped" }, ...kept] : kept;
}

const isPickupSkip = (e: ModEvent) => e.event === "reflex" && e.kind === "auto_pickup_skip";
const isOkStep = (e: ModEvent) => e.event === "plan_step" && e.status === "succeeded";

const isAutoTrash = (e: ModEvent) => e.event === "reflex" && e.kind === "auto_trash";

/** Several auto_trash reflex events -> one `{event:"reflex", kind:"auto_trash", trashed: {name: {times, items}}}`
 * (the mod already reports repeats of one item at most every 25th time, with times/windowItems counts). */
function trashSummary(trashes: ModEvent[]): ModEvent {
  const trashed: Record<string, { times: number; items: number }> = {};
  for (const t of trashes) {
    const name = typeof t.trashed === "string" ? t.trashed : "unknown";
    const cur = (trashed[name] ??= { times: 0, items: 0 });
    // A repeat report carries the window's running totals: take them instead of adding up.
    if (typeof t.times === "number" && typeof t.windowItems === "number") {
      cur.times = Math.max(cur.times + 1, t.times);
      cur.items = Math.max(cur.items + (typeof t.count === "number" ? t.count : 0), t.windowItems);
    } else {
      cur.times++;
      cur.items += typeof t.count === "number" ? t.count : 0;
    }
  }
  return { event: "reflex", kind: "auto_trash", trashed };
}

function damageSummary(hits: ModEvent[]): ModEvent {
  const sources: Record<string, number> = {};
  let total = 0;
  let minLife = Infinity;
  for (const h of hits) {
    const amount = typeof h.amount === "number" ? h.amount : 0;
    total += amount;
    const src = typeof h.source === "string" ? h.source : "unknown";
    sources[src] = (sources[src] ?? 0) + amount;
    if (typeof h.life === "number") minLife = Math.min(minLife, h.life);
  }
  const last = hits[hits.length - 1];
  const summary: ModEvent = { event: "took_damage", hits: hits.length, total, sources };
  if (Number.isFinite(minLife)) summary.minLife = minLife;
  if (typeof last.life === "number") summary.life = last.life;
  if (typeof last.lifeMax === "number") summary.lifeMax = last.lifeMax;
  return summary;
}
