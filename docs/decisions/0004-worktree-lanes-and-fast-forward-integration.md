# ADR-004: Worktree lanes and fast-forward integration

**Status:** accepted · 2026-10-23

Every work package runs in its own worktree and branch. Integration is
`rebase main` followed by `git merge --ff-only`. Merge commits are forbidden.

**Why:** clean linear history, isolated parallel work, and a simple rule for
review and rollback.
