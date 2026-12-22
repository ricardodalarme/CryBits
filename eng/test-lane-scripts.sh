#!/usr/bin/env bash
# Throwaway-repository test for the lane scripts. Never touches this repository.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
integration="$(tr -d '[:space:]' < "$root/eng/integration-branch" 2>/dev/null || true)"
integration="${integration:-new-architecture}"

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

repo="$tmp/repo"
mkdir -p "$repo/eng"
cp "$root/eng/lane-new.sh" "$root/eng/lane-finish.sh" "$root/eng/lane-status.sh" \
  "$root/eng/integration-branch" "$repo/eng/"
chmod +x "$repo/eng"/*.sh
printf '.slim/\n' > "$repo/.gitignore"

cat > "$repo/eng/gates.sh" <<'EOF'
#!/usr/bin/env bash
echo "stub gates ok"
EOF
chmod +x "$repo/eng/gates.sh"

git -C "$repo" init -q -b main
git -C "$repo" config user.email test@example.com
git -C "$repo" config user.name test
git -C "$repo" config commit.gpgsign false
git -C "$repo" config advice.detachedHead false

echo base > "$repo/file.txt"
git -C "$repo" add -A
git -C "$repo" commit -q -m "initial branch"
main_before="$(git -C "$repo" rev-parse main)"

git -C "$repo" checkout -q -b "$integration"
echo integration >> "$repo/file.txt"
git -C "$repo" add -A
git -C "$repo" commit -q -m "integration commit"

# 1. lane-new defaults to the integration branch.
(cd "$repo" && ./eng/lane-new.sh demo >/dev/null)
[[ -d "$repo/.slim/worktrees/demo" ]]
[[ "$(git -C "$repo" rev-parse feat/demo)" == "$(git -C "$repo" rev-parse "$integration")" ]]
[[ "$(git -C "$repo" rev-parse main)" == "$main_before" ]]

echo work > "$repo/.slim/worktrees/demo/feature.txt"
git -C "$repo/.slim/worktrees/demo" add feature.txt
git -C "$repo/.slim/worktrees/demo" commit -q -m "feat: demo change"

# The integration branch can advance after the lane was created.
echo advance > "$repo/advance.txt"
git -C "$repo" add advance.txt
git -C "$repo" commit -q -m "advance integration"
advance_commit="$(git -C "$repo" rev-parse HEAD)"

# 2. lane-finish fast-forwards the integration branch and leaves main alone.
(cd "$repo" && ./eng/lane-finish.sh demo >/dev/null)
[[ "$(git -C "$repo" rev-parse main)" == "$main_before" ]]
[[ -n "$(git -C "$repo" log --format=%s "$integration" | grep "feat: demo change" || true)" ]]
git -C "$repo" merge-base --is-ancestor "$advance_commit" "$integration"
! git -C "$repo" show-ref --verify --quiet "refs/heads/feat/demo"
[[ ! -d "$repo/.slim/worktrees/demo" ]]
[[ "$(git -C "$repo" show "$integration:feature.txt")" == "work" ]]
python3 - "$repo/.slim/worktrees.json" <<'PY'
import json, sys
lanes = {lane['slug']: lane for lane in json.load(open(sys.argv[1]))['lanes']}
assert lanes['demo']['status'] == 'archived', lanes['demo']
PY

# 3. lane-finish refuses a lane that was not based on the integration branch.
git -C "$repo" checkout -q main
echo offbase > "$repo/offbase.txt"
git -C "$repo" add offbase.txt
git -C "$repo" commit -q -m "off-base commit"
git -C "$repo" worktree add -q -b feat/offbase "$repo/.slim/worktrees/offbase" main
echo x > "$repo/.slim/worktrees/offbase/x.txt"
git -C "$repo/.slim/worktrees/offbase" add x.txt
git -C "$repo/.slim/worktrees/offbase" commit -q -m "chore: off base"
if (cd "$repo" && ./eng/lane-finish.sh offbase >/dev/null 2>&1); then
  echo "lane-finish accepted a lane not based on $integration" >&2
  exit 1
fi
[[ "$(git -C "$repo" rev-parse main)" != "$(git -C "$repo" rev-parse "$integration")" ]]
git -C "$repo" show-ref --verify --quiet "refs/heads/feat/offbase"

# A lane created explicitly from another branch is refused by its recorded base.
(cd "$repo" && ./eng/lane-new.sh frommain main >/dev/null)
echo y > "$repo/.slim/worktrees/frommain/y.txt"
git -C "$repo/.slim/worktrees/frommain" add y.txt
git -C "$repo/.slim/worktrees/frommain" commit -q -m "chore: from wrong base"
if (cd "$repo" && ./eng/lane-finish.sh frommain >/dev/null 2>&1); then
  echo "lane-finish accepted a lane created from another base" >&2
  exit 1
fi

# 4. lane-status counts against the integration branch.
git -C "$repo" checkout -q "$integration"
git -C "$repo" worktree add -q -b feat/statuslane "$repo/.slim/worktrees/statuslane" "$integration"
echo s > "$repo/.slim/worktrees/statuslane/s.txt"
git -C "$repo/.slim/worktrees/statuslane" add s.txt
git -C "$repo/.slim/worktrees/statuslane" commit -q -m "test: status lane"
status_out="$(cd "$repo" && ./eng/lane-status.sh)"
echo "$status_out" | grep -q "statuslane.*ahead=1"

# 5. No lane script names the old integration branch literally.
for script in lane-new.sh lane-finish.sh lane-status.sh; do
  if grep -Eq '(^|[^a-z-])main([^a-z-]|$)' "$root/eng/$script"; then
    echo "$script still references the wrong integration branch" >&2
    exit 1
  fi
done

echo "lane script tests passed"
