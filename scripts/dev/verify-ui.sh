#!/bin/bash
# Runs the behavioral UI tests on this Mac and records a pass (#865).
#
#     make verify-ui      # everything except ui-baseline-suites.txt
#     make ui-baseline    # only ui-baseline-suites.txt (--baseline, not recorded)
#     scripts/dev/verify-ui.sh --only <Suite[/test]>...    # just these, not recorded
#
# XCUITest drives the real desktop: it needs an unlocked session and takes over
# the screen until it finishes.

set -uo pipefail
cd "$(dirname "$0")/../.." || exit 1

bundle_id=com.chienchuanw.OnlyCue
backup="$(cd "$(git rev-parse --git-common-dir)" && pwd)/onlycue-defaults-backup.plist"
log=logs/verify-ui.log

selection=()
partial=0
case "${1:-}" in
  "")
    selection=(-only-testing:OnlyCueUITests)
    while read -r suite; do
      selection+=("-skip-testing:OnlyCueUITests/$suite")
    done <scripts/dev/ui-baseline-suites.txt
    ;;
  --baseline)
    partial=1
    while read -r suite; do
      selection+=("-only-testing:OnlyCueUITests/$suite")
    done <scripts/dev/ui-baseline-suites.txt
    ;;
  --only)
    partial=1
    shift
    [ $# -gt 0 ] || { echo "verify-ui: --only needs at least one suite." >&2; exit 2; }
    for name in "$@"; do
      # xcodebuild runs nothing for an unknown name, and reports success.
      suite="${name%%/*}"
      files="$(grep -rlE "(class|extension) $suite[: ]" OnlyCueUITests --include='*.swift')"
      if [ -z "$files" ] ||
        { [ "$name" != "$suite" ] && ! echo "$files" | tr '\n' '\0' | xargs -0 grep -q "func ${name#*/}("; }; then
        echo "verify-ui: no such UI test: $name" >&2
        exit 2
      fi
      selection+=("-only-testing:OnlyCueUITests/$name")
    done
    ;;
  *) echo "usage: verify-ui.sh [--baseline | --only <Suite[/test]>...]" >&2; exit 2 ;;
esac

if ioreg -n Root -d1 -a | grep -A1 CGSSessionScreenIsLocked | grep -q '<true/>'; then
  echo "verify-ui: the screen is locked, so no UI test can bring the app forward. Unlock it and retry." >&2
  exit 1
fi
# The tests relaunch the app repeatedly; an open copy could hold unsaved work.
if pgrep -x OnlyCue >/dev/null; then
  echo "verify-ui: Quit OnlyCue first. The tests need to control it." >&2
  exit 1
fi

tested="$(scripts/dev/verify-record.sh begin verify-ui)"

xcodegen generate || exit 1
xcodebuild build-for-testing -quiet -project OnlyCue.xcodeproj -scheme OnlyCue \
  -configuration Debug -destination 'platform=macOS,arch=arm64' || exit 1

restore_preferences() {
  [ -f "$backup" ] || return 0
  # `import` merges, so clear what the tests left behind first.
  defaults delete "$bundle_id" >/dev/null 2>&1
  defaults import "$bundle_id" "$backup" && rm -f "$backup"
}

cleanup() {
  # Only copies launched from a build folder, never an installed one.
  pkill -9 -f 'Build/Products/Debug/OnlyCue.app/Contents/MacOS/OnlyCue' 2>/dev/null
  restore_preferences
  scripts/dev/clean-test-artifacts.sh "$clean_build"
}

# A window that floats above other apps, such as a drop-down terminal, takes the
# clicks meant for OnlyCue. Waits because this may be the very window the command
# was typed in; goes ahead in the end because the overlap may be harmless.
covering=""
for attempt in {1..30}; do
  covering="$(swift scripts/dev/covering-windows.swift | paste -sd, -)"
  [ -n "$covering" ] || break
  [ "$attempt" -gt 1 ] || echo "verify-ui: hide the floating window of: $covering (waiting up to 1 minute)"
  sleep 2
done
[ -z "$covering" ] || echo "verify-ui: the screen is still covered by $covering; clicks there will fail." >&2

# Every UI-test launch wipes the app's preferences, and on this Mac those are
# the user's own. A leftover backup means an earlier run was killed outright.
restore_preferences
defaults export "$bundle_id" "$backup" || exit 1
# A failure's result bundle is in the build, and so are a baseline run's
# screenshots. Only a full pass clears this, so `make verify` keeps them too.
mkdir -p logs
touch logs/keep-ui-build
clean_build=""
trap cleanup EXIT
# An earlier run that was killed outright never got to clean up.
scripts/dev/clean-test-artifacts.sh

# Left behind by an interrupted run, this makes the next one time out (#595).
killall -9 testmanagerd 2>/dev/null
# Alongside xcodebuild rather than wrapping it, which broke automation (#605).
caffeinate -d -w $$ &

if command -v xcbeautify >/dev/null; then format=(xcbeautify); else format=(cat); fi
scripts/ci/run-with-watchdog.sh --log "$log" --stall-timeout 600 --hard-timeout 2400 -- \
  xcodebuild test-without-building -project OnlyCue.xcodeproj -scheme OnlyCue \
  -destination 'platform=macOS,arch=arm64' "${selection[@]}" \
  -parallel-testing-enabled NO -test-iterations 2 -retry-tests-on-failure \
  | "${format[@]}"
status=${PIPESTATUS[0]}
scripts/dev/ui-test-times.sh "$log"

if [ "$status" -eq 0 ] && ! grep -q "^Test Case '.*' passed (" "$log"; then
  echo "verify-ui: no test passed." >&2
  status=1
fi
if [ "$status" -ne 0 ]; then
  echo "verify-ui: failed. Raw log: $log" >&2
  blockers="$(sed -n "s/.*Window at .* from Application '\([^']*\)'.*/\1/p" "$log" | sort -u | paste -sd, -)"
  [ -z "$blockers" ] || echo "Covered during the run by: $blockers. Hide it and rerun." >&2
elif [ "$partial" -eq 0 ]; then
  clean_build=--build
  rm -f logs/keep-ui-build
  scripts/dev/verify-record.sh finish verify-ui "$tested"
fi
exit "$status"
