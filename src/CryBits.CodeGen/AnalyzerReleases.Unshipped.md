; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
CBG001 | CryBits.Protocol | Error | Invalid protocol schema
CBG002 | CryBits.Protocol | Error | Duplicate message id across schemas
CBG003 | CryBits.Protocol | Error | Unsupported wire type
CBG004 | CryBits.Protocol | Error | Message id out of range
CBG100 | CryBits.Protocol | Info | Declaration kind not emitted by the wire generator
CBM001 | CryBits.Contracts | Error | Unsupported contract member
CBM002 | CryBits.Contracts | Error | Contract type is not partial
CBM003 | CryBits.Contracts | Error | Contract type cannot be rebuilt
