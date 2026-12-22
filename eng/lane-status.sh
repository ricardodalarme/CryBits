#!/usr/bin/env bash
set -euo pipefail
root="$(git rev-parse --show-toplevel)"
cd "$root"
integration="$(tr -d '[:space:]' < "$root/eng/integration-branch" 2>/dev/null || true)"
integration="${integration:-new-architecture}"
[[ "$integration" != "main" ]] || { echo "integration branch must not be main" >&2; exit 1; }
git worktree list
echo
for dir in "$root"/.slim/worktrees/*/; do
  [[ -d "$dir" ]] || continue
  slug="$(basename "$dir")"
  branch="$(git -C "$dir" rev-parse --abbrev-ref HEAD 2>/dev/null || echo '?')"
  ahead="$(git -C "$dir" rev-list --count "$integration..$branch" 2>/dev/null || echo 0)"
  dirty="$(git -C "$dir" status --porcelain 2>/dev/null | wc -l | tr -d ' ')"
  printf '%-24s %-32s ahead=%-4s dirty=%s\n' "$slug" "$branch" "$ahead" "$dirty"
done
