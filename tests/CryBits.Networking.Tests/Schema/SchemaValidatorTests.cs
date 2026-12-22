using CryBits.Protocol.Schema.Model;
using CryBits.Protocol.Schema.Parsing;
using CryBits.Protocol.Schema.Validation;

namespace CryBits.Networking.Tests.Schema;

/// <summary>Semantic validation tests for every diagnostic family.</summary>
public sealed class SchemaValidatorTests
{
    [Fact]
    public void Validate_FullSample_IsValid()
    {
        var result = ValidateSource(SchemaSamples.Full);

        Assert.Empty(result.Diagnostics);
        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_OrderedSamples_AreValid()
    {
        Assert.Empty(ValidateSource(SchemaSamples.OrderedA).Diagnostics);
        Assert.Empty(ValidateSource(SchemaSamples.OrderedB).Diagnostics);
    }

    [Fact]
    public void Validate_ReturnsSameDocumentInstance()
    {
        var document = RequireDocument("enum E { A = 1; }");

        var result = SchemaValidator.Validate(document);

        Assert.Same(document, result.Document);
    }

    [Fact]
    public void Validate_DuplicateDeclarationName_ReportsDiagnostic()
    {
        var result = ValidateSource("enum E { A = 1; }\nmessage E(id = 1) { }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.DuplicateDeclarationName, diagnostic.Code);
        Assert.Equal(2, diagnostic.Span.Line);
    }

    [Fact]
    public void Validate_DuplicateWireIdsAcrossKinds_ReportsDiagnostic()
    {
        var result = ValidateSource("message A(id = 5) { }\ncommand B(id = 5) { }\nevent C(id = 5) { }");

        Assert.Equal(2, result.Diagnostics.Count);
        Assert.All(
            result.Diagnostics,
            diagnostic => Assert.Equal(SchemaDiagnosticCodes.DuplicateWireId, diagnostic.Code));
    }

    [Fact]
    public void Validate_ComponentIds_UseTheirOwnSpace()
    {
        var result = ValidateSource("component A(id = 1) { }\nmessage B(id = 1) { }");

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Validate_DuplicateComponentId_ReportsDiagnostic()
    {
        var result = ValidateSource("component A(id = 3) { }\ncomponent B(id = 3) { }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.DuplicateComponentId, diagnostic.Code);
    }

    [Fact]
    public void Validate_ZeroWireId_ReportsIdZero()
    {
        var result = ValidateSource("message A(id = 0) { }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.IdZero, diagnostic.Code);
    }

    [Theory]
    [InlineData(65536)]
    [InlineData(70000)]
    public void Validate_WireIdOutOfRange_ReportsDiagnostic(int id)
    {
        var result = ValidateSource("message A(id = " + id + ") { }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.IdWireOutOfRange, diagnostic.Code);
    }

    [Fact]
    public void Validate_ComponentIdOutOfRange_ReportsDiagnostic()
    {
        var result = ValidateSource("component A(id = 70000) { }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.IdComponentOutOfRange, diagnostic.Code);
    }

    [Fact]
    public void Validate_MissingWireId_ReportsDiagnostic()
    {
        var result = ValidateSource("message A() { }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.IdMissing, diagnostic.Code);
    }

    [Fact]
    public void Validate_ZeroFieldId_ReportsIdZero()
    {
        var result = ValidateSource("message A(id = 1) { 0: u8 x; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.IdZero, diagnostic.Code);
    }

    [Fact]
    public void Validate_FieldIdOutOfRange_ReportsDiagnostic()
    {
        var result = ValidateSource("message A(id = 1) { 536870912: u8 x; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.IdFieldOutOfRange, diagnostic.Code);
    }

    [Fact]
    public void Validate_DuplicateFieldId_ReportsDiagnostic()
    {
        var result = ValidateSource("message A(id = 1) { 1: u8 x; 1: u8 y; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.DuplicateFieldId, diagnostic.Code);
    }

    [Fact]
    public void Validate_DuplicateFieldName_ReportsDiagnostic()
    {
        var result = ValidateSource("message A(id = 1) { 1: u8 x; 2: u8 x; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.DuplicateFieldName, diagnostic.Code);
        Assert.Equal(1, diagnostic.Span.Line);
        Assert.Equal(30, diagnostic.Span.Column);
    }

    [Fact]
    public void Validate_DuplicateEnumMemberName_ReportsDiagnostic()
    {
        var result = ValidateSource("enum E { A = 1; A = 2; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.DuplicateEnumMemberName, diagnostic.Code);
    }

    [Fact]
    public void Validate_EnumMemberValueDoubleUnderscore_ReportsReservedDiagnostic()
    {
        var result = ValidateSource("enum E { value__ = 1; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.EnumMemberNameReserved, diagnostic.Code);
        Assert.Contains("CS0076", diagnostic.Message, StringComparison.Ordinal);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_UnknownNamedType_ReportsDiagnostic()
    {
        var result = ValidateSource("message A(id = 1) { 1: Missing x; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.TypeUnknownNamedType, diagnostic.Code);
    }

    [Fact]
    public void Validate_KnownEnumType_Resolves()
    {
        var result = ValidateSource("enum Mode { On = 1; }\nmessage A(id = 1) { 1: Mode mode; }");

        Assert.Empty(result.Diagnostics);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void Validate_ArrayLengthOutOfRange_ReportsDiagnostic(int length)
    {
        var result = ValidateSource("message A(id = 1) { 1: array<u8, " + length + "> x; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.TypeArrayLengthOutOfRange, diagnostic.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4097)]
    public void Validate_FixedStringLengthOutOfRange_ReportsDiagnostic(int length)
    {
        var result = ValidateSource("message A(id = 1) { 1: fixed_string<" + length + "> x; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.TypeFixedStringLengthOutOfRange, diagnostic.Code);
    }

    [Fact]
    public void Validate_OptionalOfOptional_ReportsDiagnostic()
    {
        var result = ValidateSource("message A(id = 1) { 1: optional<optional<u8>> x; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.TypeOptionalOfOptional, diagnostic.Code);
    }

    [Fact]
    public void Validate_ArrayOfArray_ReportsDiagnostic()
    {
        var result = ValidateSource("message A(id = 1) { 1: array<array<u8, 2>, 3> x; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.TypeArrayOfArray, diagnostic.Code);
    }

    [Fact]
    public void Validate_ArrayOfOptional_IsAllowed()
    {
        var result = ValidateSource("message A(id = 1) { 1: array<optional<u8>, 3> x; }");

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Validate_OptionalOfArray_IsAllowed()
    {
        var result = ValidateSource("message A(id = 1) { 1: optional<array<u8, 3>> x; }");

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Validate_ArrayThroughOptional_ReportsDiagnostic()
    {
        var result = ValidateSource("message A(id = 1) { 1: array<optional<array<u8, 2>>, 3> x; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.TypeArrayThroughOptional, diagnostic.Code);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_ArrayThroughOptionalWithFactory_ReportsDiagnostic()
    {
        var result = ValidateSource(
            "message A(id = 1) { 1: array<optional<optional<array<u8, 2>>>, 3> x; }");

        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Code == SchemaDiagnosticCodes.TypeArrayThroughOptional);
    }

    [Fact]
    public void Validate_TypeNestingBeyondLimit_ReportsStructuredDiagnostic()
    {
        TypeReference type = new PrimitiveTypeReference(PrimitiveKind.U8);
        for (int i = 0; i < SchemaLimits.TypeNestingMax + 8; i++)
        {
            type = new OptionalTypeReference(type);
        }

        var document = new SchemaDocument(
            null,
            new SchemaDeclaration[]
            {
                new MessageDeclaration(
                    "A",
                    1,
                    ChannelKind.Control,
                    new[]
                    {
                        new FieldDeclaration(1, "x", type, null, new SourceSpan(0, 1, 1, 1)),
                    },
                    Array.Empty<ReservedRange>(),
                    new SourceSpan(0, 7, 1, 1)),
            });

        var result = SchemaValidator.Validate(document);

        var diagnostic = Assert.Single(
            result.Diagnostics,
            item => item.Code == SchemaDiagnosticCodes.TypeNestingTooDeep);
        Assert.False(result.IsValid);
        Assert.Equal(SchemaSeverity.Error, diagnostic.Severity);
    }

    [Fact]
    public void Validate_ServerOnlyWithReplicated_ReportsFlagConflict()
    {
        var document = new SchemaDocument(
            null,
            new SchemaDeclaration[]
            {
                new ComponentDeclaration(
                    "C",
                    1,
                    ComponentFlags.Replicated | ComponentFlags.ServerOnly,
                    Array.Empty<FieldDeclaration>(),
                    Array.Empty<ReservedRange>(),
                    new SourceSpan(0, 9, 1, 1)),
            });

        var result = SchemaValidator.Validate(document);

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.FlagConflict, diagnostic.Code);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_ServerOnlyWithPersistent_IsAllowed()
    {
        var document = new SchemaDocument(
            null,
            new SchemaDeclaration[]
            {
                new ComponentDeclaration(
                    "C",
                    1,
                    ComponentFlags.ServerOnly | ComponentFlags.Persistent,
                    Array.Empty<FieldDeclaration>(),
                    Array.Empty<ReservedRange>(),
                    new SourceSpan(0, 9, 1, 1)),
            });

        Assert.True(SchemaValidator.Validate(document).IsValid);
    }

    [Fact]
    public void Validate_UpperBoundaryValues_AreAccepted()
    {
        var result = ValidateSource(
            "enum Max { Top = 2147483647; }\n"
            + "component C(id = 65535) { 1: u8 x; }\n"
            + "message M(id = 65535, channel = bulk) {\n"
            + "  1: array<u8, 65535> wide;\n"
            + "  2: array<u8, 1> narrow;\n"
            + "  3: fixed_string<4096> longText;\n"
            + "  4: fixed_string<1> shortText;\n"
            + "  5: Max top = 2147483647;\n"
            + "  536870911: u8 lastFieldId;\n"
            + "  reserved 536870910;\n"
            + "}");

        Assert.True(result.IsValid);
        Assert.Empty(result.Diagnostics);
    }

    [Theory]
    [InlineData("message A(id = 1) { 1: bool b = 2; }")]
    [InlineData("message A(id = 1) { 1: u8 x = 300; }")]
    [InlineData("message A(id = 1) { 1: u8 x = true; }")]
    [InlineData("message A(id = 1) { 1: i8 x = 200; }")]
    [InlineData("enum E { A = 1; }\nmessage M(id = 1) { 1: E e = 7; }")]
    public void Validate_InvalidDefaultValue_ReportsDiagnostic(string text)
    {
        var result = ValidateSource(text);

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.FieldInvalidDefault, diagnostic.Code);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_ValidDefaultValues_AreAccepted()
    {
        var result = ValidateSource(
            "enum E { A = 1; B = 2; }\n"
            + "message M(id = 1) {\n"
            + "  1: bool b = false;\n"
            + "  2: u8 u8Max = 255;\n"
            + "  3: i8 i8Max = 127;\n"
            + "  4: u16 u16Max = 65535;\n"
            + "  5: u64 zero = 0;\n"
            + "  6: E e = 2;\n"
            + "}");

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_IsValid_IsFalseWhenErrorsExist()
    {
        var result = ValidateSource("message A(id = 0) { }");

        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Diagnostics);
    }

    [Theory]
    [InlineData("message A() { }")]
    [InlineData("component A() { }")]
    [InlineData("command A() { }")]
    [InlineData("event A() { }")]
    public void Validate_MissingId_ReportsIdMissingForEveryContainerKind(string text)
    {
        var result = ValidateSource(text);

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.IdMissing, diagnostic.Code);
    }

    [Fact]
    public void Validate_Diagnostics_AreSortedBySourcePosition()
    {
        var result = ValidateSource("message A(id = 1) { 1: Missing x; }\nmessage B(id = 1) { }");

        Assert.Equal(2, result.Diagnostics.Count);
        Assert.Equal(SchemaDiagnosticCodes.TypeUnknownNamedType, result.Diagnostics[0].Code);
        Assert.Equal(SchemaDiagnosticCodes.DuplicateWireId, result.Diagnostics[1].Code);
        Assert.True(result.Diagnostics[0].Span.Start < result.Diagnostics[1].Span.Start);
    }

    [Fact]
    public void Validate_DiagnosticsAtSamePosition_AreSortedByCode()
    {
        var result = ValidateSource(
            "message A(id = 1) { 1: array<array<u8, 2>, 3> x; reserved 1-5; }");

        Assert.Equal(2, result.Diagnostics.Count);
        Assert.Equal(SchemaDiagnosticCodes.ReservedFieldOverlap, result.Diagnostics[0].Code);
        Assert.Equal(SchemaDiagnosticCodes.TypeArrayOfArray, result.Diagnostics[1].Code);
        Assert.Equal(result.Diagnostics[0].Span.Start, result.Diagnostics[1].Span.Start);
    }

    [Fact]
    public void Validate_ReservedRangeInverted_ReportsDiagnostic()
    {
        var result = ValidateSource("message A(id = 1) { reserved 5-3; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ReservedInvalidRange, diagnostic.Code);
    }

    [Fact]
    public void Validate_ReservedRangeOutOfBounds_ReportsDiagnostic()
    {
        var result = ValidateSource("message A(id = 1) { reserved 0-2; }");

        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == SchemaDiagnosticCodes.ReservedOutOfBounds);
    }

    [Fact]
    public void Validate_ReservedRangesOverlap_ReportsDiagnostic()
    {
        var result = ValidateSource("message A(id = 1) { reserved 1-5, 4-6; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ReservedOverlap, diagnostic.Code);
    }

    [Fact]
    public void Validate_ReservedRangeCoversField_ReportsDiagnostic()
    {
        var result = ValidateSource("message A(id = 1) { 3: u8 x; reserved 1-5; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ReservedFieldOverlap, diagnostic.Code);
        Assert.Equal(1, diagnostic.Span.Line);
    }

    [Fact]
    public void Validate_AdjacentReservedRanges_AreAllowed()
    {
        var result = ValidateSource("message A(id = 1) { reserved 1-5, 6-10; }");

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Validate_UnknownChannelValue_ReportsDiagnostic()
    {
        var document = new SchemaDocument(
            null,
            new SchemaDeclaration[]
            {
                new MessageDeclaration(
                    "A",
                    1,
                    (ChannelKind)99,
                    Array.Empty<FieldDeclaration>(),
                    Array.Empty<ReservedRange>(),
                    new SourceSpan(0, 7, 1, 1)),
            });

        var result = SchemaValidator.Validate(document);

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ChannelInvalid, diagnostic.Code);
    }

    [Fact]
    public void Validate_UnknownComponentFlag_ReportsDiagnostic()
    {
        var document = new SchemaDocument(
            null,
            new SchemaDeclaration[]
            {
                new ComponentDeclaration(
                    "A",
                    1,
                    (ComponentFlags)64,
                    Array.Empty<FieldDeclaration>(),
                    Array.Empty<ReservedRange>(),
                    new SourceSpan(0, 9, 1, 1)),
            });

        var result = SchemaValidator.Validate(document);

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.FlagInvalid, diagnostic.Code);
    }

    [Fact]
    public void Validate_NullDocument_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => SchemaValidator.Validate(null!));
    }

    [Theory]
    [InlineData("enum A { X = ; }")]
    [InlineData("message A(id = 1) { 1: }")]
    [InlineData("message A(id = 1) { 1: array<u8,> x; }")]
    [InlineData("message A(id = 1) { reserved 1- ; }")]
    [InlineData("widget Foo;")]
    [InlineData("/*")]
    [InlineData("message A(id = 1) { 1: optional<> x; }")]
    public void Validate_MalformedDocument_NeverThrows(string text)
    {
        var parsed = SchemaParser.Parse(text);
        var document = parsed.Document;
        Assert.NotNull(document);

        var result = SchemaValidator.Validate(document!);

        Assert.NotNull(result);
        Assert.Same(document, result.Document);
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
