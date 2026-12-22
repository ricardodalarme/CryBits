using CryBits.Protocol.Schema.Canonicalization;
using CryBits.Protocol.Schema.Model;
using CryBits.Protocol.Schema.Parsing;

namespace CryBits.Networking.Tests.Schema;

/// <summary>Canonicalization determinism, ordering, and golden text tests.</summary>
public sealed class SchemaCanonicalizerTests
{
    private const string GoldenA = """
        package sample.protocol;

        enum Mode {
          Off = 0;
          On = 1;
        }

        message Ping(id = 5, channel = bulk) {
          1: u32 sequence = 0;
          2: optional<fixed_string<16>> label;
          reserved 30;
        }

        component Tint(id = 2, flags = server_only | persistent) {
          1: u8 red;
          2: u8 green;
          3: Mode mode;
          reserved 9-12, 20;
        }

        command Reset(id = 6) {
          1: bool full = false;
        }

        event Pong(id = 7) {
          1: u64 stamp;
        }
        """;

    [Fact]
    public void Canonicalize_GoldenText_MatchesExpected()
    {
        var document = RequireDocument(SchemaSamples.OrderedA);

        string text = SchemaCanonicalizer.Canonicalize(document);

        Assert.Equal(GoldenA + "\n", text);
    }

    [Fact]
    public void Canonicalize_DeclarationAndFieldOrdering_DoesNotChangeText()
    {
        string first = SchemaCanonicalizer.Canonicalize(RequireDocument(SchemaSamples.OrderedA));
        string second = SchemaCanonicalizer.Canonicalize(RequireDocument(SchemaSamples.OrderedB));

        Assert.Equal(first, second);
    }

    [Fact]
    public void Canonicalize_CommentsWhitespaceAndLineEndings_DoNotChangeText()
    {
        const string withComments = "// header\npackage p;\n\n/* block */\nenum E {\n  A = 1; // trailing\n}\n";
        const string withoutComments = "package p;\nenum E { A = 1; }";
        const string crlf = "package p;\r\n\r\nenum E {\r\n  A = 1;\r\n}\r\n";

        string expected = SchemaCanonicalizer.Canonicalize(RequireDocument(withoutComments));

        Assert.Equal(expected, SchemaCanonicalizer.Canonicalize(RequireDocument(withComments)));
        Assert.Equal(expected, SchemaCanonicalizer.Canonicalize(RequireDocument(crlf)));
        Assert.DoesNotContain("//", expected);
        Assert.DoesNotContain("/*", expected);
    }

    [Fact]
    public void Canonicalize_Output_ReparsesWithoutDiagnostics()
    {
        string text = SchemaCanonicalizer.Canonicalize(RequireDocument(SchemaSamples.Full));

        var reparsed = SchemaParser.Parse(text);

        Assert.Empty(reparsed.Diagnostics);
        Assert.NotNull(reparsed.Document);
        Assert.Equal(text, SchemaCanonicalizer.Canonicalize(reparsed.Document!));
    }

    [Fact]
    public void Canonicalize_IsIdempotent()
    {
        var document = RequireDocument(SchemaSamples.Full);

        string first = SchemaCanonicalizer.Canonicalize(document);
        string second = SchemaCanonicalizer.Canonicalize(document);

        Assert.Equal(first, second);
    }

    [Fact]
    public void Canonicalize_EnumMembers_SortedByValueThenName()
    {
        var document = RequireDocument("enum E { B = 2; A = 1; C = 2; D = 1; }");

        string text = SchemaCanonicalizer.Canonicalize(document);

        Assert.Equal(
            "enum E {\n  A = 1;\n  D = 1;\n  B = 2;\n  C = 2;\n}\n",
            text);
    }

    [Fact]
    public void Canonicalize_Fields_SortedById()
    {
        var document = RequireDocument("message M(id = 1) { 3: u8 c; 1: u8 a; 2: u8 b; }");

        string text = SchemaCanonicalizer.Canonicalize(document);

        Assert.Equal(
            "message M(id = 1, channel = control) {\n  1: u8 a;\n  2: u8 b;\n  3: u8 c;\n}\n",
            text);
    }

    [Fact]
    public void Canonicalize_Flags_SortedByBitValue()
    {
        var document = RequireDocument("component C(id = 1, flags = persistent | server_only) { 1: u8 x; }");

        string text = SchemaCanonicalizer.Canonicalize(document);

        Assert.Contains("flags = server_only | persistent", text);
    }

    [Fact]
    public void Canonicalize_ReservedRanges_SortedAndSingletonsCollapsed()
    {
        var document = RequireDocument("message M(id = 1) { reserved 20-22, 10, 5; }");

        string text = SchemaCanonicalizer.Canonicalize(document);

        Assert.Equal(
            "message M(id = 1, channel = control) {\n  reserved 5, 10, 20-22;\n}\n",
            text);
    }

    [Fact]
    public void Canonicalize_NestedGenerics_RenderedCanonically()
    {
        var document = RequireDocument("message M(id = 1) { 1: optional<array<optional<u64>, 3>> tricky; }");

        string text = SchemaCanonicalizer.Canonicalize(document);

        Assert.Equal(
            "message M(id = 1, channel = control) {\n  1: optional<array<optional<u64>, 3>> tricky;\n}\n",
            text);
    }

    [Fact]
    public void Canonicalize_DefaultValues_UseInvariantDigits()
    {
        var document = RequireDocument("message M(id = 1) { 1: u8 a = 0007; 2: bool b = false; }");

        string text = SchemaCanonicalizer.Canonicalize(document);

        Assert.Contains("1: u8 a = 7;", text);
        Assert.Contains("2: bool b = false;", text);
    }

    [Fact]
    public void Canonicalize_EmptyDocument_ReturnsEmptyText()
    {
        var document = RequireDocument(string.Empty);

        Assert.Equal(string.Empty, SchemaCanonicalizer.Canonicalize(document));
    }

    [Fact]
    public void Canonicalize_NullDocument_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => SchemaCanonicalizer.Canonicalize(null!));
    }

    [Theory]
    [InlineData("reserved 10-12;", "10-12")]
    [InlineData("reserved 10, 11, 12;", "10-12")]
    [InlineData("reserved 12, 11, 10;", "10-12")]
    [InlineData("reserved 010-012;", "10-12")]
    [InlineData("reserved 10-12, 13;", "10-13")]
    [InlineData("reserved 10-13;", "10-13")]
    [InlineData("reserved 13, 10-12;", "10-13")]
    [InlineData("reserved 10-12, 11-13;", "10-13")]
    public void Canonicalize_ReservedRangeSpellings_ProduceIdenticalText(string reserved, string canonicalRange)
    {
        var document = RequireDocument("message M(id = 1) { " + reserved + " }");

        string text = SchemaCanonicalizer.Canonicalize(document);

        Assert.Equal(
            "message M(id = 1, channel = control) {\n  reserved " + canonicalRange + ";\n}\n",
            text);
    }

    [Fact]
    public void Canonicalize_ReservedRangeEquivalents_ShareOneCanonicalText()
    {
        string[] spellings =
        {
            "reserved 10-12, 13;",
            "reserved 10, 11, 12, 13;",
            "reserved 10-13;",
            "reserved 13, 10-12;",
        };

        string expected = SchemaCanonicalizer.Canonicalize(
            RequireDocument("message M(id = 1) { " + spellings[0] + " }"));
        for (int i = 1; i < spellings.Length; i++)
        {
            Assert.Equal(
                expected,
                SchemaCanonicalizer.Canonicalize(
                    RequireDocument("message M(id = 1) { " + spellings[i] + " }")));
        }

        Assert.Contains("reserved 10-13;", expected);
    }

    [Fact]
    public void Canonicalize_ReservedRanges_CoalescedIntoMaximalRanges()
    {
        var document = RequireDocument("message M(id = 1) { reserved 1, 2, 4-6, 7, 9, 20-22, 22-25; }");

        string text = SchemaCanonicalizer.Canonicalize(document);

        Assert.Equal(
            "message M(id = 1, channel = control) {\n  reserved 1-2, 4-7, 9, 20-25;\n}\n",
            text);
    }

    [Fact]
    public void Canonicalize_PackageOnlyDocument_EndsWithSingleNewline()
    {
        var document = RequireDocument("package only.here;");

        string text = SchemaCanonicalizer.Canonicalize(document);

        Assert.Equal("package only.here;\n", text);
        Assert.DoesNotContain("\n\n", text);
    }

    [Fact]
    public void Canonicalize_DeclarationWithoutId_Throws()
    {
        var parsed = SchemaParser.Parse("message A() { }");
        Assert.NotNull(parsed.Document);

        Assert.Throws<InvalidOperationException>(() => SchemaCanonicalizer.Canonicalize(parsed.Document!));
    }

    [Fact]
    public void Canonicalize_HandBuiltDeclarationWithoutId_Throws()
    {
        var declaration = new CommandDeclaration(
            "A",
            null,
            Array.Empty<FieldDeclaration>(),
            Array.Empty<ReservedRange>(),
            new SourceSpan(0, 7, 1, 1));
        var document = new SchemaDocument(null, new SchemaDeclaration[] { declaration });

        Assert.Throws<InvalidOperationException>(() => SchemaCanonicalizer.Canonicalize(document));
    }

    [Fact]
    public void Canonicalize_CrlfFullSample_MatchesLfText()
    {
        string lf = SchemaCanonicalizer.Canonicalize(RequireDocument(SchemaSamples.Full));
        string crlf = SchemaCanonicalizer.Canonicalize(
            RequireDocument(SchemaSamples.Full.Replace("\n", "\r\n")));

        Assert.Equal(lf, crlf);
        Assert.DoesNotContain("\r", crlf);
    }

    [Fact]
    public void Canonicalize_HandBuiltDocument_IsDeterministic()
    {
        var declaration = new MessageDeclaration(
            "A",
            1,
            ChannelKind.Control,
            new[]
            {
                new FieldDeclaration(
                    1,
                    "x",
                    new PrimitiveTypeReference(PrimitiveKind.U8),
                    null,
                    new SourceSpan(0, 1, 1, 1)),
            },
            Array.Empty<ReservedRange>(),
            new SourceSpan(0, 7, 1, 1));
        var document = new SchemaDocument(null, new SchemaDeclaration[] { declaration });

        string text = SchemaCanonicalizer.Canonicalize(document);

        Assert.Equal("message A(id = 1, channel = control) {\n  1: u8 x;\n}\n", text);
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
