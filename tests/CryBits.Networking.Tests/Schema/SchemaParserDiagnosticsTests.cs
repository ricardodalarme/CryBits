using CryBits.Protocol.Schema.Model;
using CryBits.Protocol.Schema.Parsing;
using CryBits.Protocol.Schema.Validation;

namespace CryBits.Networking.Tests.Schema;

/// <summary>Parser diagnostics, recovery, and location tests.</summary>
public sealed class SchemaParserDiagnosticsTests
{
    [Fact]
    public void Parse_MissingEnumValue_ReportsExpectedNumberAtToken()
    {
        var result = SchemaParser.Parse("enum A {\n  X = ;\n}\n");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ParseExpectedNumber, diagnostic.Code);
        Assert.Equal(SchemaSeverity.Error, diagnostic.Severity);
        Assert.Equal(2, diagnostic.Span.Line);
        Assert.Equal(7, diagnostic.Span.Column);
    }

    [Fact]
    public void Parse_MissingFieldSemicolon_ReportsExpectedToken()
    {
        var result = SchemaParser.Parse("message A(id = 1) { 1: u8 x }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ParseExpectedToken, diagnostic.Code);
        Assert.Equal(1, diagnostic.Span.Line);
        Assert.Equal(29, diagnostic.Span.Column);

        var document = result.Document!;
        var message = Assert.IsType<MessageDeclaration>(Assert.Single(document.Declarations));
        Assert.Single(message.Fields);
    }

    [Fact]
    public void Parse_MissingClosingBrace_ReportsExpectedTokenAtEndOfFile()
    {
        var result = SchemaParser.Parse("enum A { X = 1;");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ParseExpectedToken, diagnostic.Code);
        Assert.Equal(1, diagnostic.Span.Line);
        Assert.Equal(16, diagnostic.Span.Column);
        Assert.Single(result.Document!.Declarations);
    }

    [Fact]
    public void Parse_MissingOpeningBrace_DropsDeclaration()
    {
        var result = SchemaParser.Parse("enum A;");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ParseExpectedToken, diagnostic.Code);
        Assert.Empty(result.Document!.Declarations);
    }

    [Fact]
    public void Parse_UnexpectedCharacter_ReportsLexCodeOnce()
    {
        var result = SchemaParser.Parse("enum A { } @");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.LexUnexpectedCharacter, diagnostic.Code);
        Assert.Equal(1, diagnostic.Span.Line);
        Assert.Equal(12, diagnostic.Span.Column);
    }

    [Fact]
    public void Parse_UnknownDeclaration_RecoversAtNextDeclaration()
    {
        var result = SchemaParser.Parse("widget Foo;\nenum A { X = 1; }");

        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == SchemaDiagnosticCodes.ParseUnknownDeclaration);
        var document = result.Document!;
        var declaration = Assert.Single(document.Declarations);
        Assert.Equal("A", declaration.Name);
    }

    [Fact]
    public void Parse_TrailingTokens_ReportUnknownDeclaration()
    {
        var result = SchemaParser.Parse("enum A { X = 1; } bare");

        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == SchemaDiagnosticCodes.ParseUnknownDeclaration);
        Assert.Single(result.Document!.Declarations);
    }

    [Fact]
    public void Parse_InvalidChannel_ReportsChannelDiagnosticAndRecovers()
    {
        var result = SchemaParser.Parse("message A(id = 1, channel = bogus) { }\nenum E { X = 1; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ChannelInvalid, diagnostic.Code);
        Assert.Equal(1, diagnostic.Span.Line);
        Assert.Equal(29, diagnostic.Span.Column);

        var document = result.Document!;
        var declaration = Assert.Single(document.Declarations);
        Assert.Equal(SchemaDeclarationKind.Enum, declaration.DeclarationKind);
    }

    [Fact]
    public void Parse_InvalidFlag_ReportsFlagDiagnostic()
    {
        var result = SchemaParser.Parse("component A(id = 1, flags = replicated | bogus) { }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.FlagInvalid, diagnostic.Code);
        Assert.Empty(result.Document!.Declarations);
    }

    [Fact]
    public void Parse_DuplicateFlag_ReportsFlagDiagnostic()
    {
        var result = SchemaParser.Parse("component A(id = 1, flags = replicated | replicated) { }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.FlagDuplicate, diagnostic.Code);
    }

    [Fact]
    public void Parse_UnknownHeaderKey_ReportsParseDiagnostic()
    {
        var result = SchemaParser.Parse("message A(id = 1, priority = 2) { }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ParseUnknownHeaderKey, diagnostic.Code);
        Assert.Equal(1, diagnostic.Span.Line);
        Assert.Equal(19, diagnostic.Span.Column);
    }

    [Fact]
    public void Parse_DuplicateHeaderKey_ReportsParseDiagnostic()
    {
        var result = SchemaParser.Parse("message A(id = 1, id = 2) { }");

        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == SchemaDiagnosticCodes.ParseDuplicateHeaderKey);
        var message = Assert.IsType<MessageDeclaration>(Assert.Single(result.Document!.Declarations));
        Assert.Equal(2, message.Id);
    }

    [Fact]
    public void Parse_InvalidDefaultValue_ReportsParseDiagnosticAndKeepsField()
    {
        var result = SchemaParser.Parse("message A(id = 1) { 1: u8 x = maybe; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ParseInvalidDefaultValue, diagnostic.Code);
        var message = Assert.IsType<MessageDeclaration>(Assert.Single(result.Document!.Declarations));
        Assert.Null(Assert.Single(message.Fields).DefaultValue);
    }

    [Fact]
    public void Parse_NegativeIds_ReportParseDiagnosticsWithoutCascading()
    {
        var result = SchemaParser.Parse("message A(id = -1) { }\nenum E { X = -1; }");

        Assert.Equal(2, result.Diagnostics.Count);
        Assert.All(result.Diagnostics, diagnostic => Assert.Equal(SchemaDiagnosticCodes.ParseExpectedNumber, diagnostic.Code));
    }

    [Fact]
    public void Parse_MisplacedPackage_ReportsParseDiagnostic()
    {
        var result = SchemaParser.Parse("enum A { X = 1; }\npackage sample;");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ParseMisplacedPackage, diagnostic.Code);
        Assert.Equal(2, diagnostic.Span.Line);
        Assert.Equal(1, diagnostic.Span.Column);
    }

    [Fact]
    public void Parse_UnknownGenericType_ReportsParseDiagnosticAndRecoversField()
    {
        var result = SchemaParser.Parse("message A(id = 1) { 1: Widget<u8> x; 2: u8 y; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ParseUnknownGenericType, diagnostic.Code);
        var message = Assert.IsType<MessageDeclaration>(Assert.Single(result.Document!.Declarations));
        Assert.Equal(new[] { 1, 2 }, message.Fields.Select(field => field.Id));
        Assert.Equal("Widget", Assert.IsType<NamedTypeReference>(message.Fields[0].Type).Name);
    }

    [Fact]
    public void Parse_ContentIdWithoutTypeArgument_ReportsIdentifierDiagnostic()
    {
        var result = SchemaParser.Parse("message A(id = 1) { 1: content_id<123> x; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ParseExpectedIdentifier, diagnostic.Code);
    }

    [Fact]
    public void Parse_UnterminatedBlockComment_ReportsLexDiagnostic()
    {
        var result = SchemaParser.Parse("enum A { /* dangling");

        var diagnostic = Assert.Single(result.Diagnostics, item => item.Code == SchemaDiagnosticCodes.LexUnterminatedComment);
        Assert.Equal(1, diagnostic.Span.Line);
        Assert.Equal(10, diagnostic.Span.Column);
        Assert.Single(result.Document!.Declarations);
    }

    [Fact]
    public void Parse_ErrorInOneDeclaration_StillParsesFollowingDeclarations()
    {
        var result = SchemaParser.Parse("enum A { X = ; }\nenum B { Y = 1; }");

        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == SchemaDiagnosticCodes.ParseExpectedNumber);
        var document = result.Document!;
        Assert.Equal(2, document.Declarations.Count);
        Assert.Equal("A", document.Declarations[0].Name);
        Assert.Equal("B", document.Declarations[1].Name);
    }

    [Fact]
    public void Parse_MissingCloseBraceBeforeDeclaration_KeepsFollowingDeclaration()
    {
        var result = SchemaParser.Parse("enum A { X = 1;\nenum B { Y = 2; }\n");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ParseExpectedToken, diagnostic.Code);
        Assert.False(result.IsValid);

        var document = result.Document!;
        Assert.Equal(new[] { "A", "B" }, document.Declarations.Select(declaration => declaration.Name));

        var validation = SchemaValidator.Validate(document);
        Assert.DoesNotContain(
            validation.Diagnostics,
            item => item.Code == SchemaDiagnosticCodes.TypeUnknownNamedType);
    }

    [Fact]
    public void Parse_MissingCloseBraceBeforeCommand_KeepsFollowingCommand()
    {
        var result = SchemaParser.Parse("message A(id = 1) { 1: u8 x;\ncommand B(id = 2) { 1: u8 y; }\n");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ParseExpectedToken, diagnostic.Code);
        Assert.False(result.IsValid);
        Assert.Equal(
            new[] { SchemaDeclarationKind.Message, SchemaDeclarationKind.Command },
            result.Document!.Declarations.Select(declaration => declaration.DeclarationKind));
    }

    [Fact]
    public void Parse_Diagnostics_AreSortedBySourcePosition()
    {
        // The lexer runs first, so its line-2 diagnostic is collected before the
        // line-1 parser diagnostic unless the result sorts by span start.
        var result = SchemaParser.Parse("enum A { X = ; }\n@");

        Assert.Equal(2, result.Diagnostics.Count);
        Assert.Equal(SchemaDiagnosticCodes.ParseExpectedNumber, result.Diagnostics[0].Code);
        Assert.Equal(SchemaDiagnosticCodes.LexUnexpectedCharacter, result.Diagnostics[1].Code);
        Assert.True(result.Diagnostics[0].Span.Start < result.Diagnostics[1].Span.Start);
    }

    [Fact]
    public void Parse_OverflowingNumberLiteral_ReportsExactlyOneDiagnostic()
    {
        var result = SchemaParser.Parse("event E(id = 99999999999999999999999999) { }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.LexNumberTooLarge, diagnostic.Code);
        Assert.False(result.IsValid);
        Assert.Empty(result.Document!.Declarations);
    }

    [Fact]
    public void Parse_OverflowingDefaultValue_DoesNotEmitClampedValue()
    {
        var result = SchemaParser.Parse("message A(id = 1) { 1: u8 x = 99999999999999999999999999; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.LexNumberTooLarge, diagnostic.Code);
        Assert.False(result.IsValid);

        var message = Assert.IsType<MessageDeclaration>(Assert.Single(result.Document!.Declarations));
        Assert.Null(Assert.Single(message.Fields).DefaultValue);
    }

    [Theory]
    [InlineData("enum array { }")]
    [InlineData("enum package { }")]
    [InlineData("enum fixed_string { }")]
    [InlineData("message message(id = 1) { }")]
    [InlineData("component u8(id = 1) { }")]
    [InlineData("command optional(id = 1) { }")]
    [InlineData("event bool(id = 1) { }")]
    [InlineData("enum reserved { }")]
    public void Parse_DeclarationNameReservedWord_ReportsReservedName(string text)
    {
        var result = SchemaParser.Parse(text);

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.ParseReservedName, diagnostic.Code);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Parse_TypeNestingBeyondLimit_ReportsStructuredDiagnostic()
    {
        string type = string.Concat(Enumerable.Repeat("optional<", SchemaLimits.TypeNestingMax + 8))
            + "u8"
            + new string('>', SchemaLimits.TypeNestingMax + 8);

        var result = SchemaParser.Parse("message A(id = 1) { 1: " + type + " x; }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.TypeNestingTooDeep, diagnostic.Code);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Parse_ServerOnlyWithReplicated_ReportsFlagConflict()
    {
        var result = SchemaParser.Parse("component C(id = 1, flags = replicated | server_only) { }");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(SchemaDiagnosticCodes.FlagConflict, diagnostic.Code);
        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("message A(id = 1) { 1: asset_id<u8> x; }", SchemaDiagnosticCodes.ParseUnexpectedGenericArguments)]
    [InlineData("message A(id = 1) { 1: ; }", SchemaDiagnosticCodes.ParseExpectedType)]
    [InlineData("event E(id = 3000000000) { }", SchemaDiagnosticCodes.ParseNumberOutOfRange)]
    [InlineData("enum A { X = 1; } }", SchemaDiagnosticCodes.ParseUnexpectedToken)]
    [InlineData("enum E { Top = 2147483648; }", SchemaDiagnosticCodes.ParseNumberOutOfRange)]
    public void Parse_ReportsExpectedDiagnosticCode(string text, string code)
    {
        var result = SchemaParser.Parse(text);

        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n\t")]
    [InlineData("package")]
    [InlineData("package a.;")]
    [InlineData("enum")]
    [InlineData("enum A")]
    [InlineData("enum A {")]
    [InlineData("enum A { X = 1;")]
    [InlineData("enum A { X = 1 }")]
    [InlineData("message")]
    [InlineData("message A")]
    [InlineData("message A(")]
    [InlineData("message A(id = 1")]
    [InlineData("message A(id = 1) {")]
    [InlineData("message A(id = 1) { 1: }")]
    [InlineData("message A(id = 1) { 1: u8 }")]
    [InlineData("message A(id = 1) { 1: array<u8,> x; }")]
    [InlineData("message A(id = 1) { 1: array<u8, 1 x; }")]
    [InlineData("message A(id = 1) { 1: optional<> x; }")]
    [InlineData("message A(id = 1) { 1: content_id<> x; }")]
    [InlineData("message A(id = 1) { 1: u8 x = ; }")]
    [InlineData("message A(id = 1, channel = ) { }")]
    [InlineData("message A(id = 1) { reserved ; }")]
    [InlineData("message A(id = 1) { reserved 1- ; }")]
    [InlineData("component")]
    [InlineData("component A(id = 1, flags = |) { }")]
    [InlineData("component A(id = 1, flags = replicated || persistent) { }")]
    [InlineData("event E(id = 99999999999999999999999999) { }")]
    [InlineData("/*")]
    [InlineData("@@@@")]
    [InlineData("}}}}")]
    [InlineData("enum \u00e9 { }")]
    [InlineData("message A(id = 1) { 1: Foo<u8> x; }")]
    public void Parse_MalformedInput_NeverThrows(string text)
    {
        var result = SchemaParser.Parse(text);

        Assert.NotNull(result);
        Assert.NotNull(result.Document);
    }
}
