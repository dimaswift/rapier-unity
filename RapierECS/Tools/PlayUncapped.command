#!/bin/bash
# Optional profiling mode. Display Link is selected by Unity before C# startup.
set -eu
cd "$(dirname "$0")"
app="$PWD/Threadmill.app"
if [[ ! -d "$app" ]]; then app="$PWD/../Builds/Threadmill.app"; fi
exec /usr/bin/open -n --env UNITY_USE_METAL_DISPLAY_LINK=0 "$app" --args -threadmill-uncapped "$@"
