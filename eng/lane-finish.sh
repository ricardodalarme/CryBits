#!/usr/bin/env bash
# Rebase a lane onto the integration branch, run gates, and fast-forward it. No merge commits.
set -euo pipefail

slug="${1:?usage: lane-finish.sh <slug>}"
root="$(git rev-parse --show-toplevel)"
cd "$root"

integration="$(tr -d '[:space:]' < "$root/eng/integration-branch" 2>/dev/null || true)"
integration="${integration:-new-architecture}"

git show-ref --verify --quiet "refs/heads/$integration" || {
  echo "integration branch not found: $integration" >&2
  exit 1
}

branch="feat/$slug"
path="$root/.slim/worktrees/$slug"

[[ -d "$path" ]] || { echo "worktree not found: $path" >&2; exit 1; }

if [[ -n "$(git -C "$path" status --porcelain)" ]]; then
  echo "lane has uncommitted changes; commit or discard them first" >&2
  git -C "$path" status --short
  exit 1
fi

if [[ -n "$(git status --porcelain)" ]]; then
  echo "integration checkout is dirty; refusing to integrate" >&2
  git status --short
  exit 1
fi

recorded_base="$(python3 - "$root/.slim/worktrees.json" "$slug" <<'PY'
import json, sys
meta, slug = sys.argv[1], sys.argv[2]
try:
    lanes = json.load(open(meta)).get('lanes', [])
except Exception:
    print('')
    raise SystemExit
for lane in lanes:
    if lane.get('slug') == slug:
        print(lane.get('base') or '')
        break
PY
)"
if [[ -n "$recorded_base" ]]; then
  if [[ "$recorded_base" != "$integration" ]]; then
    echo "lane $branch was based on $recorded_base, not the integration branch $integration" >&2
    exit 1
  fi
elif ! git merge-base --is-ancestor "$integration" "$branch"; then
  echo "lane $branch is not based on the integration branch $integration" >&2
  echo "recreate the lane from $integration or rebase the branch onto it first" >&2
  exit 1
fi

if [[ "$(git rev-list --count "$integration..$branch")" == "0" ]]; then
  echo "lane has no commits ahead of $integration" >&2
  exit 1
fi

echo "==> rebase $branch onto $integration"
git -C "$path" rebase "$integration"

echo "==> lane gates"
(cd "$path" && ./eng/gates.sh)

echo "==> fast-forward $integration"
git checkout "$integration"
git merge --ff-only "$branch"

echo "==> $integration gates"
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
