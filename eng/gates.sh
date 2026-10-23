#!/usr/bin/env bash
# Full local gate for a worktree or the main checkout.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root"

# Roslyn caches analyzer load contexts per compiler server. Reset it so the wire
# generator reloads its Protocol.Schema dependency when .cbs files are present.
dotnet build-server shutdown >/dev/null 2>&1 || true

echo "==> build: $root"
dotnet build CryBits.slnx -c Debug --nologo

echo "==> test: $root"
dotnet test CryBits.slnx -c Debug --no-build --nologo

if [[ "${ENGINE_FORMAT:-0}" == "1" ]]; then
  echo "==> format: target projects"
  while IFS= read -r project; do
    dotnet format "$project" --verify-no-changes --no-restore
  done < <(find src tests -maxdepth 2 -name 'CryBits.*.csproj' -not -path 'src/legacy/*' | sort)
fi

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
