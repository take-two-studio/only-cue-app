#!/bin/bash
# Tests for check-ui-test-coverage.sh (#812). Exits non-zero if any case fails.

set -uo pipefail

check="$(cd "$(dirname "$0")" && pwd)/check-ui-test-coverage.sh"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
mkdir "$tmp/suites"
echo 'final class AlphaTests: OnlyCueUITestCase {}' >"$tmp/suites/AlphaTests.swift"
echo 'final class BravoTests: XCTestCase {}' >"$tmp/suites/BravoTests.swift"

failed=0
expect() { # label expected-status list-contents
  printf "$3" >"$tmp/list"
  "$check" --list "$tmp/list" --suite-dir "$tmp/suites" >/dev/null 2>&1
  local got=$?
  if [ "$got" = "$2" ]; then printf '  ok    %s\n' "$1"
  else printf '  FAIL  %s: expected %s, got %s\n' "$1" "$2" "$got"; failed=1; fi
}

expect "real suites" 0 'AlphaTests\nBravoTests\n'
expect "a renamed suite" 1 'AlphaTests\nGoneTests\n'
expect "a prefix of a real name" 1 'Alpha\n'
expect "a duplicate" 1 'AlphaTests\nAlphaTests\n'
expect "a blank line" 1 'AlphaTests\n\n'
expect "no final newline" 1 'AlphaTests'
expect "an empty list" 2 ''

mkdir "$tmp/suites/nested"
echo 'final class CharlieScreenshotTests: XCTestCase {}' >"$tmp/suites/nested/Charlie.swift"
expect "a screenshot suite missing from the list" 1 'AlphaTests\n'
expect "a listed screenshot suite" 0 'AlphaTests\nCharlieScreenshotTests\n'

if "$check"; then echo "  ok    the committed list"; else failed=1; fi
exit "$failed"
