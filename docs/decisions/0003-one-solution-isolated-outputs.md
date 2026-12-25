# ADR-003: One solution, isolated outputs

**Status:** accepted · 2026-10-23

`CryBits.slnx` contains every project. Projects use `UseArtifactsOutput` under
`artifacts/`. No project writes into another project's output folder.

**Why:** one build command for CI and developers.
