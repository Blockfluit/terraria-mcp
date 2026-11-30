#!/usr/bin/env bash
# Tests scripts/check-cache.sh in a throwaway git repository (no game, no dotnet).
set -uo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "$HERE/check-cache.sh"
fail=0
t() { [[ "$2" == "$3" ]] || { echo "FAIL: $1: got '$2', want '$3'"; fail=1; }; }
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
cd "$tmp" && git init -q repo && cd repo
git config user.email t@t && git config user.name t
mkdir -p mod scripts && echo a >mod/a.cs && echo s >scripts/s.sh && echo n >README.md
git add -A && git commit -qm init
export CHECK_CACHE_DIR="$tmp/stamps"

k0="$(check_key)"
t "clean key = HEAD tree" "$k0" "$(git rev-parse 'HEAD^{tree}')"
t "not seen yet" "$(check_seen "$k0" && echo y || echo n)" n
check_record "$k0"
t "seen after record" "$(check_seen "$k0" && echo y || echo n)" y

echo note >coordinator-todo.md   # untracked note in the root: same content key
t "root untracked note ignored" "$(check_key)" "$k0"

echo b >mod/a.cs                 # uncommitted change to a tracked file: new key
k1="$(check_key)"; [[ "$k1" != "$k0" ]] || { echo "FAIL: tracked change must change the key"; fail=1; }
git checkout -q mod/a.cs
echo x >mod/new.cs               # untracked file in a checked folder: new key
[[ "$(check_key)" != "$k0" ]] || { echo "FAIL: untracked mod file must change the key"; fail=1; }
rm mod/new.cs
t "back to the checked content" "$(check_key)" "$k0"
t "real index untouched" "$(git status --porcelain)" "?? coordinator-todo.md"

git checkout -q -b wt/x && echo c >mod/c.cs && git add -A && git commit -qm c
kb="$(check_key)"; check_record "$kb"
git checkout -q - && git merge -q --no-ff wt/x -m merge
t "merge tree equal to the checked branch tip is seen" "$(check_seen "$(check_key)" && echo y || echo n)" y
t "empty key is never seen" "$(check_seen "" && echo y || echo n)" n

(( fail == 0 )) && echo "test-check-cache: OK"
exit $fail
