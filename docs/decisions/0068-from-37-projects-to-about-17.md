# ADR-068: From 37 projects to about 17

**Status:** accepted · 2026-12-22

**Replaces:** the 37-project layout in the archived specification

Projects exist where something ships or deploys separately, or where a boundary
needs the compiler to enforce it. Otherwise use folders. The layout is in
[the overview](../architecture/README.md#projects).

**Why.** 37 projects for one product slows builds, multiplies lock files and makes
the code harder to learn.

**Consequences.** Boundaries that disappear as project edges are kept as
architecture tests. The move happens after the playable slice, to avoid
conflicting with open lanes.
