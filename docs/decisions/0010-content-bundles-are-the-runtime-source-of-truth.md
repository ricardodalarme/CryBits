# ADR-010: Content bundles are the runtime source of truth

**Status:** accepted · 2026-10-23

Authored JSON is an editor/authoring format. The runtime consumes immutable,
content-addressed `ContentBundle` revisions. Editors publish through the content
service; they never mutate a running server catalog.

**Why:** validation, rollback, audit, deterministic builds, and safe multi-user
editing are impossible with live dictionary mutation.
