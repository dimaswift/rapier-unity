#!/bin/bash
# Keep the source project available to the interactive editor while Unity runs.
set -euo pipefail
cd "$(dirname "$0")/.."
mode="${1:---build}"
case "$mode" in
  --build|--capture|--verify-only) ;;
  *) echo "Usage: $0 [--build|--capture|--verify-only]" >&2; exit 2 ;;
esac
mkdir -p Builds
export THREADMILL_PLAYER="$PWD/Builds/Threadmill.app"
if [[ "$mode" != --verify-only ]]; then
    editor="${UNITY_EDITOR:-/Applications/Unity/Hub/Editor/6000.7.0f1/Unity.app}"
    unity="$editor/Contents/MacOS/Unity"
    if [[ ! -x "$unity" ]]; then echo "Set UNITY_EDITOR to the path to Unity.app" >&2; exit 1; fi
    if pgrep -f '[T]hreadmill[.]app/Contents/MacOS/RapierECS' > /dev/null; then
        echo "Close the running Threadmill player before rebuilding it." >&2
        exit 1
    fi
    stage="$(mktemp -d "$PWD/Builds/Threadmill-project.XXXXXX")"
    trap 'rm -rf -- "$stage"' EXIT
    rsync -a --exclude 'Native~' --exclude '.DS_Store' Assets Packages ProjectSettings "$stage/"
    "$unity" -batchmode -quit -projectPath "$stage" -executeMethod ShowcaseBuild.Build -logFile "$PWD/Builds/player.log"
fi
codesign --verify --deep --strict "$THREADMILL_PLAYER"
test -f "$THREADMILL_PLAYER/Contents/PlugIns/ARM64/librapier_unity.dylib"
if [[ "$mode" == --capture ]]; then
    export THREADMILL_CAPTURE="$PWD/Builds/Captures"
    "$THREADMILL_PLAYER/Contents/MacOS/RapierECS" -screen-width 1440 -screen-height 810 -screen-fullscreen 0 -logFile "$PWD/Builds/qa.log"
fi
if [[ "$mode" != --build ]]; then
    python3 Tools/verify-demo.py
fi
