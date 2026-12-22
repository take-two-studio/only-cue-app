#!/bin/bash
# Run part of the test suite while developing. `make verify` is the full gate.
#
#     scripts/dev/test.sh                                  # OnlyCueTests
#     scripts/dev/test.sh -only-testing:OnlyCueTests/OSCParserTests
#
# Arguments are passed straight to `xcodebuild`.

set -uo pipefail

repo_root="$(cd "$(dirname "$0")/../.." && pwd)"

args=("$@")
case "${args[*]:-}" in
  *-only-testing:*) ;;
  *) args+=("-only-testing:OnlyCueTests") ;;
esac

# Left over from an interrupted run, this makes the next `xcodebuild test` time
# out initiating its control session (#471, #595).
killall -9 testmanagerd 2>/dev/null || true

# Without ad-hoc signing the locally built runner is flagged "damaged" and hangs.
exec xcodebuild test \
  -project "$repo_root/OnlyCue.xcodeproj" \
  -scheme OnlyCue \
  -destination 'platform=macOS,arch=arm64' \
  CODE_SIGN_IDENTITY="-" CODE_SIGNING_REQUIRED=NO CODE_SIGNING_ALLOWED=NO \
  "${args[@]}"
