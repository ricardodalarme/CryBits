# ADR-010: Content bundles are the runtime source of truth

**Status:** accepted · 2026-10-23

Authored JSON is an editor/authoring format. The runtime consumes immutable,
content-addressed `ContentBundle` revisions. Editors change the game folder;
they never mutate a running server catalog. (There is no content service any more, see
[ADR-064](0064-content-is-a-local-folder-first.md).)

**Why:** validation, rollback, audit, deterministic builds, and safe multi-user
editing are impossible with live dictionary mutation.
