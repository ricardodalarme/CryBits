#!/usr/bin/env bash
# Rebase a lane onto main, run gates, and fast-forward main. No merge commits.
set -euo pipefail

slug="${1:?usage: lane-finish.sh <slug>}"
root="$(git rev-parse --show-toplevel)"
cd "$root"

branch="feat/$slug"
path="$root/.slim/worktrees/$slug"

[[ -d "$path" ]] || { echo "worktree not found: $path" >&2; exit 1; }

if [[ -n "$(git -C "$path" status --porcelain)" ]]; then
  echo "lane has uncommitted changes; commit or discard them first" >&2
  git -C "$path" status --short
  exit 1
fi

if [[ -n "$(git status --porcelain)" ]]; then
  echo "main checkout is dirty; refusing to integrate" >&2
  git status --short
  exit 1
fi

if [[ "$(git rev-list --count "main..$branch")" == "0" ]]; then
  echo "lane has no commits ahead of main" >&2
  exit 1
fi

echo "==> rebase $branch onto main"
git -C "$path" rebase main

echo "==> lane gates"
(cd "$path" && ./eng/gates.sh)

echo "==> fast-forward main"
git checkout main
git merge --ff-only "$branch"

echo "==> main gates"
./eng/gates.sh

echo "==> cleanup"
git worktree remove "$path"
git branch -d "$branch"
python3 - "$root" "$slug" <<'PY'
import json, sys
from datetime import datetime, timezone
from pathlib import Path
root, slug = sys.argv[1:]
meta = Path(root) / '.slim' / 'worktrees.json'
if meta.exists():
    data = json.loads(meta.read_text())
    data['updatedAt'] = datetime.now(timezone.utc).isoformat()
    for lane in data.get('lanes', []):
        if lane.get('slug') == slug:
            lane['status'] = 'archived'
    meta.write_text(json.dumps(data, indent=2) + '\n')
PY

echo "merged: $branch"
