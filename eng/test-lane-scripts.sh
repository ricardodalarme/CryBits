#!/usr/bin/env bash
# Throwaway-repository test for the lane scripts. Never touches this repository.
set -euo pipefail

# A caller such as a Git hook exports GIT_DIR and friends, which override `git -C`.
unset $(git rev-parse --local-env-vars)
export GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
integration="$(tr -d '[:space:]' < "$root/eng/integration-branch" 2>/dev/null || true)"
integration="${integration:-new-architecture}"

tmp="$(mktemp -d)"
tmp="$(cd "$tmp" && pwd -P)"
trap 'rm -rf "$tmp"' EXIT
export GIT_CEILING_DIRECTORIES="$tmp"

# `set -e` ignores `! cmd`, and bash 3.2 also ignores a failing `[[ ]]`, so every
# assertion fails explicitly.
fail() {
  echo "FAIL: $*" >&2
  exit 1
}

repo="$tmp/repo"
lanes="$repo/.slim/worktrees"
mkdir -p "$repo/eng"
cp "$root/eng/lane-new.sh" "$root/eng/lane-finish.sh" "$root/eng/lane-status.sh" \
  "$root/eng/integration-branch" "$repo/eng/"
chmod +x "$repo/eng"/*.sh
printf '.slim/\n' > "$repo/.gitignore"

cat > "$repo/eng/gates.sh" <<'STUB'
#!/usr/bin/env bash
echo "stub gates ok"
STUB
chmod +x "$repo/eng/gates.sh"

git -C "$repo" init -q -b main
git -C "$repo" config user.email test@example.com
git -C "$repo" config user.name test
git -C "$repo" config commit.gpgsign false
git -C "$repo" config advice.detachedHead false
git -C "$repo" config rebase.updateRefs true

sha() { git -C "$repo" rev-parse --verify "$1"; }

# commit <directory> <file>: add one commit that creates <file>.
commit() {
  echo "$2" > "$1/$2"
  git -C "$1" add -A
  git -C "$1" commit -q -m "add $2"
}

new_lane() { (cd "$repo" && ./eng/lane-new.sh "$@" >/dev/null); }
finish() { (cd "$repo" && ./eng/lane-finish.sh "$1" 2>&1); }

accept() {
  local out
  out="$(finish "$1")" || fail "lane-finish refused $1: $out"
}

# refuse <slug> <message>: lane-finish fails for that reason and moves no branch.
refuse() {
  local before out
  before="$(git -C "$repo" for-each-ref refs/heads)"
  if out="$(finish "$1")"; then fail "lane-finish accepted $1"; fi
  grep -q "$2" <<<"$out" || fail "lane-finish refused $1 for another reason: $out"
  [[ "$(git -C "$repo" for-each-ref refs/heads)" == "$before" ]] || fail "refusing $1 moved a branch"
}

# drop_base_sha <slug>: make the lane look like one recorded before base commits were.
drop_base_sha() {
  python3 - "$repo/.slim/worktrees.json" "$1" <<'PY'
import json, sys
meta, slug = sys.argv[1:]
data = json.load(open(meta))
for lane in data['lanes']:
    if lane['slug'] == slug:
        del lane['baseSha']
json.dump(data, open(meta, 'w'))
PY
}

commit "$repo" base.txt
git -C "$repo" checkout -q -b "$integration"
commit "$repo" integration.txt
main_before="$(sha main)"

# 1. lane-new defaults to the integration branch and records the base commit.
new_lane demo
[[ -d "$lanes/demo" ]] || fail "no demo worktree"
[[ "$(sha feat/demo)" == "$(sha "$integration")" ]] || fail "demo is not based on $integration"
grep -q "\"baseSha\": \"$(sha "$integration")\"" "$repo/.slim/worktrees.json" || fail "base commit not recorded"

# 2. lane-finish accepts a lane after the integration branch advanced, and moves no
#    other branch, even with rebase.updateRefs set.
commit "$lanes/demo" feature.txt
git -C "$repo" branch bookmark feat/demo
bookmark_before="$(sha bookmark)"
commit "$repo" advance.txt
advance_commit="$(sha HEAD)"
accept demo
[[ "$(sha bookmark)" == "$bookmark_before" ]] || fail "rebase moved another branch"
[[ "$(sha main)" == "$main_before" ]] || fail "main moved"
git -C "$repo" merge-base --is-ancestor "$advance_commit" "$integration" || fail "advance commit lost"
[[ "$(git -C "$repo" show "$integration:feature.txt")" == "feature.txt" ]] || fail "feature not integrated"
if git -C "$repo" show-ref --verify --quiet refs/heads/feat/demo; then fail "feat/demo survived"; fi
[[ ! -d "$lanes/demo" ]] || fail "demo worktree survived"
python3 - "$repo/.slim/worktrees.json" <<'PY'
import json, sys
lanes = {lane['slug']: lane for lane in json.load(open(sys.argv[1]))['lanes']}
assert lanes['demo']['status'] == 'archived', lanes['demo']
PY

# 3. A lane already rebased onto the integration branch by hand is accepted.
new_lane rebased
commit "$lanes/rebased" rebased.txt
commit "$repo" advance2.txt
git -C "$lanes/rebased" rebase -q --no-update-refs "$integration"
accept rebased

# main now has a commit of its own.
git -C "$repo" checkout -q main
commit "$repo" mainonly.txt
git -C "$repo" checkout -q "$integration"

# 4. Lanes not based on the integration branch are refused.
git -C "$repo" worktree add -q -b feat/offbase "$lanes/offbase" main
commit "$lanes/offbase" offbase.txt
refuse offbase "has no recorded base"

new_lane frommain main
commit "$lanes/frommain" frommain.txt
refuse frommain "is not an ancestor of $integration"

new_lane reset
git -C "$lanes/reset" reset -q --hard main
commit "$lanes/reset" reset.txt
refuse reset "is not an ancestor of feat/reset"

new_lane merged
commit "$lanes/merged" merged.txt
git -C "$lanes/merged" merge -q --no-edit main
refuse merged "carries commits from main"

# main may also run ahead of the integration branch, so it contains the lane base.
git -C "$repo" branch -q -f main "$integration"
git -C "$repo" checkout -q main
commit "$repo" mainahead.txt
git -C "$repo" checkout -q "$integration"
new_lane ahead
git -C "$lanes/ahead" reset -q --hard main
refuse ahead "carries commits from main"

# 5. The worktree must have its own branch checked out.
new_lane switched
commit "$lanes/switched" switched.txt
git -C "$lanes/switched" checkout -q -b other
commit "$lanes/switched" other.txt
refuse switched "does not have feat/switched checked out"
git -C "$lanes/switched" checkout -q --detach feat/switched
refuse switched "does not have feat/switched checked out"

# 6. A lane without a recorded base commit must be on top of the integration branch.
new_lane old
commit "$lanes/old" old.txt
drop_base_sha old
commit "$repo" advance3.txt
refuse old "has no recorded base"
git -C "$lanes/old" rebase -q --no-update-refs "$integration"
accept old

# 6b. Several lanes land together, with one gate run, from any worktree.
new_lane batch1
new_lane batch2
commit "$lanes/batch1" batch1.txt
commit "$lanes/batch2" batch2.txt
(cd "$lanes/batch2" && ./eng/lane-finish.sh batch1 batch2 >/dev/null 2>&1) || fail "lane-finish refused a batch"
[[ -f "$repo/batch1.txt" && -f "$repo/batch2.txt" ]] || fail "batch did not land"
[[ ! -d "$lanes/batch1" && ! -d "$lanes/batch2" ]] || fail "batch lanes were not cleaned up"

# 6c. --keep lands the work and leaves every lane open on the new tip.
new_lane keep1
new_lane keep2
commit "$lanes/keep1" keep1.txt
commit "$lanes/keep2" keep2.txt
(cd "$repo" && ./eng/lane-finish.sh --keep keep1 keep2 >/dev/null 2>&1) || fail "lane-finish refused --keep"
[[ -f "$repo/keep1.txt" && -f "$repo/keep2.txt" ]] || fail "kept lanes did not land"
for lane in keep1 keep2; do
  [[ "$(sha "feat/$lane")" == "$(sha "$integration")" ]] || fail "$lane is not on the new tip"
done
for lane in keep1 keep2; do
  commit "$lanes/$lane" "$lane-more.txt"
  accept "$lane"
done

# 7. lane-status counts against the integration branch.
new_lane statuslane
commit "$lanes/statuslane" status.txt
status_out="$(cd "$repo" && ./eng/lane-status.sh)"
grep -q "statuslane.*ahead=1" <<<"$status_out" || fail "wrong lane status: $status_out"

# 8. main is never accepted as the integration branch.
echo main > "$repo/eng/integration-branch"
git -C "$repo" commit -q -am "point at main"
for script in "lane-new.sh refused" "lane-finish.sh statuslane" "lane-status.sh"; do
  # shellcheck disable=SC2086
  if out="$(cd "$repo" && ./eng/$script 2>&1)"; then fail "$script accepted main"; fi
  grep -q "must not be main" <<<"$out" || fail "$script failed for another reason: $out"
done

echo "lane script tests passed"
