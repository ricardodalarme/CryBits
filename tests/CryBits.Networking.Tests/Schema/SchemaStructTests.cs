using CryBits.Protocol.Schema.Canonicalization;
using CryBits.Protocol.Schema.Model;
using CryBits.Protocol.Schema.Parsing;
using CryBits.Protocol.Schema.Validation;

namespace CryBits.Networking.Tests.Schema;

/// <summary>Parser, validator, and canonicalizer behavior for <c>struct</c> and <c>hash32</c>.</summary>
public sealed class SchemaStructTests
{
    [Fact]
    public void Parse_Struct_HasNoIdAndKeepsFields()
    {
        var parsed = SchemaParser.Parse(
            "struct Point {\n  1: i32 x;\n  2: i32 y;\n}");

        Assert.Empty(parsed.Diagnostics);
        var declaration = Assert.IsType<StructDeclaration>(Assert.Single(parsed.Document!.Declarations));
        Assert.Equal("Point", declaration.Name);
        Assert.Null(declaration.Id);
        Assert.Equal(SchemaDeclarationKind.Struct, declaration.DeclarationKind);
        Assert.Equal(2, declaration.Fields.Count);
        Assert.Equal("x", declaration.Fields[0].Name);
    }

    [Fact]
    public void Validate_StructWithoutId_IsValid()
    {
        var result = ValidateSource("struct Point {\n  1: i32 x;\n}");

        Assert.Empty(result.Diagnostics);
        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_StructsInMessagesArraysAndOptionals_AreValid()
    {
        const string schema = """
            struct Point {
                1: i32 x;
            }

            struct Wrapper {
                1: Point point;
                2: array<Point, 3> points;
                3: optional<Point> maybe;
                4: string label;
                5: bytes payload;
                6: hash32 id;
                7: fixed_string<8> tag;
                8: uuid identifier;
            }

            message Holder (id = 1, channel = control) {
                1: Wrapper wrapper;
                2: array<Point, 2> points;
            }
            """;

        var result = ValidateSource(schema);

        Assert.Empty(result.Diagnostics);
        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_StructUnknownNamedType_ReportsDiagnostic()
    {
        var result = ValidateSource("struct Wrapper {\n  1: Missing point;\n}");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.TypeUnknownNamedType, diagnostic.Code);
        Assert.Contains("enum or struct", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_DirectStructRecursion_ReportsDiagnostic()
    {
        var result = ValidateSource("struct Node {\n  1: Node next;\n}");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.TypeRecursiveStruct, diagnostic.Code);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_IndirectStructRecursion_ReportsDiagnostic()
    {
        var result = ValidateSource(
            "struct A {\n  1: B b;\n}\nstruct B {\n  1: A a;\n}");

        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Code == SchemaDiagnosticCodes.TypeRecursiveStruct);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_RecursionThroughArrayAndOptional_ReportsDiagnostic()
    {
        var arrayResult = ValidateSource(
            "struct Node {\n  1: array<Node, 2> children;\n}");
        Assert.Contains(
            arrayResult.Diagnostics,
            diagnostic => diagnostic.Code == SchemaDiagnosticCodes.TypeRecursiveStruct);

        var optionalResult = ValidateSource(
            "struct Node {\n  1: optional<Node> next;\n}");
        Assert.Contains(
            optionalResult.Diagnostics,
            diagnostic => diagnostic.Code == SchemaDiagnosticCodes.TypeRecursiveStruct);
    }

    [Fact]
    public void Validate_AcyclicNestedStructs_AreValid()
    {
        var result = ValidateSource(
            "struct Leaf {\n  1: u8 value;\n}\nstruct Branch {\n  1: Leaf leaf;\n}\nstruct Root {\n  1: Branch branch;\n}");

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Validate_StructFieldDefault_IsRejected()
    {
        var result = ValidateSource(
            "struct Point {\n  1: i32 x;\n}\nmessage Holder (id = 1, channel = control) {\n  1: Point point = 1;\n}");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.FieldInvalidDefault, diagnostic.Code);
    }

    [Fact]
    public void Validate_Hash32Default_IsRejected()
    {
        var result = ValidateSource("message M (id = 1) {\n  1: hash32 digest = 5;\n}");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.FieldInvalidDefault, diagnostic.Code);
        Assert.Contains("'hash32'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_DuplicateEnumValues_AreAllowed()
    {
        var result = ValidateSource("enum E {\n  A = 1;\n  B = 1;\n}");

        Assert.Empty(result.Diagnostics);
        Assert.True(result.IsValid);
    }

    [Fact]
    public void Parse_Hash32_IsAPrimitive()
    {
        var parsed = SchemaParser.Parse("message M (id = 1) {\n  1: hash32 digest;\n}");

        Assert.Empty(parsed.Diagnostics);
        var message = Assert.IsType<MessageDeclaration>(Assert.Single(parsed.Document!.Declarations));
        var type = Assert.IsType<PrimitiveTypeReference>(message.Fields[0].Type);
        Assert.Equal(PrimitiveKind.Hash32, type.Primitive);
    }

    [Fact]
    public void Canonicalize_OrdersEnumsStructsMessagesComponentsCommandsEvents()
    {
        const string schema = """
            event E (id = 9) {
                1: u8 value;
            }

            command C (id = 8) {
                1: u8 value;
            }

            component Comp (id = 1, flags = replicated) {
                1: u8 value;
            }

            message M (id = 7) {
                1: S value;
            }

            struct S {
                1: u8 value;
            }

            enum Mode {
                A = 1;
            }
            """;

        var document = RequireDocument(schema);
        string canonical = SchemaCanonicalizer.Canonicalize(document);

        int enumIndex = canonical.IndexOf("enum Mode", StringComparison.Ordinal);
        int structIndex = canonical.IndexOf("struct S", StringComparison.Ordinal);
        int messageIndex = canonical.IndexOf("message M", StringComparison.Ordinal);
        int componentIndex = canonical.IndexOf("component Comp", StringComparison.Ordinal);
        int commandIndex = canonical.IndexOf("command C", StringComparison.Ordinal);
        int eventIndex = canonical.IndexOf("event E", StringComparison.Ordinal);

        Assert.True(enumIndex >= 0 && enumIndex < structIndex);
        Assert.True(structIndex < messageIndex);
        Assert.True(messageIndex < componentIndex);
        Assert.True(componentIndex < commandIndex);
        Assert.True(commandIndex < eventIndex);
    }

    [Fact]
    public void Canonicalize_Struct_EmitsNoHeader()
    {
        var document = RequireDocument(
            "struct CharacterSummary {\n  2: string name;\n  1: uuid character_id;\n}");

        string canonical = SchemaCanonicalizer.Canonicalize(document);

        Assert.Equal(
            "struct CharacterSummary {\n  1: uuid character_id;\n  2: string name;\n}\n",
            canonical);
    }

    [Fact]
    public void Canonicalize_Hash32_UsesSchemaSpelling()
    {
        var document = RequireDocument("message M (id = 1) {\n  1: hash32 schema_hash;\n}");

        string canonical = SchemaCanonicalizer.Canonicalize(document);

        Assert.Contains("1: hash32 schema_hash;", canonical, StringComparison.Ordinal);
    }

    [Fact]
    public void Canonicalize_ReorderedStructsAndHash32_AreStable()
    {
        const string first = """
            struct A {
                1: hash32 id;
            }

            struct B {
                1: A a;
            }

            message M (id = 1) {
                1: B b;
            }
            """;
        const string second = """
            message M (id = 1) {
                1: B b;
            }

            struct B {
                1: A a;
            }

            struct A {
                1: hash32 id;
            }
            """;

        Assert.Equal(
            SchemaCanonicalizer.Canonicalize(RequireDocument(first)),
            SchemaCanonicalizer.Canonicalize(RequireDocument(second)));
    }

    private static SchemaValidationResult ValidateSource(string text)
    {
        return SchemaValidator.Validate(RequireDocument(text));
    }

    private static SchemaDocument RequireDocument(string text)
    {
        var parsed = SchemaParser.Parse(text);
        Assert.Empty(parsed.Diagnostics);
        var document = parsed.Document;
        Assert.NotNull(document);
        return document!;
    }
}
