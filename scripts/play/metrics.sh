#!/usr/bin/env bash
# Play metrics (get_metrics): the bot's own efficiency flags and a per-kind table. Read-only and fair (only the bot's
# own behaviour), so it works on instance 0 too.
# Usage: scripts/play/metrics.sh [port] [10m|session] [--reset]      (port default TERRARIA_PORT, else 7878)
set -uo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
port="${1:-${TERRARIA_PORT:-7878}}"; window="${2:-session}"; reset=false
[[ "${3:-}" == "--reset" || "${2:-}" == "--reset" ]] && reset=true
[[ "$window" == "--reset" ]] && window=session
out="$(timeout 60 node "$HERE/call.mjs" --port "$port" get_metrics "{\"window\":\"$window\",\"reset\":$reset}" | grep '^RESULT ' | head -1)"
[[ -n "$out" ]] || { echo "metrics: no reply from port $port"; exit 2; }
printf '%s\n' "${out#RESULT }" | node -e '
let s = ""; process.stdin.on("data", (d) => (s += d)).on("end", () => {
  const r = JSON.parse(s);
  if (r.code) { console.log(`metrics: ${r.code}: ${r.message}`); process.exit(2); }
  console.log(`window ${r.window}: ${r.gameSeconds} s of play, ${r.wallSeconds} s wall under AI control`);
  console.log(r.flags.length ? "FLAGS:\n" + r.flags.map((f) => "  - " + f).join("\n") : "FLAGS: none");
  const cols = [["kind", null], ["s", "seconds"], ["path", "pathTicks"], ["slow%", "slowPct"], ["stops", "stops"], ["web", "webTicks"],
    ["replan", "replans"], ["switch", "routeSwitches"], ["osc", "oscillations"], ["walk/rt", "walkPerRoute"], ["hittable", "hittableTicks"],
    ["upt%", "uptimePct"], ["dodges", "dodges"], ["dNoAtk%", "dodgeNoAttackPct"], ["dHit", "dodgeHits"], ["hits", "hits"], ["dmg", "damage"],
    ["kills", "kills"], ["swings", "toolSwings"], ["dead", "deadSwings"], ["still%", "stillPct"], ["stuck", "stuckCancels"],
    ["drops", "droppedFull"], ["left", "leftBehind"], ["fail", "failed"]];
  const rows = Object.entries(r.kinds).sort((a, b) => (b[1].ticks ?? 0) - (a[1].ticks ?? 0)).map(([k, v]) => [k, v]);
  rows.push(["TOTAL", r.total]);
  const used = cols.filter(([, f]) => !f || rows.some(([, v]) => v[f]));
  const cells = rows.map(([k, v]) => used.map(([, f]) => (f ? String(v[f] ?? "") : k)));
  const head = used.map(([h]) => h);
  const w = head.map((h, i) => Math.max(h.length, ...cells.map((c) => c[i].length)));
  const line = (c) => c.map((x, i) => (i === 0 ? x.padEnd(w[i]) : x.padStart(w[i]))).join("  ");
  console.log(line(head));
  for (const c of cells) console.log(line(c));
  if (r.deaths.length) console.log("deaths: " + r.deaths.join("; "));
});'
