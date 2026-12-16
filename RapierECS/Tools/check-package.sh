#!/bin/bash
# A new Unity consumer compiled from the public README at every invocation.
set -euo pipefail
cd "$(dirname "$0")/.."
exec python3 Tools/check-package.py "$@"
