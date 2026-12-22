using CryBits.Protocol.Schema.Model;
using CryBits.Protocol.Schema.Parsing;

namespace CryBits.Networking.Tests.Schema;

/// <summary>Parser structural tests over valid schema text.</summary>
public sealed class SchemaParserTests
{
    [Fact]
    public void Parse_FullSample_ProducesEveryDeclarationKind()
    {
        var result = SchemaParser.Parse(SchemaSamples.Full);

        Assert.Empty(result.Diagnostics);
        Assert.True(result.IsValid);
        var document = result.Document;
        Assert.NotNull(document);
        Assert.Equal("crybits.net.protocol", document!.Package);
        Assert.Equal(
            new[]
            {
                SchemaDeclarationKind.Enum,
                SchemaDeclarationKind.Component,
                SchemaDeclarationKind.Message,
                SchemaDeclarationKind.Message,
                SchemaDeclarationKind.Command,
                SchemaDeclarationKind.Event,
                SchemaDeclarationKind.Message,
            },
            document.Declarations.Select(declaration => declaration.DeclarationKind));
        Assert.Equal(
            new[] { "ChatChannel", "Transform", "MoveRequest", "MoveReply", "Say", "Said", "Nested" },
            document.Declarations.Select(declaration => declaration.Name));
    }

    [Fact]
    public void Parse_EnumDeclaration_ReadsMembersInSourceOrder()
    {
        var document = RequireDocument("enum ChatChannel { Local = 0; Global = 1; Trade = 2; }");
        var declaration = Assert.IsType<EnumDeclaration>(Assert.Single(document.Declarations));

        Assert.Null(declaration.Id);
        Assert.Equal(new[] { "Local", "Global", "Trade" }, declaration.Members.Select(member => member.Name));
        Assert.Equal(new[] { 0, 1, 2 }, declaration.Members.Select(member => member.Value));
    }

    [Fact]
    public void Parse_ComponentDeclaration_ReadsFlagsAsBitmask()
    {
        var document = RequireDocument("component Transform(id = 7, flags = replicated | persistent) { }");
        var declaration = Assert.IsType<ComponentDeclaration>(Assert.Single(document.Declarations));

        Assert.Equal(7, declaration.Id);
        Assert.Equal(ComponentFlags.Replicated | ComponentFlags.Persistent, declaration.Flags);
    }

    [Fact]
    public void Parse_ComponentWithoutFlags_HasNoFlags()
    {
        var document = RequireDocument("component Health(id = 1) { }");
        var declaration = Assert.IsType<ComponentDeclaration>(Assert.Single(document.Declarations));

        Assert.Equal(ComponentFlags.None, declaration.Flags);
    }

    [Fact]
    public void Parse_MessageDeclaration_ReadsChannelAndDefaultChannel()
    {
        var document = RequireDocument(
            "message A(id = 1, channel = snapshots) { }\nmessage B(id = 2) { }");

        var first = Assert.IsType<MessageDeclaration>(document.Declarations[0]);
        var second = Assert.IsType<MessageDeclaration>(document.Declarations[1]);
        Assert.Equal(ChannelKind.Snapshots, first.Channel);
        Assert.Equal(ChannelKind.Control, second.Channel);
    }

    [Fact]
    public void Parse_Fields_ReadIdsNamesTypesAndDefaults()
    {
        var document = RequireDocument(
            "message A(id = 1) { 1: u8 flag = 007; 2: bool ok = true; 3: string name; 4: u64 count = 42; }");
        var message = Assert.IsType<MessageDeclaration>(Assert.Single(document.Declarations));

        Assert.Equal(new[] { 1, 2, 3, 4 }, message.Fields.Select(field => field.Id));
        Assert.Equal(new[] { "flag", "ok", "name", "count" }, message.Fields.Select(field => field.Name));
        Assert.Equal("7", message.Fields[0].DefaultValue);
        Assert.Equal("true", message.Fields[1].DefaultValue);
        Assert.Null(message.Fields[2].DefaultValue);
        Assert.Equal("42", message.Fields[3].DefaultValue);
    }

    [Fact]
    public void Parse_TypeReferences_CoversEveryShape()
    {
        var document = RequireDocument(
            "message A(id = 1) { 1: u8 a; 2: i64 b; 3: array<u32, 4> c; 4: optional<u16> d; "
            + "5: fixed_string<32> e; 6: content_id<World.Map> f; 7: asset_id g; 8: bytes h; }");
        var message = Assert.IsType<MessageDeclaration>(Assert.Single(document.Declarations));

        Assert.Equal(PrimitiveKind.U8, Assert.IsType<PrimitiveTypeReference>(message.Fields[0].Type).Primitive);
        Assert.Equal(PrimitiveKind.I64, Assert.IsType<PrimitiveTypeReference>(message.Fields[1].Type).Primitive);

        var array = Assert.IsType<ArrayTypeReference>(message.Fields[2].Type);
        Assert.Equal(4, array.Length);
        Assert.Equal(PrimitiveKind.U32, Assert.IsType<PrimitiveTypeReference>(array.Element).Primitive);

        var optional = Assert.IsType<OptionalTypeReference>(message.Fields[3].Type);
        Assert.Equal(PrimitiveKind.U16, Assert.IsType<PrimitiveTypeReference>(optional.Element).Primitive);
        Assert.Equal(32, Assert.IsType<FixedStringTypeReference>(message.Fields[4].Type).Length);
        Assert.Equal("World.Map", Assert.IsType<ContentIdTypeReference>(message.Fields[5].Type).TypeName);
        Assert.Equal(TypeReferenceKind.AssetId, message.Fields[6].Type.TypeKind);
        Assert.Equal(PrimitiveKind.Bytes, Assert.IsType<PrimitiveTypeReference>(message.Fields[7].Type).Primitive);
    }

    [Fact]
    public void Parse_NestedGenerics_ProducesNestedStructure()
    {
        var document = RequireDocument("message A(id = 1) { 1: optional<array<optional<u64>, 3>> tricky; }");
        var message = Assert.IsType<MessageDeclaration>(Assert.Single(document.Declarations));

        var optional = Assert.IsType<OptionalTypeReference>(message.Fields[0].Type);
        var array = Assert.IsType<ArrayTypeReference>(optional.Element);
        Assert.Equal(3, array.Length);
        var inner = Assert.IsType<OptionalTypeReference>(array.Element);
        Assert.Equal(PrimitiveKind.U64, Assert.IsType<PrimitiveTypeReference>(inner.Element).Primitive);
    }

    [Fact]
    public void Parse_QualifiedNamedType_KeepsDottedName()
    {
        var document = RequireDocument("message A(id = 1) { 1: Os.Window window; }");
        var message = Assert.IsType<MessageDeclaration>(Assert.Single(document.Declarations));

        Assert.Equal("Os.Window", Assert.IsType<NamedTypeReference>(message.Fields[0].Type).Name);
    }

    [Fact]
    public void Parse_ReservedRanges_ReadsInclusiveRanges()
    {
        var document = RequireDocument("message A(id = 1) { reserved 10-12, 20; }");
        var message = Assert.IsType<MessageDeclaration>(Assert.Single(document.Declarations));

        Assert.Equal(new[] { new ReservedRange(10, 12), new ReservedRange(20, 20) }, message.ReservedRanges);
    }

    [Fact]
    public void Parse_DeclarationAndFieldSpans_AreOneBased()
    {
        var document = RequireDocument("message A(id = 1) {\n  1: u8 x;\n}");
        var message = Assert.IsType<MessageDeclaration>(Assert.Single(document.Declarations));

        Assert.Equal(1, message.Span.Line);
        Assert.Equal(1, message.Span.Column);
        Assert.Equal(2, message.Fields[0].Span.Line);
        Assert.Equal(3, message.Fields[0].Span.Column);
    }

    [Fact]
    public void Parse_WithoutPackage_LeavesPackageNull()
    {
        var document = RequireDocument("enum E { A = 1; }");

        Assert.Null(document.Package);
        Assert.Single(document.Declarations);
    }

    [Fact]
    public void Parse_EmptyText_ProducesEmptyDocument()
    {
        var result = SchemaParser.Parse(string.Empty);

        Assert.Empty(result.Diagnostics);
        Assert.NotNull(result.Document);
        Assert.Empty(result.Document!.Declarations);
        Assert.Null(result.Document.Package);
    }

    [Fact]
    public void Parse_CrLfAndLf_ProduceEquivalentDocuments()
    {
        var lf = SchemaParser.Parse("enum E {\n  A = 1;\n}\n");
        var crlf = SchemaParser.Parse("enum E {\r\n  A = 1;\r\n}\r\n");

        Assert.Empty(lf.Diagnostics);
        Assert.Empty(crlf.Diagnostics);
        Assert.Equal(lf.Document!.Declarations.Count, crlf.Document!.Declarations.Count);
        Assert.Equal(lf.Document.Declarations[0].Name, crlf.Document.Declarations[0].Name);
        var lfMember = Assert.IsType<EnumDeclaration>(lf.Document.Declarations[0]).Members[0];
        var crlfMember = Assert.IsType<EnumDeclaration>(crlf.Document.Declarations[0]).Members[0];
        Assert.Equal(lfMember.Span.Line, crlfMember.Span.Line);
        Assert.Equal(lfMember.Span.Column, crlfMember.Span.Column);
    }

    [Fact]
    public void Parse_NullText_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => SchemaParser.Parse(null!));
    }

    private static SchemaDocument RequireDocument(string text)
    {
        var result = SchemaParser.Parse(text);
        Assert.Empty(result.Diagnostics);
        var document = result.Document;
        Assert.NotNull(document);
        return document!;
    }
}
