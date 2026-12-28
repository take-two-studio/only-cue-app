#!/bin/bash
# Prints how long a UI test run took and its ten slowest tests (#909).
#
#     scripts/dev/ui-test-times.sh logs/verify-ui.log
#
# A retried test counts once per attempt, since each one held the screen.
# Prints nothing when no test ran.

set -uo pipefail
export LC_ALL=C

runs="$(sed -nE "s/^Test Case '-\[[^.]+\.([^ ]+) ([^]]+)\]' (passed|failed|skipped) \(([0-9.]+) seconds\).*/\4 \3 \1.\2/p" "$1" | sort -rn)"
[ -n "$runs" ] || exit 0

echo "$runs" | awk '
  { total += $1 }
  NR <= 10 { slowest = slowest sprintf("%6.1f s  %-7s  %s\n", $1, $2, $3) }
  END { printf "UI tests: %.0f s, %d runs. Slowest:\n%s", total, NR, slowest }'
