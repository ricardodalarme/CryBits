# ADR-002: Stay on .NET 11 RC2 until GA is installed

**Status:** accepted · 2026-10-23

The repository is pinned to SDK `11.0.100-rc.2.26504.105`. The target
specification names .NET 11 GA, which is not yet available in this environment.
The rewrite targets `net11.0` and C# 14 language features that the RC supports.
The SDK pin is upgraded to GA as a single build commit when GA is available.

**Why:** blocking the program on an unavailable SDK is worse than tracking the
upgrade explicitly. No preview-only API is a design dependency.
