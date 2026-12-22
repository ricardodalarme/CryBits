# ADR-003: One solution, isolated outputs

**Status:** accepted · 2026-10-23

`CryBits.slnx` contains both legacy and target projects. Target projects use
`UseArtifactsOutput` under `artifacts/`; legacy projects keep their existing
`Build/` output until cutover. No project writes into another project's output
folder.

**Why:** one build command for CI and developers, without forcing a risky
output-layout change on the legacy launcher.
