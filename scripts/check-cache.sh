#!/usr/bin/env bash
# Content keys for scripts/check-all.sh: a run that passed on exactly this content need not run again.
# The key is a git tree: HEAD plus every uncommitted change to tracked files plus untracked (not ignored) files under
# the checked folders (mod, mcp-server, scripts, docs). Untracked notes elsewhere (coordinator-todo.md in a worktree
# root) don't change it, so an agent's checked branch tip and the coordinator's merge with the same tree share a key.
# Stamps live in <git-common-dir>/check-all-ok/<key>, shared by all worktrees of the repository.
# Source it; CHECK_CACHE_DIR overrides the stamp folder (tests).

check_key() { # prints the key, or nothing outside a git checkout
  local idx; idx="$(mktemp)" || return 0
  (
    export GIT_INDEX_FILE="$idx"
    git read-tree HEAD 2>/dev/null || exit 0
    git add -u -- . 2>/dev/null
    local d; for d in mod mcp-server scripts docs; do [[ -d "$d" ]] && git add -A -- "$d" 2>/dev/null; done
    git write-tree 2>/dev/null
  )
  rm -f "$idx"
}

check_dir() { echo "${CHECK_CACHE_DIR:-$(git rev-parse --path-format=absolute --git-common-dir)/check-all-ok}"; }

check_seen() { [[ -n "$1" && -f "$(check_dir)/$1" ]]; }

check_seen_info() { cat "$(check_dir)/$1" 2>/dev/null; }

check_record() { # KEY: remembers a passing run (keeps the newest 200 stamps)
  local d; d="$(check_dir)"; mkdir -p "$d"
  echo "at $(date '+%F %T') in $(basename "$(git rev-parse --show-toplevel)")" >"$d/$1"
  ls -1t "$d" | tail -n +201 | while read -r f; do rm -f "$d/$f"; done
}
