#!/usr/bin/env bash
# Create an isolated worktree lane for a tracked ticket.
set -euo pipefail

slug="${1:?usage: lane-new.sh <slug> [base]}"

root="$(dirname "$(git rev-parse --path-format=absolute --git-common-dir)")"
cd "$root"

integration="$(tr -d '[:space:]' < "$root/eng/integration-branch" 2>/dev/null || true)"
integration="${integration:-new-architecture}"
[[ "$integration" != "main" ]] || { echo "integration branch must not be main" >&2; exit 1; }
base="${2:-$integration}"

[[ "$slug" =~ ^[a-z0-9][a-z0-9-]*$ ]] || { echo "invalid slug: $slug" >&2; exit 1; }
git show-ref --verify --quiet "refs/heads/$base" || { echo "base branch not found: $base" >&2; exit 1; }

branch="feat/$slug"
path="$root/.slim/worktrees/$slug"

if git show-ref --verify --quiet "refs/heads/$branch"; then
  echo "branch already exists: $branch" >&2
  exit 1
fi

if [[ -e "$path" ]]; then
  echo "worktree path already exists: $path" >&2
  exit 1
fi

git worktree add -b "$branch" "$path" "$base"
# lane-finish checks the commit, not the branch name: a lane can be reset onto another one.
base_sha="$(git rev-parse --verify "refs/heads/$branch")"
mkdir -p "$root/.slim"

# Tools that read .claude/skills need the untracked link in every worktree.
if [[ -L "$root/.claude/skills" && ! -e "$path/.claude" ]]; then
  mkdir -p "$path/.claude"
  ln -s ../.agents/skills "$path/.claude/skills"
fi

python3 - "$root" "$slug" "$branch" "$path" "$base" "$base_sha" <<'PY'
import json, sys
from datetime import datetime, timezone
from pathlib import Path
root, slug, branch, path, base, base_sha = sys.argv[1:]
meta = Path(root) / '.slim' / 'worktrees.json'
data = {'version': '1.0.0', 'updatedAt': datetime.now(timezone.utc).isoformat(), 'lanes': []}
if meta.exists():
    data = json.loads(meta.read_text())
data['updatedAt'] = datetime.now(timezone.utc).isoformat()
data['lanes'] = [lane for lane in data.get('lanes', []) if lane.get('slug') != slug]
data['lanes'].append({
    'slug': slug,
    'branch': branch,
    'path': path,
    'base': base,
    'baseSha': base_sha,
    'purpose': '',
    'owner': 'orchestrator',
    'status': 'active',
    'areas': [],
    'createdAt': datetime.now(timezone.utc).isoformat(),
})
meta.write_text(json.dumps(data, indent=2) + '\n')
PY

echo "lane ready: $path"
echo "branch:    $branch"
