#!/bin/bash
# Runs every check that does not need the screen, and records a pass (#865).
#
#     make verify

set -uo pipefail
cd "$(dirname "$0")/../.." || exit 1

tested="$(scripts/dev/verify-record.sh begin verify)"
out="$(mktemp -d)"
passed=0
cleanup() {
  rm -rf "$out"
  # A failed run's result bundle is in the build.
  if [ "$passed" -eq 1 ]; then
    scripts/dev/clean-test-artifacts.sh --build
  else
    scripts/dev/clean-test-artifacts.sh
  fi
}
trap cleanup EXIT
# An earlier run that was killed outright never got to clean up.
scripts/dev/clean-test-artifacts.sh
failed=""

names=()
pids=()
start() { # name command…
  local name="$1"; shift
  "$@" >"$out/$name" 2>&1 &
  names+=("$name")
  pids+=("$!")
}

# Independent of each other, so they run together. They finish before the
# xcodebuild steps start because the watchdog tests are timing-sensitive.
start swiftlint swiftlint lint --strict --quiet
start watchdog-tests scripts/ci/run-with-watchdog.test.sh
start ui-suite-list scripts/ci/check-ui-test-coverage.test.sh
start record-tests scripts/dev/verify-record.test.sh
start verify-ui-tests scripts/dev/verify-ui.test.sh
start clean-tests scripts/dev/clean-test-artifacts.test.sh
# The projects target net10.0; roll forward when only a newer runtime exists.
start dotnet env DOTNET_ROLL_FORWARD=Major dotnet test windows/OnlyCue.sln --configuration Release

for i in "${!pids[@]}"; do
  if wait "${pids[$i]}"; then
    echo "ok    ${names[$i]}"
  else
    echo "FAIL  ${names[$i]}"
    cat "$out/${names[$i]}"
    failed=1
  fi
done
[ -z "$failed" ] || exit 1

if command -v xcbeautify >/dev/null; then format=(xcbeautify --quieter); else format=(cat); fi
xcode() {
  xcodebuild "$@" -project OnlyCue.xcodeproj -scheme OnlyCue \
    -destination 'platform=macOS,arch=arm64' 2>&1 | "${format[@]}"
}

xcodegen generate --quiet || exit 1
xcode build-for-testing -configuration Debug || exit 1
echo "ok    build"
# Left behind by an interrupted run, this makes the next one time out (#595).
killall -9 testmanagerd 2>/dev/null
xcode test-without-building -only-testing:OnlyCueTests -parallel-testing-enabled NO || exit 1
echo "ok    unit tests"
passed=1

scripts/dev/verify-record.sh finish verify "$tested"
