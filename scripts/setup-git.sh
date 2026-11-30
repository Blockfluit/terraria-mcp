#!/usr/bin/env bash
# One-time git setup for this clone (all worktrees share it): merge drivers named in .gitattributes.
#   mcpdocs: docs/MCP-tools.md is generated; a merge keeps our side (exit 0 = merged) and `npm run docs` regenerates it.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
git config merge.mcpdocs.name "generated MCP tool docs: keep ours, then npm run docs"
git config merge.mcpdocs.driver true
echo "setup-git: merge driver mcpdocs defined"
