#!/bin/bash
# Removes what the test suites leave on this Mac (#869).
#
#     clean-test-artifacts.sh            # seeded files and test preferences
#     clean-test-artifacts.sh --build    # also this clone's DerivedData
#
# Matches only names the tests generate. Documents, OnlyCue's own preferences
# and the caches it shares with an installed copy are never touched.

set -uo pipefail
cd "$(dirname "$0")/../.." || exit 1

build=0
case "${1:-}" in
  "") ;;
  --build) build=1 ;;
  *) echo "usage: clean-test-artifacts.sh [--build]" >&2; exit 2 ;;
esac

# The folder the app sees, whatever TMPDIR says in this shell.
temp="$(getconf DARWIN_USER_TEMP_DIR)"
if [ ! -d "$temp" ]; then
  echo "clean-test-artifacts: cannot find the user temp folder." >&2
  exit 1
fi
temp="${temp%/}"

# Written by UITestSeedHandler: seed-<UUID>, seed-<UUID>.cuelist, seed-<UUID>-<fixture>.
uuid='[0-9A-F]{8}(-[0-9A-F]{4}){3}-[0-9A-F]{12}'
find -E "$temp" -maxdepth 1 -regex ".*/seed-$uuid([-.][^/]*)?" -exec rm -rf {} +

# removePersistentDomain empties a test suite's preferences but leaves the file.
for plist in "$HOME"/Library/Preferences/com.chienchuanw.OnlyCue.*Tests.plist; do
  [ -e "$plist" ] || continue
  defaults delete "$(basename "$plist" .plist)" >/dev/null 2>&1
  rm -f "$plist"
done

[ "$build" -eq 1 ] || exit 0

if pgrep -x Xcode >/dev/null; then
  echo "clean-test-artifacts: Xcode is open, so its DerivedData was kept."
  exit 0
fi
# Left by verify-ui.sh: its results take 15 minutes to reproduce, and a passing
# `make verify` shares the build they are in.
if [ -e logs/keep-ui-build ]; then
  echo "clean-test-artifacts: kept DerivedData, which holds the last UI test results. Remove it with: make clean-tests"
  exit 0
fi
# The folder name ends in a hash, so ask each one which project it belongs to.
for folder in "$HOME"/Library/Developer/Xcode/DerivedData/OnlyCue-*; do
  project="$(/usr/libexec/PlistBuddy -c 'Print :WorkspacePath' "$folder/info.plist" 2>/dev/null)"
  [ "$project" = "$(pwd -P)/OnlyCue.xcodeproj" ] || continue
  if pgrep -f "$folder/Build/Products/" >/dev/null; then
    echo "clean-test-artifacts: OnlyCue is running from DerivedData, so it was kept."
    exit 0
  fi
  rm -rf "$folder"
done
if [ -d "$temp/swift-generated-sources" ]; then
  find "$temp/swift-generated-sources" -type f -name '@__swiftmacro_*OnlyCue*' -delete
fi
exit 0
