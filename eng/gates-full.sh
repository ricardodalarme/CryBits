#!/usr/bin/env bash
# Run the full gate on the integration branch tip, in its own worktree so landing can continue.
set -euo pipefail

root="$(dirname "$(git rev-parse --path-format=absolute --git-common-dir)")"
integration="$(tr -d '[:space:]' < "$root/eng/integration-branch")"
tree="$root/.slim/full-gate"
tip="$(git -C "$root" rev-parse "refs/heads/$integration")"

[[ -d "$tree" ]] || git -C "$root" worktree add -q --detach "$tree" "$tip"
git -C "$tree" checkout -q --detach "$tip"
echo "==> full gate on $integration at ${tip:0:8}"
"$tree/eng/gates.sh"
