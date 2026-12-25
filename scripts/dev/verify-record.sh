#!/bin/bash
# Remembers which source content has passed the local test suites (#865).
#
#     verify-record.sh begin  <kind>              # print the hash under test
#     verify-record.sh finish <kind> <hash>       # record it, if still valid
#     verify-record.sh has    <kind> <commit>     # exit 0 if recorded
#     verify-record.sh same   <kind> <a> <b>      # exit 0 if a and b match
#
# Kinds:
#   verify     everything but docs and windows/ (the Mac: `make verify`)
#   verify-ui  the macOS app and its UI tests (`make verify-ui`)
#   core       golden/ and the C# shared by both platforms (`make verify` on
#              a Mac or `make verify-windows` on Windows)
#   windows    the rest of windows/: the WinUI app (`make verify-windows`)
#
# A record is keyed on the content of the files that can affect that suite,
# not on the commit: rewording a commit or editing docs keeps it, touching
# source drops it. Records live in the git common dir, so every worktree of
# this clone shares them.
#
# `begin` prints nothing on stdout when the tree is dirty: the run would be
# testing something no commit contains.

set -uo pipefail

usage() {
  echo "usage: verify-record.sh begin|finish|has|same <kind> [args]" >&2
  exit 2
}

[ $# -ge 2 ] || usage
action="$1"
kind="$2"

# Documentation never needs a test run, whatever the kind.
prose='$2 !~ /^"?docs\// && $2 !~ /\.md"?$/'
# The projects in windows/OnlyCue.sln, which `make verify` also runs on the Mac.
shared='$2 ~ /^"?windows\/(OnlyCue\.sln$|OnlyCue\.(Core|Services|App\.ViewModels)(\.Tests)?\/)/'

case "$kind" in
  verify)    filter="$prose"' && $2 !~ /^"?windows\//' ;;
  core)      filter="$prose"' && ($2 ~ /^"?golden\// || '"$shared"')' ;;
  windows)   filter="$prose"' && $2 ~ /^"?windows\// && !('"$shared"')' ;;
  verify-ui) filter='$2 ~ /^"?(OnlyCue|OnlyCueUITests)\// || $2 == "project.yml" ||
                     $2 ~ /^scripts\/dev\/(verify-ui\.sh|ui-baseline-suites\.txt|covering-windows\.swift)$/ ||
                     $2 == "scripts/ci/run-with-watchdog.sh"' ;;
  *) echo "verify-record.sh: unknown kind '$kind'" >&2; exit 2 ;;
esac

records="$(cd "$(git rev-parse --git-common-dir)" && pwd)/onlycue-verified" || exit 2

content_hash() { # commit
  git ls-tree -r --full-tree "$1" | awk -F '\t' "$filter" | git hash-object --stdin
}

is_clean() {
  [ -z "$(git status --porcelain --untracked-files=all)" ]
}

case "$action" in
  begin)
    if is_clean; then
      content_hash HEAD
    else
      echo "Uncommitted changes: tests will run, but the result will not be recorded." >&2
    fi
    ;;
  finish)
    tested="${3:-}"
    if [ -z "$tested" ]; then
      echo "Passed, but not recorded: the working tree was not clean at the start." >&2
    elif ! is_clean || [ "$(content_hash HEAD)" != "$tested" ]; then
      echo "Passed, but not recorded: the source changed while the tests ran." >&2
    else
      mkdir -p "$records" && date >"$records/$kind-$tested" && echo "Recorded $kind for this source."
    fi
    ;;
  has)
    [ $# -eq 3 ] || usage
    [ -f "$records/$kind-$(content_hash "$3")" ]
    ;;
  same)
    [ $# -eq 4 ] || usage
    [ "$(content_hash "$3")" = "$(content_hash "$4")" ]
    ;;
  *) usage ;;
esac
