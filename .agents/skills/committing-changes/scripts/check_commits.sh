#!/usr/bin/env bash
# Checks commits since the integration branch: linear, conventional, no local files.
# Usage: check_commits.sh [base]
set -euo pipefail

root="$(git rev-parse --show-toplevel)"
base="${1:-$(tr -d '[:space:]' < "$(dirname "$(git rev-parse --path-format=absolute --git-common-dir)")/.work/eng/integration-branch")}"
git rev-parse --verify --quiet "$base^{commit}" >/dev/null || { echo "base not found: $base" >&2; exit 2; }

failed=0
fail() { echo "FAIL $1" >&2; failed=1; }

pattern='^(feat|fix|refactor|perf|test|docs|build|ci|chore|style|revert)(\([a-z0-9._/-]+\))?!?: [^A-Z ].*[^. ]$'
count=0
while read -r sha; do
  [[ -n "$sha" ]] || continue
  count=$((count + 1))
  subject="$(git log -1 --format=%s "$sha")"
  short="${sha:0:8}"
  [[ "$subject" =~ $pattern ]] || fail "$short not 'type(scope): lowercase summary': $subject"
  (( ${#subject} <= 72 )) || fail "$short subject has ${#subject} characters, limit 72: $subject"
  [[ "$(git log -1 --format=%P "$sha" | wc -w)" -le 1 ]] || fail "$short is a merge commit: rebase instead"
  files="$(git diff-tree --no-commit-id --name-only --diff-filter=AM -r "$sha" | grep -E '^(\.work|\.opencode|\.claude|artifacts)/' || true)"
  [[ -z "$files" ]] || fail "$short adds local files: $files"
done < <(git rev-list --reverse "$base..HEAD")

git merge-base --is-ancestor "$base" HEAD || echo "note: $base moved on; rebase before integrating" >&2
[[ -z "$(git status --porcelain)" ]] || fail "uncommitted changes in the worktree"
(( failed == 0 )) || exit 1
echo "ok: $count commits since $base"
