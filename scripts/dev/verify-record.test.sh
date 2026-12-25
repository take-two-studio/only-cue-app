#!/bin/bash
# Tests for verify-record.sh and .githooks/pre-push (#865).
#
# Each case runs against a throwaway repository, so nothing here reads or
# writes this checkout's own records. Plain bash 3.2, no framework.
#
#     scripts/dev/verify-record.test.sh

set -uo pipefail

repo_root="$(cd "$(dirname "$0")/../.." && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

# A test run launched from a git hook inherits GIT_DIR and friends, which would
# point every git call below at the real repository.
unset GIT_DIR GIT_WORK_TREE GIT_INDEX_FILE GIT_PREFIX

passed=0
failed=0

expect_eq() { # label expected actual
  if [ "$2" = "$3" ]; then
    printf '  ok    %s\n' "$1"; passed=$((passed + 1))
  else
    printf '  FAIL  %s\n        expected "%s", got "%s"\n' "$1" "$2" "$3"; failed=$((failed + 1))
  fi
}

expect_contains() { # label haystack needle
  case "$2" in
    *"$3"*) printf '  ok    %s\n' "$1"; passed=$((passed + 1)) ;;
    *) printf '  FAIL  %s\n        expected "%s" in: %s\n' "$1" "$3" "$2"; failed=$((failed + 1)) ;;
  esac
}

expect_lacks() { # label haystack needle
  case "$2" in
    *"$3"*) printf '  FAIL  %s\n        did not expect "%s" in: %s\n' "$1" "$3" "$2"; failed=$((failed + 1)) ;;
    *) printf '  ok    %s\n' "$1"; passed=$((passed + 1)) ;;
  esac
}

# The hook prints one command per line; "make verify" is a prefix of
# "make verify-windows", so match whole lines.
wants() { printf '%s\n' "$out" | grep -qxF "    $1"; }

expect_wants() { # label command
  if wants "$2"; then
    printf '  ok    %s\n' "$1"; passed=$((passed + 1))
  else
    printf '  FAIL  %s\n        expected the line "%s" in: %s\n' "$1" "$2" "$out"; failed=$((failed + 1))
  fi
}

expect_spares() { # label command
  if wants "$2"; then
    printf '  FAIL  %s\n        did not expect the line "%s" in: %s\n' "$1" "$2" "$out"; failed=$((failed + 1))
  else
    printf '  ok    %s\n' "$1"; passed=$((passed + 1))
  fi
}

repo="$tmp/repo"
zero=0000000000000000000000000000000000000000

commit() { # path content
  mkdir -p "$(dirname "$repo/$1")"
  printf '%s\n' "$2" >"$repo/$1"
  git -C "$repo" add -A
  git -C "$repo" commit -qm "change $1"
}

record() { (cd "$repo" && scripts/dev/verify-record.sh "$@" 2>&1); }

pass() { # kind — what a green run does
  local before
  before="$(record begin "$1" 2>/dev/null | tail -1)"
  record finish "$1" "$before" >/dev/null
}

push() { # remote-ref [local-oid] -> sets $out and $status
  local oid="${2:-$(git -C "$repo" rev-parse HEAD)}"
  out="$(cd "$repo" && printf 'refs/heads/x %s %s %s\n' "$oid" "$1" "$zero" \
    | .githooks/pre-push origin url 2>&1)"
  status=$?
}

fresh() { # a branch at origin/dev with no records
  rm -rf "$repo"
  mkdir -p "$repo/scripts/dev" "$repo/.githooks"
  git -C "$repo" init -q -b dev
  git -C "$repo" config user.email test@example.com
  git -C "$repo" config user.name test
  git -C "$repo" config commit.gpgsign false
  git -C "$repo" config core.hooksPath /dev/null
  cp "$repo_root/scripts/dev/verify-record.sh" "$repo/scripts/dev/"
  cp "$repo_root/.githooks/pre-push" "$repo/.githooks/"
  commit OnlyCue/App.swift one
  commit OnlyCueTests/T.swift one
  commit docs/a.md one
  git -C "$repo" update-ref refs/remotes/origin/dev HEAD
  git -C "$repo" checkout -qb issues/1
}

echo "app change needs both records"
fresh; commit OnlyCue/App.swift two; push refs/heads/issues/1
expect_eq "refused" 1 "$status"
expect_contains "names make verify" "$out" "make verify"
expect_contains "names make verify-ui" "$out" "make verify-ui"

echo "both records let it through"
pass verify; pass verify-ui; push refs/heads/issues/1
expect_eq "allowed" 0 "$status"

echo "one record is not enough"
fresh; commit OnlyCue/App.swift two; pass verify; push refs/heads/issues/1
expect_eq "refused" 1 "$status"
expect_contains "still wants verify-ui" "$out" "make verify-ui"

echo "docs-only change needs nothing"
fresh; commit docs/a.md two; commit README.md two; push refs/heads/issues/1
expect_eq "allowed" 0 "$status"

echo "unit-test change needs only verify"
fresh; commit OnlyCueTests/T.swift two; push refs/heads/issues/1
expect_eq "refused" 1 "$status"
expect_lacks "does not want verify-ui" "$out" "make verify-ui"
pass verify; push refs/heads/issues/1
expect_eq "allowed once verified" 0 "$status"

echo "a WinUI change needs only make verify-windows"
fresh; commit windows/OnlyCue.App/A.xaml two; push refs/heads/issues/1
expect_eq "refused" 1 "$status"
expect_wants "names make verify-windows" "make verify-windows"
expect_spares "does not want make verify" "make verify"
expect_spares "does not want make verify-ui" "make verify-ui"
pass windows; push refs/heads/issues/1
expect_eq "allowed once verified on Windows" 0 "$status"

echo "a shared C# change is satisfied by either platform"
fresh; commit windows/OnlyCue.Core/C.cs two; push refs/heads/issues/1
expect_eq "refused" 1 "$status"
expect_wants "offers both commands" "make verify (on a Mac) or make verify-windows (on Windows)"
pass core; push refs/heads/issues/1
expect_eq "allowed with core" 0 "$status"

echo "view models are shared, not WinUI"
fresh; commit windows/OnlyCue.App.ViewModels/V.cs two; pass core; push refs/heads/issues/1
expect_eq "core alone is enough" 0 "$status"

echo "golden vectors still need the Mac"
fresh; commit golden/g.json two; pass core; push refs/heads/issues/1
expect_eq "refused with core only" 1 "$status"
expect_wants "names make verify" "make verify"
pass verify; push refs/heads/issues/1
expect_eq "allowed" 0 "$status"

echo "a Windows doc change needs nothing"
fresh; commit windows/README.md two; push refs/heads/issues/1
expect_eq "allowed" 0 "$status"

echo "both full runs record core"
grep -q 'verify-record.sh finish core' "$repo_root/scripts/dev/verify.sh"
expect_eq "make verify records core" 0 "$?"
grep -q 'verify-record.sh finish core' "$repo_root/scripts/dev/verify-windows.sh" 2>/dev/null
expect_eq "make verify-windows records core" 0 "$?"
grep -q 'verify-record.sh finish windows' "$repo_root/scripts/dev/verify-windows.sh" 2>/dev/null
expect_eq "make verify-windows records windows" 0 "$?"
grep -q '^verify-windows:' "$repo_root/Makefile"
expect_eq "make verify-windows exists" 0 "$?"

echo "records follow content, not commits"
fresh; commit OnlyCue/App.swift two; pass verify; pass verify-ui
git -C "$repo" commit -q --amend -m "reworded"; commit docs/a.md two
push refs/heads/issues/1
expect_eq "reword plus docs still allowed" 0 "$status"
commit OnlyCue/App.swift three; push refs/heads/issues/1
expect_eq "new app change refused" 1 "$status"

echo "the pushed commit is judged, not the checkout"
fresh; commit OnlyCue/App.swift two; unverified="$(git -C "$repo" rev-parse HEAD)"
git -C "$repo" checkout -q dev; push refs/heads/issues/1 "$unverified"
expect_eq "refused" 1 "$status"

echo "a dirty tree earns no record"
fresh; commit OnlyCue/App.swift two; echo stray >"$repo/untracked.swift"; pass verify
rm "$repo/untracked.swift"
record has verify HEAD >/dev/null
expect_eq "untracked file at start" 1 "$?"
before="$(record begin verify | tail -1)"; echo edit >>"$repo/OnlyCue/App.swift"
record finish verify "$before" >/dev/null
git -C "$repo" checkout -q -- OnlyCue/App.swift
record has verify HEAD >/dev/null
expect_eq "edited during the run" 1 "$?"
before="$(record begin verify | tail -1)"; commit OnlyCue/App.swift three
record finish verify "$before" >/dev/null
record has verify HEAD >/dev/null
expect_eq "committed during the run" 1 "$?"

echo "main always needs the Mac records"
fresh; git -C "$repo" update-ref refs/remotes/origin/main HEAD; push refs/heads/main
expect_eq "refused even when equal to dev" 1 "$status"
pass verify; pass verify-ui; push refs/heads/main
expect_eq "core is part of the release gate" 1 "$status"
pass core; push refs/heads/main
expect_eq "allowed with verify, verify-ui and core" 0 "$status"

echo "main needs verify-windows only when windows/ changed since origin/main"
commit windows/OnlyCue.App/A.xaml two; push refs/heads/main
expect_eq "refused" 1 "$status"
expect_wants "names make verify-windows" "make verify-windows"
pass windows; push refs/heads/main
expect_eq "allowed" 0 "$status"
fresh; pass verify; pass verify-ui; pass core; push refs/heads/main
expect_eq "without origin/main it is needed" 1 "$status"

echo "without origin/dev both are needed"
fresh; git -C "$repo" update-ref -d refs/remotes/origin/dev; push refs/heads/issues/1
expect_eq "refused" 1 "$status"

echo "deletions and tags pass"
fresh; commit OnlyCue/App.swift two; push refs/heads/issues/1 "$zero"
expect_eq "branch deletion" 0 "$status"
push refs/tags/v1
expect_eq "tag" 0 "$status"

echo "every ref in the push is checked"
out="$(cd "$repo" && printf 'x %s refs/tags/v1 %s\nx %s refs/heads/issues/1 %s\n' \
  "$(git rev-parse HEAD)" "$zero" "$(git rev-parse HEAD)" "$zero" | .githooks/pre-push origin url 2>&1)"
expect_eq "second ref refused" 1 "$?"

echo "worktrees share records"
fresh; commit OnlyCue/App.swift two; pass verify
git -C "$repo" worktree add -q --detach "$tmp/wt" HEAD
(cd "$tmp/wt" && scripts/dev/verify-record.sh has verify HEAD)
expect_eq "seen from a second worktree" 0 "$?"
git -C "$repo" worktree remove --force "$tmp/wt"

echo "an unknown kind is an error, not a pass"
record has typo HEAD >/dev/null
expect_eq "exits 2" 2 "$?"

printf '\n%s passed, %s failed\n' "$passed" "$failed"
[ "$failed" -eq 0 ]
