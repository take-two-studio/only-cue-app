#!/bin/bash
# Tests for clean-test-artifacts.sh (#869). HOME, the user temp folder and the
# system commands are all fakes, so this never touches real files.
#
#     scripts/dev/clean-test-artifacts.test.sh

set -uo pipefail

repo_root="$(cd "$(dirname "$0")/../.." && pwd)"
tmp="$(cd "$(mktemp -d)" && pwd -P)"
trap 'rm -rf "$tmp"' EXIT

passed=0
failed=0
check() { # label, then a command that must succeed
  local label="$1"; shift
  if "$@"; then printf '  ok    %s\n' "$label"; passed=$((passed + 1))
  else printf '  FAIL  %s\n        output: %s\n' "$label" "$out"; failed=$((failed + 1)); fi
}
says() { case "$out" in *"$1"*) return 0 ;; esac; return 1; }
gone() { [ ! -e "$1" ]; }
kept() { [ -e "$1" ]; }
exits() { [ "$status" -eq "$1" ]; }

repo="$tmp/repo"
home="$tmp/home"
temp="$tmp/T"
bin="$tmp/bin"
prefs="$home/Library/Preferences"
derived="$home/Library/Developer/Xcode/DerivedData"
mkdir -p "$repo/scripts/dev" "$bin"
cp "$repo_root/scripts/dev/clean-test-artifacts.sh" "$repo/scripts/dev/" 2>/dev/null

fake() { # name, body
  printf '#!/bin/bash\n%s\n' "$2" >"$bin/$1"
  chmod +x "$bin/$1"
}
fake getconf "echo '$temp/'"
fake defaults "exit 0"

uuid=0A1B2C3D-0000-4000-8000-0123456789AB
build() { # folder name, project path
  mkdir -p "$derived/$1/Build"
  /usr/libexec/PlistBuddy -c "Add :WorkspacePath string $2" "$derived/$1/info.plist" >/dev/null
}
clean() { # [args]
  out="$(cd / && HOME="$home" PATH="$bin:$PATH" "$repo/scripts/dev/clean-test-artifacts.sh" "$@" 2>&1)"
  status=$?
}
run() { # program running (Xcode, OnlyCue or no) [args]
  rm -rf "$home" "$temp"
  mkdir -p "$prefs" "$temp/seed-$uuid" "$temp/swift-generated-sources"
  touch "$temp/seed-$uuid.cuelist" "$temp/seed-$uuid-silent-30s.m4a" "$temp/seed-$uuid/Set List.cuelist" \
    "$temp/seed-notes.cuelist" "$temp/my show.cuelist" \
    "$temp/swift-generated-sources/@__swiftmacro_7OnlyCue9StartView.swift" \
    "$temp/swift-generated-sources/@__swiftmacro_5Other4View.swift" \
    "$prefs/com.chienchuanw.OnlyCue.KeymapStoreTests.plist" \
    "$prefs/com.chienchuanw.OnlyCue.plist" "$prefs/com.example.OtherTests.plist"
  build OnlyCue-mine "$repo/OnlyCue.xcodeproj"
  build OnlyCue-otherclone "$tmp/elsewhere/OnlyCue.xcodeproj"
  build Runner-abc "$tmp/runner/Runner.xcodeproj"
  case "$1" in
    Xcode) fake pgrep '[ "$*" = "-x Xcode" ]' ;;
    OnlyCue) fake pgrep "[ \"\$*\" = \"-f $derived/OnlyCue-mine/Build/Products/\" ]" ;;
    *) fake pgrep 'exit 1' ;;
  esac
  shift
  clean "$@"
}

echo "test files"
run no
check "exits 0" exits 0
check "removes a seeded document" gone "$temp/seed-$uuid.cuelist"
check "removes seeded media" gone "$temp/seed-$uuid-silent-30s.m4a"
check "removes a seeded folder" gone "$temp/seed-$uuid"
check "removes test preferences" gone "$prefs/com.chienchuanw.OnlyCue.KeymapStoreTests.plist"
check "keeps the build" kept "$derived/OnlyCue-mine"

echo "everything else is left alone"
run no --build
check "keeps files that only look similar" kept "$temp/seed-notes.cuelist"
check "keeps other documents" kept "$temp/my show.cuelist"
check "keeps OnlyCue's own preferences" kept "$prefs/com.chienchuanw.OnlyCue.plist"
check "keeps other apps' preferences" kept "$prefs/com.example.OtherTests.plist"
check "keeps another clone's build" kept "$derived/OnlyCue-otherclone"
check "keeps other projects' builds" kept "$derived/Runner-abc"
check "keeps other projects' macro sources" kept "$temp/swift-generated-sources/@__swiftmacro_5Other4View.swift"

echo "--build"
check "removes this clone's build" gone "$derived/OnlyCue-mine"
check "removes its macro sources" gone "$temp/swift-generated-sources/@__swiftmacro_7OnlyCue9StartView.swift"
check "removes test files too" gone "$temp/seed-$uuid.cuelist"

echo "--build with Xcode open"
run Xcode --build
check "exits 0" exits 0
check "keeps the build" kept "$derived/OnlyCue-mine"
check "says why" says "Xcode is open"
check "still removes test files" gone "$temp/seed-$uuid.cuelist"

echo "--build with OnlyCue running from the build"
run OnlyCue --build
check "exits 0" exits 0
check "keeps the build" kept "$derived/OnlyCue-mine"
check "says why" says "OnlyCue is running"

echo "--build while the UI tests' results are still wanted"
mkdir -p "$repo/logs"
touch "$repo/logs/keep-ui-build"
run no --build
check "exits 0" exits 0
check "keeps the build" kept "$derived/OnlyCue-mine"
check "says how to remove it" says "make clean-tests"
check "still removes test files" gone "$temp/seed-$uuid.cuelist"
rm "$repo/logs/keep-ui-build"

echo "nothing to clean"
rm -rf "$home" "${temp:?}"/*
clean --build
check "exits 0" exits 0

echo "no temp folder to look in"
fake getconf "exit 1"
clean
check "refuses to guess" exits 1

echo "an unknown option"
clean --all
check "exits 2" exits 2

printf '\n%s passed, %s failed\n' "$passed" "$failed"
[ "$failed" -eq 0 ]
