# W5-A — `.cbs` Protocol Schema Parser and Canonicalizer

**Branch:** `feat/w5-a-protocol-schema` · **Worktree:** `.slim/worktrees/w5-a-protocol-schema`

## Scope

Work in the pre-created `CryBits.Protocol.Schema` project (netstandard2.0) and
`CryBits.Protocol.Tests`:

- `src/CryBits.Protocol.Schema/Lexing/**`
- `src/CryBits.Protocol.Schema/Parsing/**`
- `src/CryBits.Protocol.Schema/Model/**`
- `src/CryBits.Protocol.Schema/Validation/**`
- `src/CryBits.Protocol.Schema/Canonicalization/**`
- `tests/CryBits.Protocol.Tests/Schema/**`

Do not edit the solution, props, packages, docs, or other projects. No external
packages. Target `netstandard2.0` is already set; keep the code compatible.

## Why netstandard2.0

The Roslyn source generator (W5-B) and the runtime protocol assembly must share
one parser/model. A `netstandard2.0` library is consumable by both.

## Grammar

```
schema        := package? declaration*
package       := 'package' qualifiedName ';'
declaration   := enum | struct | message | component | command | event
enum          := 'enum' Ident '{' enumMember* '}'
enumMember    := Ident '=' Number ';'
struct        := 'struct' Ident '{' field* reserved* '}'
message       := 'message' Ident '(' 'id' '=' Number (',' 'channel' '=' Channel)? ')' '{' field* reserved* '}'
component     := 'component' Ident '(' 'id' '=' Number (',' 'flags' '=' Flag ('|' Flag)*)? ')' '{' field* reserved* '}'
command       := 'command' Ident '(' 'id' '=' Number ')' '{' field* reserved* '}'
event         := 'event' Ident '(' 'id' '=' Number ')' '{' field* reserved* '}'
field         := Number ':' typeRef Ident ('=' defaultValue)? ';'
reserved      := 'reserved' range (',' range)* ';'
range         := Number | Number '-' Number
typeRef       := primitive | qualifiedName | 'array' '<' typeRef ',' Number '>'
               | 'optional' '<' typeRef '>' | 'fixed_string' '<' Number '>'
               | 'content_id' '<' qualifiedName '>' | 'asset_id'
primitive     := 'u8'|'u16'|'u32'|'u64'|'i8'|'i16'|'i32'|'i64'|'bool'|'string'|'bytes'|'uuid'|'hash32'
Channel       := 'control'|'commands'|'bulk'|'snapshots'
Flag          := 'replicated'|'server_only'|'persistent'
defaultValue  := Number | 'true' | 'false'
```

Comments: `// line` and `/* block */`. Identifiers are ASCII letters, digits,
and `_`, starting with a letter or `_`. Qualified names use `.` separators.

## Model

- `SchemaDocument(string? Package, IReadOnlyList<SchemaDeclaration> Declarations)`
- `SchemaDeclaration(string Name, int? Id, SourceSpan Span)`
- `EnumDeclaration`, `EnumMember(string Name, int Value, SourceSpan Span)`
- `StructDeclaration` (no wire id; fields embed by value in messages, commands,
  events, components, and other structs)
- `MessageDeclaration`, `ComponentDeclaration`, `CommandDeclaration`, `EventDeclaration`
- `FieldDeclaration(int Id, string Name, TypeReference Type, string? DefaultValue, SourceSpan Span)`
- `ReservedRange(int Start, int End)` inclusive
- `TypeReference` hierarchy:
  - `PrimitiveTypeReference(PrimitiveKind Kind)`
  - `NamedTypeReference(string Name)`
  - `ArrayTypeReference(TypeReference Element, int Length)`
  - `OptionalTypeReference(TypeReference Element)`
  - `FixedStringTypeReference(int Length)`
  - `ContentIdTypeReference(string TypeName)`
  - `AssetIdTypeReference`
- `ChannelKind`, `ComponentFlags`
- `SourceSpan(int Start, int Length, int Line, int Column)`
- `SchemaDiagnostic(string Code, SchemaSeverity Severity, string Message, SourceSpan Span)`
- `SchemaParseResult(SchemaDocument? Document, IReadOnlyList<SchemaDiagnostic> Diagnostics)`
- `SchemaValidationResult(SchemaDocument Document, IReadOnlyList<SchemaDiagnostic> Diagnostics)`

Use arrays or `IReadOnlyList<T>`; do not add `System.Collections.Immutable`.

## Parser API

```csharp
public static class SchemaParser
{
    public static SchemaParseResult Parse(string text);
}
```

- Hand-written lexer + recursive descent.
- Never throw for malformed input; return diagnostics with line/column.
- Handle LF and CRLF; track line/column for every token.
- Recover at declaration/field boundaries so one error does not cascade into
  hundreds.

## Validation API

```csharp
public static class SchemaValidator
{
    public static SchemaValidationResult Validate(SchemaDocument document);
}
```

Rules:

- Globally unique declaration names across enums, structs, messages, components,
  commands, and events.
- Unique wire IDs across messages, commands, and events (1..65535).
- Unique component IDs (1..65535) in their own space.
- Structs have no wire id; a struct field cycle reached by value is rejected
  because it has no finite wire layout.
- Field IDs 1..536870911; unique per declaration; unique field names.
- Reserved ranges valid, non-overlapping, inside the field ID range, and not
  overlapping declared fields.
- Named types resolve to an enum or struct.
- `content_id<T>` accepts a qualified name as an opaque content type; validate
  syntax only.
- `hash32` is a primitive (32-byte SHA-256 identity); it is not a `uuid` and
  cannot be given a numeric default.
- An enum member named `value__` is rejected (CS0076).
- Array length 1..65535; fixed string length 1..4096; optional cannot wrap
  optional; arrays of arrays are rejected.
- Channel valid; component flags valid and unique.
- Enum member names unique; values are 32-bit signed.
- IDs are non-zero.
- Diagnostics use stable codes: `schema.lex.*`, `schema.parse.*`,
  `schema.duplicate.*`, `schema.id.*`, `schema.field.*`, `schema.type.*`,
  `schema.reserved.*`, `schema.flag.*`, `schema.channel.*`.

## Canonicalization

```csharp
public static class SchemaCanonicalizer
{
    public static string Canonicalize(SchemaDocument document);
}
```

- Deterministic: same semantic schema -> identical text.
- Sort declarations by kind order (enums, structs, messages, components,
  commands, events), then name ordinal.
- Sort fields by id; enum members by value then name; flags and reserved ranges
  sorted.
- Normalize whitespace and omit comments. Use invariant formatting.
- This text is the input to the schema hash in `CryBits.Protocol`.

## Tests

- Parse a full sample with every declaration kind, comments, nested generics,
  reserved ranges, and default values.
- Malformed input: missing braces/semicolon, unknown token, trailing tokens,
  duplicate field ID/name, duplicate declaration name/ID, invalid channel/flag,
  invalid array/fixed-string length, unknown named type, reserved overlap,
  negative/out-of-range IDs.
- Diagnostics carry correct line/column and stable codes.
- Parser/validator never throw on malformed input.
- Canonicalization: input order/comments do not change output; golden text.
- CRLF and LF produce identical canonical output.
- Enum values and field ordering are stable.

## Acceptance

```bash
dotnet build src/CryBits.Protocol.Schema/CryBits.Protocol.Schema.csproj -c Debug --nologo
dotnet test tests/CryBits.Protocol.Tests/CryBits.Protocol.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(protocol): add cbs lexer and schema model`
2. `feat(protocol): add schema parser and diagnostics`
3. `feat(protocol): add schema validation and canonicalization`

Each body references `Refs: W5-A`.
