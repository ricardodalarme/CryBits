using CryBits.Protocol.Schema.Model;
using CryBits.Protocol.Schema.Parsing;
using CryBits.Protocol.Schema.Validation;

namespace CryBits.Protocol.Tests.Schema;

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
