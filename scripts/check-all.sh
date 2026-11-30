#!/usr/bin/env bash
# All checks before a commit/push on feat/v1. Fails (exit 1) on any failed test, stale generated docs or a leftover
# merge-conflict marker (seen: a merge committed docs/FAST-DEV.md with markers, and a check chain only grepped a
# "Tests" line and pushed with a failing test).
# Usage: scripts/check-all.sh [--force] [--quick] [check-mod name, default main]
#   --quick: for iterating, not a merge gate: Core tests without the slowest classes (SLOW below: 19% of the tests,
#   81% of the test time; measured 53 s instead of 358 s with other agents' suites running). Records nothing.
#   A passing run records the checked content (a git tree of HEAD plus uncommitted changes) in
#   <git-common-dir>/check-all-ok/, shared by all worktrees. A later run on the same content (e.g. the merge of a branch
#   that already contains feat/v1: the merge tree equals the branch tip the agent checked) exits OK at once.
#   --force runs everything anyway.
set -uo pipefail
REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"; cd "$REPO"
export PATH="$HOME/.dotnet:$PATH"
FORCE=0 QUICK=0 NAME=main
for a in "$@"; do case "$a" in --force) FORCE=1 ;; --quick) QUICK=1 ;; *) NAME="$a" ;; esac; done
SLOW=(RealTerrainFuzzTests KingSlimeSimTests CrystalClimbTests ExploreSurfaceSimTests FollowerIntegrationTests TwinsSimTests
  FlowTransitionTests FullBudgetSearch_TypicalTerrain_IsFast ExhaustiveSearch_PlatformDenseWorld_IsBounded)
CORE_ARGS=()
if (( QUICK )); then f="$(printf 'FullyQualifiedName!~%s&' "${SLOW[@]}")"; CORE_ARGS=(--filter "${f%&}"); fi
source "$REPO/scripts/check-cache.sh"
fail() { echo "check-all: FAIL: $*" >&2; exit 1; }
T0=$SECONDS; STAGES=""
stage() { STAGES+=" $1=$((SECONDS - T0))s"; T0=$SECONDS; }

KEY="$(check_key)"
if (( ! FORCE && ! QUICK )) && [[ -n "$KEY" ]] && check_seen "$KEY"; then
  echo "check-all: OK (content ${KEY:0:12} already passed $(check_seen_info "$KEY"); --force reruns)"; exit 0
fi

markers="$(git grep -nE '^(<<<<<<< |>>>>>>> |=======$)' -- ':!*.png' ':!mcp-server/node_modules' 2>/dev/null | grep -v '^docs/.*:[0-9]*:=======$' || true)"
[[ -z "$markers" ]] || fail "merge-conflict markers:
$markers"
# Core: one retry of only the failed tests (a timing test can flake while game instances load the CPU; rerunning the
# whole suite cost 3-5 minutes under load).
out="$(dotnet test mod/Core.Tests "${CORE_ARGS[@]}" 2>&1)"; core="$(grep -E 'Passed!|Failed!' <<<"$out")"
if [[ "$core" != *"Failed:     0"* ]]; then
  mapfile -t failed < <(grep -oE '^\s*Failed [A-Za-z_][A-Za-z0-9_.]*' <<<"$out" | awk '{print $2}' | sort -u)
  echo "core: first run: $core; failed: ${failed[*]:-?}"
  if (( ${#failed[@]} >= 1 && ${#failed[@]} <= 3 )); then
    filter="$(printf 'FullyQualifiedName=%s|' "${failed[@]}")"
    core="$(dotnet test mod/Core.Tests --no-build --filter "${filter%|}" 2>&1 | grep -E 'Passed!|Failed!')"
    echo "core: retry of the failed tests: $core"
  fi
fi
echo "core: $core"; [[ "$core" == *"Failed:     0"* ]] || fail "Core tests"
stage core
( cd mcp-server && npm test >/tmp/check-all-mcp.$$.txt 2>&1 ); mcp_rc=$?
grep -E "Tests " /tmp/check-all-mcp.$$.txt | tail -1
(( mcp_rc == 0 )) && ! grep -q " failed" /tmp/check-all-mcp.$$.txt || fail "MCP tests"
rm -f /tmp/check-all-mcp.$$.txt
( cd mcp-server && npm run build >/dev/null 2>&1 ) || fail "MCP build"
( cd mcp-server && npm run docs -- --check >/dev/null 2>&1 ) || fail "generated docs are stale: cd mcp-server && npm run docs"
# One sentence per line in tool descriptions: two branches editing different sentences then merge cleanly (seen: 18
# merges conflicted on single description lines up to 8.6k characters long).
node scripts/split-long-strings.mjs --check mcp-server/src/tools.ts >/dev/null ||
  fail "long description lines: node scripts/split-long-strings.mjs mcp-server/src/tools.ts"
stage mcp
node --test scripts/engine-test/lib.test.mjs >/dev/null 2>&1 || fail "engine-test lib tests"
bash scripts/test-instance.sh >/dev/null 2>&1 || fail "test-instance.sh"
bash scripts/test-dev-reload.sh >/dev/null 2>&1 || fail "test-dev-reload.sh"
bash scripts/test-check-cache.sh >/dev/null 2>&1 || fail "test-check-cache.sh"
node --test scripts/split-long-strings.test.mjs >/dev/null 2>&1 || fail "split-long-strings tests"
stage scripts
scripts/check-mod.sh "$NAME" 2>&1 | grep -q "compile OK" || fail "mod compile"
stage modcompile
# Leftover background work (unbounded wait loops, old engine tests): reported, not a failure, so it is seen at
# every commit (seen: two agent wait loops polled a dead log for 9+ hours unnoticed).
scripts/stuck-check.sh --max-min 120 | sed 's/^/stuck-check: /' | grep -v "nothing running" >&2 || true
# Record the content only if nothing changed while the checks ran.
(( ! QUICK )) && [[ -n "$KEY" && "$(check_key)" == "$KEY" ]] && check_record "$KEY"
echo "check-all: stages:$STAGES"
if (( QUICK )); then echo "check-all: OK (quick: slow Core tests skipped; run without --quick before handing back)"; else echo "check-all: OK"; fi
