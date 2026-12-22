# ADR-021: `StateHasher.Append(string)` is raw; frame fields explicitly

**Status:** accepted · 2026-10-23

`Append(string)` appends raw UTF-8 with no length prefix, so concatenation is
ambiguous (`"ab"+"c"` equals `"a"+"bc"`). This is deliberate for byte-stream
compatibility. State fields that could be concatenated must use
`AppendLengthPrefixed(string)` or `AppendTag(uint)` before the value. The raw
behavior is locked by a test so it is not "fixed" accidentally.
