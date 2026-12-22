#!/usr/bin/env bash
# Landing gate: build everything, test only what the change since <base> can affect.
# The full gate (eng/gates-full.sh) runs behind it.
set -euo pipefail

base="${1:?usage: gates-fast.sh <base-ref>}"
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root"

echo "==> build: $root"
dotnet build CryBits.slnx -c Debug --nologo

tests="$(python3 "$root/eng/affected-tests.py" "$base")"
mkdir -p "$root/artifacts"
filter="$root/artifacts/affected.slnf"
python3 - "$filter" $tests <<'PY'
import json, pathlib, sys
pathlib.Path(sys.argv[1]).write_text(json.dumps(
    {"solution": {"path": "../CryBits.slnx", "projects": sys.argv[2:]}}, indent=2) + "\n")
PY

echo "==> test: $(echo "$tests" | wc -l | tr -d ' ') affected project(s)"
dotnet test --solution "$filter" -c Debug --no-build --nologo

if git diff --name-only "$base...HEAD" | grep -q '^eng/'; then
  echo "==> lane scripts"
  bash "$root/eng/test-lane-scripts.sh"
fi

echo "==> fast gate passed"
