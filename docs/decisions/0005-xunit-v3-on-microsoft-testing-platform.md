# ADR-005: xUnit v3 on Microsoft.Testing.Platform

**Status:** accepted · 2026-10-23

Tests use `xunit.v3` and the `Microsoft.Testing.Platform` runner, opted in via
`global.json`. Test projects are executables.

**Why:** the .NET 10+ SDK no longer supports the VSTest target for MTP projects;
MTP is the supported path and works uniformly on Linux, Windows, and macOS.
