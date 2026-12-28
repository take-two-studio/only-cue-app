#!/bin/bash
# Fails when ui-baseline-suites.txt names a suite that does not exist (#812) or
# leaves out a screenshot suite (#909).
#
# `make verify-ui` skips the suites in that list and `make ui-baseline` runs
# them, so one shared list means no suite can fall between the two. What can
# still go wrong is a stale name: xcodebuild accepts a skip for a suite that no
# longer exists without complaint. And a new screenshot suite would run in the
# gate, which it slows down without checking anything there.
#
#     scripts/ci/check-ui-test-coverage.sh [--list <file>] [--suite-dir <dir>]
#
# Exits 0 when the list is right, 1 when it is not, 2 on a usage error.

set -uo pipefail

repo_root="$(cd "$(dirname "$0")/../.." && pwd)"
list="$repo_root/scripts/dev/ui-baseline-suites.txt"
suite_dir="$repo_root/OnlyCueUITests"

while [ $# -gt 0 ]; do
  case "$1" in
    --list) list="$2"; shift 2 ;;
    --suite-dir) suite_dir="$2"; shift 2 ;;
    *) echo "check-ui-test-coverage.sh: unknown argument '$1'" >&2; exit 2 ;;
  esac
done

if [ ! -s "$list" ] || [ ! -d "$suite_dir" ]; then
  echo "check-ui-test-coverage.sh: missing or empty: $list or $suite_dir" >&2
  exit 2
fi
# `while read` drops an unterminated last line, which would run a screenshot
# suite as a behavioral one.
if [ -n "$(tail -c 1 "$list")" ]; then
  echo "check-ui-test-coverage.sh: $list must end with a newline" >&2
  exit 1
fi

status=0
while read -r suite; do
  if [ -z "$suite" ] || ! grep -rqE "class $suite[: ]" "$suite_dir" --include='*.swift'; then
    echo "check-ui-test-coverage.sh: no such suite: '$suite'" >&2
    status=1
  fi
done <"$list"

while read -r suite; do
  if ! grep -qxF "$suite" "$list"; then
    echo "check-ui-test-coverage.sh: screenshot suite not in the list: '$suite'" >&2
    status=1
  fi
done < <(grep -rhoE 'class [A-Za-z0-9_]+ScreenshotTests\b' "$suite_dir" --include='*.swift' | awk '{ print $2 }' | sort -u)

dupes="$(sort "$list" | uniq -d)"
if [ -n "$dupes" ]; then
  echo "check-ui-test-coverage.sh: listed twice: $dupes" >&2
  status=1
fi
exit "$status"
