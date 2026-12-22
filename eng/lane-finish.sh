#!/usr/bin/env bash
# Rebase a lane onto the integration branch, run gates, and fast-forward it. No merge commits.
set -euo pipefail

slug="${1:?usage: lane-finish.sh <slug>}"
root="$(git rev-parse --show-toplevel)"
cd "$root"

integration="$(tr -d '[:space:]' < "$root/eng/integration-branch" 2>/dev/null || true)"
integration="${integration:-new-architecture}"
[[ "$integration" != "main" ]] || { echo "integration branch must not be main" >&2; exit 1; }

git show-ref --verify --quiet "refs/heads/$integration" || {
  echo "integration branch not found: $integration" >&2
  exit 1
}

branch="feat/$slug"
path="$root/.slim/worktrees/$slug"

[[ -d "$path" ]] || { echo "worktree not found: $path" >&2; exit 1; }

head_ref="$(git -C "$path" symbolic-ref --quiet HEAD || true)"
if [[ "$head_ref" != "refs/heads/$branch" ]]; then
  echo "worktree $path does not have $branch checked out (HEAD: ${head_ref:-detached})" >&2
  exit 1
fi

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

base_sha="$(python3 - "$root/.slim/worktrees.json" "$slug" <<'PY'
import json, sys
meta, slug = sys.argv[1], sys.argv[2]
try:
    lanes = json.load(open(meta)).get('lanes', [])
except Exception:
    print('')
    raise SystemExit
for lane in lanes:
    if lane.get('slug') == slug:
        print(lane.get('baseSha') or '')
        break
PY
)"
if [[ -n "$base_sha" ]]; then
  # The integration branch may have advanced since, so the lane only has to share its base.
  for ref in "$branch" "$integration"; do
    git merge-base --is-ancestor "$base_sha" "refs/heads/$ref" || {
      echo "lane base $base_sha is not an ancestor of $ref" >&2
      echo "recreate the lane from $integration or rebase the branch onto it first" >&2
      exit 1
    }
  done
elif ! git merge-base --is-ancestor "$integration" "$branch"; then
  echo "lane $branch has no recorded base and is not on top of the integration branch $integration" >&2
  echo "recreate the lane from $integration or rebase the branch onto it first" >&2
  exit 1
fi

# Checked before the rebase, which would give these commits new identities.
for ref in refs/heads/main refs/remotes/origin/main; do
  git show-ref --verify --quiet "$ref" || continue
  all="$(git rev-list --count "$integration..$branch")"
  without="$(git rev-list --count "$integration..$branch" "^$ref")"
  if [[ "$all" != "$without" ]]; then
    echo "lane $branch carries commits from ${ref#refs/*/} that are not on $integration" >&2
    exit 1
  fi
done

if [[ "$(git rev-list --count "$integration..$branch")" == "0" ]]; then
  echo "lane has no commits ahead of $integration" >&2
  exit 1
fi

echo "==> rebase $branch onto $integration"
# rebase.updateRefs would move other local branches that point into the lane.
git -C "$path" rebase --no-update-refs "$integration"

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
