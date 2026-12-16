#!/bin/bash
# Test a throwaway copy of the complete Unity project, leaving the open editor alone.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p Builds
editor="${UNITY_EDITOR:-/Applications/Unity/Hub/Editor/6000.7.0f1/Unity.app}"
stage="$(mktemp -d "$PWD/Builds/Embedded-test.XXXXXX")"
trap 'rm -rf -- "$stage"' EXIT
rsync -a --exclude 'Native~' --exclude '.DS_Store' Assets Packages ProjectSettings "$stage/"
"$editor/Contents/MacOS/Unity" -batchmode -nographics -projectPath "$stage" -runTests \
    -testPlatform EditMode -testFilter Rapier2D -testResults "$PWD/Builds/tests.xml" -logFile "$PWD/Builds/tests.log"
python3 - <<'PY'
import xml.etree.ElementTree as ET
root=ET.parse("Builds/tests.xml").getroot()
assert root.get("result")=="Passed" and int(root.get("passed"))>=17,root.attrib
print(root.get("passed"),"embedded tests passed")
PY
