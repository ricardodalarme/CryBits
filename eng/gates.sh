#!/usr/bin/env bash
# Full local gate for a worktree or the main checkout.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root"

# The gate uses no compiler server (UseSharedCompilation=false): every compile runs its own
# compiler, so the wire generator is always loaded fresh from this worktree. A server left
# over from other builds is stopped only when no other lane is active: shutdown stops every
# checkout's compiler.
common_root="$(dirname "$(git rev-parse --path-format=absolute --git-common-dir)")"
other_lanes=0
if [[ -f "$common_root/.slim/worktrees.json" ]]; then
  other_lanes="$(python3 - "$root" "$common_root/.slim/worktrees.json" <<'PY'
import json, os, sys
root, meta = sys.argv[1], sys.argv[2]
try:
    lanes = json.load(open(meta)).get("lanes", [])
except Exception:
    print(0)
    raise SystemExit
here = os.path.realpath(root)
active = [
    lane for lane in lanes
    if lane.get("status") == "active"
    and os.path.realpath(lane.get("path", "")) != here
    and os.path.isdir(lane.get("path", ""))
]
print(1 if active else 0)
PY
)"
elif [[ -d "$common_root/.slim/worktrees" ]]; then
  for dir in "$common_root"/.slim/worktrees/*/; do
    [[ -d "$dir" ]] || continue
    if [[ "$(cd "$dir" && pwd -P)" != "$root" ]]; then
      other_lanes=1
      break
    fi
  done
fi
if [[ "$other_lanes" == "1" ]]; then
  echo "==> keeping compiler server (other lanes active)" >&2
else
  dotnet build-server shutdown >/dev/null 2>&1 || true
fi

echo "==> build: $root"
dotnet build CryBits.slnx -c Debug --nologo -p:UseSharedCompilation=false

echo "==> test: $root"
dotnet test CryBits.slnx -c Debug --no-build --nologo

if [[ "${ENGINE_FORMAT:-0}" == "1" ]]; then
  echo "==> format: target projects"
  while IFS= read -r project; do
    dotnet format "$project" --verify-no-changes --no-restore
  done < <(find src tests -maxdepth 2 -name 'CryBits.*.csproj' -not -path 'src/legacy/*' | sort)
fi

echo "==> lane scripts"
bash "$root/eng/test-lane-scripts.sh"

echo "==> dependency guard"
if grep -R "CryBits.Legacy" src --include='CryBits.*.csproj' --exclude-dir=legacy 2>/dev/null; then
  echo "ERROR: target projects must not reference legacy projects." >&2
  exit 1
fi

if grep -R -E "SFML|Iguina|MemoryPack" src --include='*.cs' --exclude-dir=legacy 2>/dev/null; then
  echo "ERROR: forbidden legacy dependency in target sources." >&2
  exit 1
fi

echo "==> gates passed"
