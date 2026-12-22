# ADR-020: `Result` is fail-closed

**Status:** accepted · 2026-10-23

`default(Result)` and `default(Result<T>)` are failures. `Value` on a failure and
`Error` on a success throw `InvalidOperationException`. `IsFailure` complements
`IsSuccess`. Zero-initialized state must never read as success.
