// Bytes the playing LLM gets for a run_plan {wait_s} reply, measured from an engine-test trace (ENGINE_TRACE=<dir>):
// the plan's final report through the MCP server's compact plan view plus the events after the run_plan step through
// its event compaction, as the MCP server would send them in one tool result.
// Usage (from the repo root): npx --prefix mcp-server tsx scripts/engine-test/plan-report-bytes.mjs <trace.json>...
import fs from "node:fs";
import { PlanMemory, compactPlans } from "../../mcp-server/src/compact.ts";
import { compactEvents } from "../../mcp-server/src/events.ts";

for (const file of process.argv.slice(2)) {
  const t = JSON.parse(fs.readFileSync(file, "utf8"));
  const at = t.events.findIndex((e) => e.event === "step" && e.method === "run_plan");
  const events = t.events.slice(at + 1).filter((e) => e.event !== "step").map(({ wall: _w, ...e }) => e);
  const raw = JSON.stringify({ timed_out: false, report: t.report, events });
  const compact = JSON.stringify({ ...compactPlans({ timed_out: false, report: t.report }, new PlanMemory()), events: compactEvents(events) });
  const kinds = {};
  for (const e of compactEvents(events)) kinds[e.kind ? `${e.event}:${e.kind}` : e.event] = (kinds[e.kind ? `${e.event}:${e.kind}` : e.event] ?? 0) + 1;
  console.log(`${file.split("/").pop()}: raw ${raw.length} B, compact reply ${compact.length} B (~${Math.round(compact.length / 4)} tokens); events ${JSON.stringify(kinds)}`);
  if (process.env.SHOW) console.log(compact);
}
