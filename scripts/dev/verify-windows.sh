#!/bin/bash
# Runs the Windows app's suites on this PC and records a pass (#870).
#
#     make verify-windows
#
# Records `core` (the C# shared with the Mac, also recorded by `make verify`)
# and `windows` (the WinUI app). The UI tests drive the real app: they need an
# unlocked desktop and take over the mouse and keyboard for about three minutes.

set -uo pipefail
cd "$(dirname "$0")/../.." || exit 1

case "$(uname -s)" in
  MINGW* | MSYS* | CYGWIN*) ;;
  *)
    echo "verify-windows: run this on Windows (Git Bash). On a Mac, make verify records the shared C#." >&2
    exit 1
    ;;
esac

# The tests relaunch the app repeatedly; an open copy could hold unsaved work.
if tasklist //FI "IMAGENAME eq OnlyCue.exe" //NH 2>/dev/null | grep -qi '^OnlyCue\.exe'; then
  echo "verify-windows: Close OnlyCue first. The UI tests need to control it." >&2
  exit 1
fi

if ! command -v dotnet >/dev/null && [ -x "/c/Program Files/dotnet/dotnet.exe" ]; then
  PATH="/c/Program Files/dotnet:$PATH"
fi
if ! command -v dotnet >/dev/null; then
  echo "verify-windows: install the .NET 10 SDK first (windows/README.md)." >&2
  exit 1
fi
export DOTNET_CLI_UI_LANGUAGE=en DOTNET_NOLOGO=1

tested_core="$(scripts/dev/verify-record.sh begin core)"
tested_windows="$(scripts/dev/verify-record.sh begin windows 2>/dev/null)"

# Builds every project, the WinUI app included, and runs the headless tests;
# the UI tests skip themselves without ONLYCUE_UI_TESTS.
dotnet test windows/OnlyCue.Windows.slnx || exit 1
echo "ok    build and headless tests"
# --no-build: drive the app that was just built.
ONLYCUE_UI_TESTS=1 dotnet test windows/OnlyCue.App.UITests --no-build || exit 1
echo "ok    ui tests"

scripts/dev/verify-record.sh finish core "$tested_core"
scripts/dev/verify-record.sh finish windows "$tested_windows"
