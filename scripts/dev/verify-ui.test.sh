#!/bin/bash
# Tests for verify-ui.sh (#865). Every system command it relies on is replaced
# by a fake on PATH, so this never launches the app or touches real defaults.
#
#     scripts/dev/verify-ui.test.sh

set -uo pipefail
unset GIT_DIR GIT_WORK_TREE GIT_INDEX_FILE GIT_PREFIX

repo_root="$(cd "$(dirname "$0")/../.." && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

passed=0
failed=0
check() { # label, then a command that must succeed
  local label="$1"; shift
  if "$@"; then printf '  ok    %s\n' "$label"; passed=$((passed + 1))
  else printf '  FAIL  %s\n        output: %s\n' "$label" "$out"; failed=$((failed + 1)); fi
}
says() { case "$out" in *"$1"*) return 0 ;; esac; return 1; }
lacks() { ! says "$1"; }
called() { grep -q -- "$1" "$tmp/calls"; }
not_called() { ! called "$1"; }
cleaned_first() { [ "$(grep -E '^(clean|xcodebuild test)' "$tmp/calls" | head -1)" = "clean " ]; }
recorded() { (cd "$repo" && scripts/dev/verify-record.sh has verify-ui HEAD); }
not_recorded() { ! recorded; }

repo="$tmp/repo"
bin="$tmp/bin"
mkdir -p "$bin" "$repo/scripts/dev" "$repo/scripts/ci" "$repo/OnlyCue"
cp "$repo_root"/scripts/dev/verify-ui.sh "$repo_root"/scripts/dev/verify-record.sh \
   "$repo_root"/scripts/dev/ui-baseline-suites.txt \
   "$repo_root"/scripts/dev/covering-windows.swift "$repo/scripts/dev/"
cp "$repo_root/scripts/ci/run-with-watchdog.sh" "$repo/scripts/ci/"
# The real one would clean this Mac. It has its own tests.
printf '#!/bin/bash\necho "clean $*" >>"%s"\n' "$tmp/calls" >"$repo/scripts/dev/clean-test-artifacts.sh"
chmod +x "$repo/scripts/dev/clean-test-artifacts.sh"
echo app >"$repo/OnlyCue/App.swift"
echo "logs/" >"$repo/.gitignore"
git -C "$repo" init -q -b dev
git -C "$repo" add -A
git -C "$repo" -c user.email=t@example.com -c user.name=t -c commit.gpgsign=false \
  -c core.hooksPath=/dev/null commit -qm init

fake() { # name, body on stdin
  { echo '#!/bin/bash'; echo "echo \"$1 \$*\" >>'$tmp/calls'"; cat; } >"$bin/$1"
  chmod +x "$bin/$1"
}
fake xcodegen </dev/null
fake pkill </dev/null
fake killall </dev/null
fake caffeinate </dev/null
fake xcbeautify <<<'cat'
# Keeps the polling loops quick without letting them spin.
fake sleep <<<'/bin/sleep 0.05'
# Reports a covering window for the first $covered_polls calls.
covered_polls=0
fake swift <<E2
n=\$(cat '$tmp/polls'); echo \$((n - 1)) >'$tmp/polls'
[ "\$n" -gt 0 ] && echo Ghostty; true
E2
test_output=""
fake defaults <<E2
case "\$1" in export) cp '$tmp/prefs' "\$3" ;; import) cp "\$3" '$tmp/prefs' ;; delete) : >'$tmp/prefs' ;; esac
E2

run() { # locked? app-running? xcodebuild-test-exit [args]
  : >"$tmp/calls"
  echo "$covered_polls" >"$tmp/polls"
  echo "$test_output" >"$tmp/test-output"
  if [ "$1" = yes ]; then
    fake ioreg <<<'printf "<key>CGSSessionScreenIsLocked</key>\n<true/>\n"'
  else
    fake ioreg <<<'printf "<key>kCGSSessionOnConsoleKey</key>\n<true/>\n"'
  fi
  if [ "$2" = yes ]; then fake pgrep <<<'exit 0'; else fake pgrep <<<'exit 1'; fi
  # The app wipes its own defaults on every UI-test launch.
  fake xcodebuild <<<"case \"\$1\" in test-without-building) echo wiped >'$tmp/prefs'; cat '$tmp/test-output'; exit $3 ;; esac"
  shift 3
  out="$(cd "$repo" && PATH="$bin:$PATH" scripts/dev/verify-ui.sh "$@" 2>&1)"
  status=$?
}
exits() { [ "$status" -eq "$1" ]; }
prefs_are() { [ "$(cat "$tmp/prefs")" = "$1" ]; }
backup="$repo/.git/onlycue-defaults-backup.plist"

echo mine >"$tmp/prefs"

echo "a locked screen fails before anything is built"
run yes no 0
check "exits 1" exits 1
check "says why" says "locked"
check "never builds" not_called xcodebuild

echo "a running OnlyCue is refused, not killed"
run no yes 0
check "exits 1" exits 1
check "says why" says "Quit OnlyCue"
check "kills nothing" not_called pkill
check "never builds" not_called xcodebuild

echo "a failing suite"
run no no 65
check "exits non-zero" exits 65
check "leaves no record" not_recorded
check "restores preferences" prefs_are mine
check "removes the backup" [ ! -e "$backup" ]
check "cleans up before testing" cleaned_first
check "keeps the build, which holds the failure" not_called "^clean --build"
check "protects the build from a later make verify" [ -e "$repo/logs/keep-ui-build" ]
check "cleans up afterwards" [ "$(grep -c '^clean' "$tmp/calls")" -eq 2 ]

echo "screenshot suites do not count as verification"
run no no 0 --baseline
check "exits 0" exits 0
check "selects the suite" called "-only-testing:OnlyCueUITests/ShowModeUITests"
check "keeps the build, which holds the screenshots" not_called "^clean --build"
check "protects the build from a later make verify" [ -e "$repo/logs/keep-ui-build" ]
check "leaves no record" not_recorded

echo "a passing suite"
run no no 0
check "exits 0" exits 0
check "skips screenshot suites" called "-skip-testing:OnlyCueUITests/ShowModeUITests"
check "records the pass" recorded
check "removes the build" called "^clean --build"
check "stops protecting it" [ ! -e "$repo/logs/keep-ui-build" ]
check "restores preferences" prefs_are mine

echo "preferences survive an earlier run that was killed"
echo original >"$backup"; echo wiped >"$tmp/prefs"
run no no 0
check "exits 0" exits 0
check "restores the older backup" prefs_are original

echo "a window covering the app is waited out"
covered_polls=3
run no no 0
check "exits 0" exits 0
check "names the app to hide" says "Ghostty"
check "does not warn once it is gone" lacks "still covered"

echo "a window that never goes away does not block the run"
covered_polls=9999
run no no 0
check "runs anyway" exits 0
check "warns" says "still covered"
covered_polls=0

echo "a failure names the app that got in the way"
test_output="    t = 5s Window at {{1, 3}, {6, 1}} from Application 'com.example.floater'"
run no no 65
check "exits non-zero" exits 65
check "names it" says "Covered during the run by: com.example.floater"

printf '\n%s passed, %s failed\n' "$passed" "$failed"
[ "$failed" -eq 0 ]
