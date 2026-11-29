#!/usr/bin/env bash
# All checks before a commit/push on feat/v1. Fails (exit 1) on any failed test, stale generated docs or a leftover
# merge-conflict marker (seen: a merge committed docs/FAST-DEV.md with markers, and a check chain only grepped a
# "Tests" line and pushed with a failing test). Usage: scripts/check-all.sh [check-mod name, default main]
set -uo pipefail
REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"; cd "$REPO"
export PATH="$HOME/.dotnet:$PATH"
fail() { echo "check-all: FAIL: $*" >&2; exit 1; }
markers="$(git grep -nE '^(<<<<<<< |>>>>>>> |=======$)' -- ':!*.png' ':!mcp-server/node_modules' 2>/dev/null | grep -v '^docs/.*:[0-9]*:=======$' || true)"
[[ -z "$markers" ]] || fail "merge-conflict markers:
$markers"
core=""
for attempt in 1 2; do   # one retry: a timing test can flake while game instances load the CPU
  core="$(dotnet test mod/Core.Tests 2>&1 | grep -E 'Passed!|Failed!')"
  [[ "$core" == *"Failed:     0"* ]] && break
done
echo "core: $core"; [[ "$core" == *"Failed:     0"* ]] || fail "Core tests"
( cd mcp-server && npm test >/tmp/check-all-mcp.txt 2>&1 ); mcp_rc=$?
grep -E "Tests " /tmp/check-all-mcp.txt | tail -1
(( mcp_rc == 0 )) && ! grep -q " failed" /tmp/check-all-mcp.txt || fail "MCP tests"
( cd mcp-server && npm run build >/dev/null 2>&1 ) || fail "MCP build"
( cd mcp-server && npm run docs -- --check >/dev/null 2>&1 ) || fail "generated docs are stale: cd mcp-server && npm run docs"
node --test scripts/engine-test/lib.test.mjs >/dev/null 2>&1 || fail "engine-test lib tests"
bash scripts/test-instance.sh >/dev/null 2>&1 || fail "test-instance.sh"
bash scripts/test-dev-reload.sh >/dev/null 2>&1 || fail "test-dev-reload.sh"
scripts/check-mod.sh "${1:-main}" 2>&1 | grep -q "compile OK" || fail "mod compile"
# Leftover background work (unbounded wait loops, old engine tests): reported, not a failure, so it is seen at
# every commit (seen: two agent wait loops polled a dead log for 9+ hours unnoticed).
scripts/stuck-check.sh --max-min 120 | sed 's/^/stuck-check: /' | grep -v "nothing running" >&2 || true
echo "check-all: OK"
