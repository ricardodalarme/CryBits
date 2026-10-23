using CryBits.Protocol.Schema.Lexing;
using CryBits.Protocol.Schema.Model;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CryBits.Protocol.Schema.Parsing;

/// <summary>
/// Hand-written recursive-descent parser for <c>.cbs</c> schema text. The parser
/// never throws for malformed input; it reports diagnostics and recovers at
/// declaration and field boundaries so a single mistake does not cascade.
/// </summary>
public static class SchemaParser
{
    /// <summary>Parses schema source text.</summary>
    /// <param name="text">Schema source text. LF and CRLF line endings are both supported.</param>
    /// <returns>A best-effort document plus every diagnostic found, in source order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static SchemaParseResult Parse(string text)
    {
        if (text is null)
        {
            throw new ArgumentNullException(nameof(text));
        }

        var lexer = new SchemaLexer(text);
        var tokens = lexer.Tokenize();

        IReadOnlyList<SchemaDiagnostic> lexDiagnostics = lexer.Diagnostics;
        var diagnostics = new List<SchemaDiagnostic>(lexDiagnostics.Count);
        for (int i = 0; i < lexDiagnostics.Count; i++)
        {
            diagnostics.Add(lexDiagnostics[i]);
        }

        var filtered = new List<SchemaToken>(tokens.Count);
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Kind != SchemaTokenKind.Error)
            {
                filtered.Add(tokens[i]);
            }
        }

        var engine = new SchemaParserEngine(filtered.ToArray(), diagnostics);
        return engine.Run();
    }
}

/// <summary>Parsing state for one <see cref="SchemaParser.Parse"/> call.</summary>
internal sealed class SchemaParserEngine
{
    private readonly SchemaToken[] _tokens;
    private readonly List<SchemaDiagnostic> _diagnostics;
    private int _index;

    internal SchemaParserEngine(SchemaToken[] tokens, List<SchemaDiagnostic> diagnostics)
    {
        _tokens = tokens;
        _diagnostics = diagnostics;
    }

    private SchemaToken Current => _tokens[_index];

    /// <summary>
    /// Returns whether the parser is positioned at the start of a declaration. Used
    /// inside a body as evidence that the body's closing <c>}</c> is missing: a
    /// declaration keyword alone is not enough because member and field names may
    /// legally collide with keywords, but a keyword followed by a name starts a
    /// declaration.
    /// </summary>
    private bool IsDeclarationStart()
    {
        if (Current.Kind != SchemaTokenKind.Identifier || !SchemaKeywords.IsDeclarationKeyword(Current.Text))
        {
            return false;
        }

        return _index + 1 < _tokens.Length && _tokens[_index + 1].Kind == SchemaTokenKind.Identifier;
    }

    internal SchemaParseResult Run()
    {
        string? package = null;
        var declarations = new List<SchemaDeclaration>();

        if (Current.IsIdentifier("package"))
        {
            package = ParsePackageClause();
        }

        while (Current.Kind != SchemaTokenKind.EndOfFile)
        {
            int before = _index;
            var declaration = ParseDeclaration();
            if (declaration != null)
            {
                declarations.Add(declaration);
            }

            if (_index == before)
            {
                Advance();
            }
        }

        SchemaDiagnosticOrder.Sort(_diagnostics);
        return new SchemaParseResult(new SchemaDocument(package, declarations), _diagnostics);
    }

    // ----- declaration level -------------------------------------------------

    private string? ParsePackageClause()
    {
        Advance();
        string? name = ParseQualifiedName("Expected a package name but found " + Current + ".");
        if (name == null)
        {
            RecoverToDeclarationBoundary();
            return null;
        }

        if (!Match(SchemaTokenKind.Semicolon))
        {
            Error(SchemaDiagnosticCodes.ParseExpectedToken, "Expected ';' after package '" + name + "'.");
            RecoverToDeclarationBoundary();
        }

        return name;
    }

    private SchemaDeclaration? ParseDeclaration()
    {
        if (Current.Kind != SchemaTokenKind.Identifier)
        {
            if (Current.Kind == SchemaTokenKind.CloseBrace)
            {
                Error(SchemaDiagnosticCodes.ParseUnexpectedToken, "Unexpected '}'.");
                Advance();
                return null;
            }

            Error(SchemaDiagnosticCodes.ParseUnexpectedToken, "Expected a declaration but found " + Current + ".");
            Advance();
            return null;
        }

        switch (Current.Text)
        {
            case "enum":
                return ParseEnum();
            case "struct":
                return ParseStruct();
            case "message":
                return ParseMessage();
            case "component":
                return ParseComponent();
            case "command":
                return ParseContainerDeclaration(SchemaDeclarationKind.Command);
            case "event":
                return ParseContainerDeclaration(SchemaDeclarationKind.Event);
            case "package":
                Error(SchemaDiagnosticCodes.ParseMisplacedPackage, "The package clause must precede all declarations.");
                ParsePackageClause();
                return null;
            default:
                Error(SchemaDiagnosticCodes.ParseUnknownDeclaration, "Unknown declaration keyword '" + Current.Text + "'.");
                RecoverToDeclarationBoundary();
                return null;
        }
    }

    private SchemaDeclaration? ParseEnum()
    {
        var keyword = Advance();
        var nameToken = ParseDeclarationName("enum");
        if (nameToken == null)
        {
            RecoverToDeclarationBoundary();
            return null;
        }

        string name = nameToken.Value.Text;
        if (!Match(SchemaTokenKind.OpenBrace))
        {
            Error(SchemaDiagnosticCodes.ParseExpectedToken, "Expected '{' after enum '" + name + "' but found " + Current + ".");
            RecoverToDeclarationBoundary();
            return null;
        }

        var members = new List<EnumMember>();
        while (Current.Kind != SchemaTokenKind.EndOfFile && Current.Kind != SchemaTokenKind.CloseBrace)
        {
            if (IsDeclarationStart())
            {
                // A declaration cannot start inside an enum body: the closing '}' is
                // missing. Stop here so the following declaration survives; the body-end
                // check reports the missing brace exactly once.
                break;
            }

            if (Current.Kind != SchemaTokenKind.Identifier)
            {
                Error(SchemaDiagnosticCodes.ParseExpectedIdentifier, "Expected an enum member name but found " + Current + ".");
                RecoverField();
                continue;
            }

            var memberToken = Advance();
            if (!Match(SchemaTokenKind.Equals))
            {
                Error(
                    SchemaDiagnosticCodes.ParseExpectedToken,
                    "Expected '=' after enum member '" + memberToken.Text + "' but found " + Current + ".");
                RecoverField();
                continue;
            }

            if (Current.Kind != SchemaTokenKind.Number)
            {
                Error(
                    SchemaDiagnosticCodes.ParseExpectedNumber,
                    "Expected a numeric value for enum member '" + memberToken.Text + "' but found " + Current + ".");
                RecoverField();
                continue;
            }

            int? value = ReadInt32(Advance(), "Enum member value");
            if (value == null)
            {
                RecoverField();
                continue;
            }

            if (!Match(SchemaTokenKind.Semicolon))
            {
                Error(
                    SchemaDiagnosticCodes.ParseExpectedToken,
                    "Expected ';' after enum member '" + memberToken.Text + "' but found " + Current + ".");
            }

            members.Add(new EnumMember(memberToken.Text, value.Value, memberToken.Span));
        }

        ExpectBodyEnd("enum '" + name + "'");
        return new EnumDeclaration(name, members, keyword.Span);
    }

    private SchemaDeclaration? ParseStruct()
    {
        var keyword = Advance();
        var nameToken = ParseDeclarationName("struct");
        if (nameToken == null)
        {
            RecoverToDeclarationBoundary();
            return null;
        }

        string name = nameToken.Value.Text;
        var fields = new List<FieldDeclaration>();
        var ranges = new List<ReservedRange>();
        if (!BeginBody("struct '" + name + "'"))
        {
            return null;
        }

        ParseContainerBody(fields, ranges, "struct '" + name + "'");
        return new StructDeclaration(name, fields, ranges, keyword.Span);
    }

    private SchemaDeclaration? ParseMessage()
    {
        var keyword = Advance();
        var nameToken = ParseDeclarationName("message");
        if (nameToken == null)
        {
            RecoverToDeclarationBoundary();
            return null;
        }

        string name = nameToken.Value.Text;
        var header = ParseHeader(allowChannel: true, allowFlags: false);
        if (!header.Success)
        {
            RecoverToDeclarationBoundary();
            return null;
        }

        var fields = new List<FieldDeclaration>();
        var ranges = new List<ReservedRange>();
        if (!BeginBody("message '" + name + "'"))
        {
            return null;
        }

        ParseContainerBody(fields, ranges, "message '" + name + "'");
        return new MessageDeclaration(name, header.Id, header.Channel, fields, ranges, keyword.Span);
    }

    private SchemaDeclaration? ParseComponent()
    {
        var keyword = Advance();
        var nameToken = ParseDeclarationName("component");
        if (nameToken == null)
        {
            RecoverToDeclarationBoundary();
            return null;
        }

        string name = nameToken.Value.Text;
        var header = ParseHeader(allowChannel: false, allowFlags: true);
        if (!header.Success)
        {
            RecoverToDeclarationBoundary();
            return null;
        }

        var fields = new List<FieldDeclaration>();
        var ranges = new List<ReservedRange>();
        if (!BeginBody("component '" + name + "'"))
        {
            return null;
        }

        ParseContainerBody(fields, ranges, "component '" + name + "'");
        return new ComponentDeclaration(name, header.Id, header.Flags, fields, ranges, keyword.Span);
    }

    private SchemaDeclaration? ParseContainerDeclaration(SchemaDeclarationKind kind)
    {
        var keyword = Advance();
        string keywordText = kind == SchemaDeclarationKind.Command ? "command" : "event";
        var nameToken = ParseDeclarationName(keywordText);
        if (nameToken == null)
        {
            RecoverToDeclarationBoundary();
            return null;
        }

        string name = nameToken.Value.Text;
        var header = ParseHeader(allowChannel: false, allowFlags: false);
        if (!header.Success)
        {
            RecoverToDeclarationBoundary();
            return null;
        }

        var fields = new List<FieldDeclaration>();
        var ranges = new List<ReservedRange>();
        if (!BeginBody(keywordText + " '" + name + "'"))
        {
            return null;
        }

        ParseContainerBody(fields, ranges, keywordText + " '" + name + "'");

        if (kind == SchemaDeclarationKind.Command)
        {
            return new CommandDeclaration(name, header.Id, fields, ranges, keyword.Span);
        }

        return new EventDeclaration(name, header.Id, fields, ranges, keyword.Span);
    }

    private SchemaToken? ParseDeclarationName(string keyword)
    {
        if (Current.Kind != SchemaTokenKind.Identifier)
        {
            Error(
                SchemaDiagnosticCodes.ParseExpectedIdentifier,
                "Expected a name after '" + keyword + "' but found " + Current + ".");
            return null;
        }

        var token = Advance();
        if (SchemaKeywords.IsReservedName(token.Text))
        {
            Error(
                SchemaDiagnosticCodes.ParseReservedName,
                "'" + token.Text + "' is a reserved word and cannot be used as a " + keyword + " name.",
                token.Span);
            return null;
        }

        return token;
    }

    private bool BeginBody(string declarationDescription)
    {
        if (Match(SchemaTokenKind.OpenBrace))
        {
            return true;
        }

        Error(
            SchemaDiagnosticCodes.ParseExpectedToken,
            "Expected '{' after " + declarationDescription + " but found " + Current + ".");
        RecoverToDeclarationBoundary();
        return false;
    }

    // ----- declaration headers ----------------------------------------------

    private HeaderResult ParseHeader(bool allowChannel, bool allowFlags)
    {
        if (!Match(SchemaTokenKind.OpenParen))
        {
            Error(SchemaDiagnosticCodes.ParseExpectedToken, "Expected '(' but found " + Current + ".");
            return new HeaderResult(null, ChannelKind.Control, ComponentFlags.None, false);
        }

        int? id = null;
        bool sawId = false;
        bool sawChannel = false;
        bool sawFlags = false;
        ChannelKind channel = ChannelKind.Control;
        ComponentFlags flags = ComponentFlags.None;
        bool success = true;

        while (Current.Kind != SchemaTokenKind.EndOfFile && Current.Kind != SchemaTokenKind.CloseParen)
        {
            if (Current.Kind != SchemaTokenKind.Identifier)
            {
                Error(SchemaDiagnosticCodes.ParseExpectedIdentifier, "Expected a header key but found " + Current + ".");
                success = false;
                SkipToHeaderEnd();
                break;
            }

            var key = Advance();
            if (!Match(SchemaTokenKind.Equals))
            {
                Error(
                    SchemaDiagnosticCodes.ParseExpectedToken,
                    "Expected '=' after header key '" + key.Text + "' but found " + Current + ".");
                success = false;
                SkipToHeaderEnd();
                break;
            }

            if (string.Equals(key.Text, "id", StringComparison.Ordinal))
            {
                if (sawId)
                {
                    Error(SchemaDiagnosticCodes.ParseDuplicateHeaderKey, "Duplicate header key 'id'.", key.Span);
                }

                sawId = true;
                if (Current.Kind != SchemaTokenKind.Number)
                {
                    Error(
                        SchemaDiagnosticCodes.ParseExpectedNumber,
                        "Expected a numeric id but found " + Current + ".");
                    success = false;
                    SkipToHeaderEnd();
                    break;
                }

                int? value = ReadInt32(Advance(), "The declaration id");
                if (value == null)
                {
                    success = false;
                }
                else
                {
                    id = value;
                }
            }
            else if (string.Equals(key.Text, "channel", StringComparison.Ordinal) && allowChannel)
            {
                if (sawChannel)
                {
                    Error(SchemaDiagnosticCodes.ParseDuplicateHeaderKey, "Duplicate header key 'channel'.", key.Span);
                }

                sawChannel = true;
                if (!ParseChannelValue(out ChannelKind parsedChannel))
                {
                    success = false;
                }
                else
                {
                    channel = parsedChannel;
                }
            }
            else if (string.Equals(key.Text, "flags", StringComparison.Ordinal) && allowFlags)
            {
                if (sawFlags)
                {
                    Error(SchemaDiagnosticCodes.ParseDuplicateHeaderKey, "Duplicate header key 'flags'.", key.Span);
                }

                sawFlags = true;
                if (!ParseFlags(out ComponentFlags parsedFlags))
                {
                    success = false;
                }
                else
                {
                    flags = parsedFlags;
                }
            }
            else
            {
                Error(SchemaDiagnosticCodes.ParseUnknownHeaderKey, "Unknown header key '" + key.Text + "'.", key.Span);
                success = false;
                SkipToHeaderEnd();
                break;
            }

            if (Current.Kind != SchemaTokenKind.Comma)
            {
                break;
            }

            Advance();
            if (Current.Kind == SchemaTokenKind.CloseParen)
            {
                Error(
                    SchemaDiagnosticCodes.ParseUnexpectedToken,
                    "Expected a header key after ',' but found " + Current + ".");
                success = false;
                break;
            }
        }

        if (!Match(SchemaTokenKind.CloseParen))
        {
            Error(SchemaDiagnosticCodes.ParseExpectedToken, "Expected ')' but found " + Current + ".");
            success = false;
        }

        return new HeaderResult(id, channel, flags, success);
    }

    private bool ParseChannelValue(out ChannelKind channel)
    {
        channel = ChannelKind.Control;
        if (Current.Kind != SchemaTokenKind.Identifier)
        {
            Error(
                SchemaDiagnosticCodes.ChannelInvalid,
                "Expected a channel name but found " + Current + ".");
            return false;
        }

        var token = Advance();
        if (SchemaKeywords.TryParseChannel(token.Text, out channel))
        {
            return true;
        }

        channel = ChannelKind.Control;
        Error(
            SchemaDiagnosticCodes.ChannelInvalid,
            "Unknown channel '" + token.Text + "'. Expected control, commands, bulk, or snapshots.",
            token.Span);
        return false;
    }

    private bool ParseFlags(out ComponentFlags flags)
    {
        flags = ComponentFlags.None;
        bool success = true;
        var seen = new List<ComponentFlags>();
        SourceSpan? firstSpan = null;
        SourceSpan lastSpan = default;

        while (true)
        {
            if (Current.Kind != SchemaTokenKind.Identifier)
            {
                Error(SchemaDiagnosticCodes.FlagInvalid, "Expected a flag name but found " + Current + ".");
                return false;
            }

            var token = Advance();
            if (!SchemaKeywords.TryParseFlag(token.Text, out ComponentFlags flag))
            {
                Error(
                    SchemaDiagnosticCodes.FlagInvalid,
                    "Unknown flag '" + token.Text + "'. Expected replicated, server_only, or persistent.",
                    token.Span);
                success = false;
            }
            else if (seen.Contains(flag))
            {
                Error(SchemaDiagnosticCodes.FlagDuplicate, "Duplicate flag '" + token.Text + "'.", token.Span);
                success = false;
            }
            else
            {
                seen.Add(flag);
                flags |= flag;
            }

            firstSpan ??= token.Span;
            lastSpan = token.Span;

            if (Current.Kind != SchemaTokenKind.Pipe)
            {
                break;
            }

            Advance();
        }

        if ((flags & ComponentFlags.ServerOnly) != 0 && (flags & ComponentFlags.Replicated) != 0)
        {
            SourceSpan span = firstSpan ?? lastSpan;
            Error(
                SchemaDiagnosticCodes.FlagConflict,
                "'server_only' implies the component is not replicated; "
                    + "'replicated' and 'server_only' cannot be combined.",
                new SourceSpan(span.Start, lastSpan.End - span.Start, span.Line, span.Column));
            success = false;
        }

        return success;
    }

    // ----- declaration bodies -----------------------------------------------

    private void ParseContainerBody(
        List<FieldDeclaration> fields,
        List<ReservedRange> ranges,
        string declarationDescription)
    {
        while (Current.Kind != SchemaTokenKind.EndOfFile && Current.Kind != SchemaTokenKind.CloseBrace)
        {
            if (IsDeclarationStart())
            {
                // A declaration cannot start inside a field body: the closing '}' is
                // missing. Resume at the declaration so it is parsed instead of being
                // consumed as a bogus field; ExpectBodyEnd reports the missing brace once.
                break;
            }

            if (Current.Kind == SchemaTokenKind.Number)
            {
                var field = ParseField();
                if (field != null)
                {
                    fields.Add(field);
                }

                continue;
            }

            if (Current.IsIdentifier("reserved"))
            {
                ParseReserved(ranges);
                continue;
            }

            Error(
                SchemaDiagnosticCodes.ParseUnexpectedToken,
                "Expected a field or 'reserved' in " + declarationDescription + " but found " + Current + ".");
            RecoverField();
        }

        ExpectBodyEnd(declarationDescription);
    }

    private void ExpectBodyEnd(string declarationDescription)
    {
        if (!Match(SchemaTokenKind.CloseBrace))
        {
            Error(
                SchemaDiagnosticCodes.ParseExpectedToken,
                "Expected '}' to close " + declarationDescription + " but found " + Current + ".");
        }
    }

    private FieldDeclaration? ParseField()
    {
        var idToken = Advance();
        int? id = ReadInt32(idToken, "The field id");
        if (id == null)
        {
            RecoverField();
            return null;
        }

        if (!Match(SchemaTokenKind.Colon))
        {
            Error(SchemaDiagnosticCodes.ParseExpectedToken, "Expected ':' after field id " + idToken.Text + ".");
            RecoverField();
            return null;
        }

        var type = ParseTypeReference();
        if (type == null)
        {
            RecoverField();
            return null;
        }

        if (Current.Kind != SchemaTokenKind.Identifier)
        {
            Error(SchemaDiagnosticCodes.ParseExpectedIdentifier, "Expected a field name but found " + Current + ".");
            RecoverField();
            return null;
        }

        var nameToken = Advance();
        string? defaultValue = null;
        if (Match(SchemaTokenKind.Equals))
        {
            defaultValue = ParseDefaultValue();
        }

        if (!Match(SchemaTokenKind.Semicolon))
        {
            Error(
                SchemaDiagnosticCodes.ParseExpectedToken,
                "Expected ';' after field '" + nameToken.Text + "' but found " + Current + ".");
        }

        return new FieldDeclaration(id.Value, nameToken.Text, type, defaultValue, idToken.Span);
    }

    private string? ParseDefaultValue()
    {
        if (Current.Kind == SchemaTokenKind.Number)
        {
            var token = Advance();
            if (token.NumberOverflowed)
            {
                // The lexer already reported schema.lex.number_too_large; the clamped
                // placeholder must never become a canonical default value.
                return null;
            }

            return token.NumberValue.ToString(CultureInfo.InvariantCulture);
        }

        if (Current.Kind == SchemaTokenKind.Identifier
            && (Current.IsIdentifier("true") || Current.IsIdentifier("false")))
        {
            return Advance().Text;
        }

        Error(
            SchemaDiagnosticCodes.ParseInvalidDefaultValue,
            "Expected a number, 'true', or 'false' but found " + Current + ".");
        SkipToFieldEnd();
        return null;
    }

    private void ParseReserved(List<ReservedRange> ranges)
    {
        Advance();

        while (true)
        {
            if (Current.Kind != SchemaTokenKind.Number)
            {
                Error(SchemaDiagnosticCodes.ParseExpectedNumber, "Expected a reserved field id but found " + Current + ".");
                RecoverField();
                return;
            }

            int? start = ReadInt32(Advance(), "The reserved range start");
            if (start == null)
            {
                RecoverField();
                return;
            }

            int end = start.Value;
            if (Match(SchemaTokenKind.Minus))
            {
                if (Current.Kind != SchemaTokenKind.Number)
                {
                    Error(
                        SchemaDiagnosticCodes.ParseExpectedNumber,
                        "Expected the end of the reserved range but found " + Current + ".");
                    RecoverField();
                    return;
                }

                int? parsedEnd = ReadInt32(Advance(), "The reserved range end");
                if (parsedEnd == null)
                {
                    RecoverField();
                    return;
                }

                end = parsedEnd.Value;
            }

            ranges.Add(new ReservedRange(start.Value, end));

            if (Current.Kind != SchemaTokenKind.Comma)
            {
                break;
            }

            Advance();
        }

        if (!Match(SchemaTokenKind.Semicolon))
        {
            Error(SchemaDiagnosticCodes.ParseExpectedToken, "Expected ';' after reserved ranges but found " + Current + ".");
            RecoverField();
        }
    }

    // ----- types -------------------------------------------------------------

    private TypeReference? ParseTypeReference(int depth = 0)
    {
        if (depth > SchemaLimits.TypeNestingMax)
        {
            Error(
                SchemaDiagnosticCodes.TypeNestingTooDeep,
                "Type nesting exceeds the maximum of " + SchemaLimits.TypeNestingMax.ToString(CultureInfo.InvariantCulture) + " levels.");
            return null;
        }

        if (Current.Kind != SchemaTokenKind.Identifier)
        {
            Error(SchemaDiagnosticCodes.ParseExpectedType, "Expected a type but found " + Current + ".");
            return null;
        }

        var token = Advance();

        if (SchemaKeywords.TryParsePrimitive(token.Text, out PrimitiveKind primitive))
        {
            return new PrimitiveTypeReference(primitive);
        }

        switch (token.Text)
        {
            case "asset_id":
                if (Current.Kind == SchemaTokenKind.LessThan)
                {
                    Error(
                        SchemaDiagnosticCodes.ParseUnexpectedGenericArguments,
                        "'asset_id' does not take generic arguments.",
                        Current.Span);
                    SkipGenericArguments();
                }

                return new AssetIdTypeReference();
            case "array":
                return ParseArrayType(depth);
            case "optional":
                return ParseOptionalType(depth);
            case "fixed_string":
                return ParseFixedStringType();
            case "content_id":
                return ParseContentIdType();
            default:
                break;
        }

        string? name = ParseQualifiedNameTail(token);
        if (name == null)
        {
            return null;
        }

        if (Current.Kind == SchemaTokenKind.LessThan)
        {
            Error(SchemaDiagnosticCodes.ParseUnknownGenericType, "Unknown generic type '" + name + "'.", token.Span);
            SkipGenericArguments();
        }

        return new NamedTypeReference(name);
    }

    private TypeReference? ParseArrayType(int depth)
    {
        if (!Match(SchemaTokenKind.LessThan))
        {
            Error(SchemaDiagnosticCodes.ParseExpectedToken, "Expected '<' after 'array' but found " + Current + ".");
            return null;
        }

        var element = ParseTypeReference(depth + 1);
        if (element == null)
        {
            return null;
        }

        if (!Match(SchemaTokenKind.Comma))
        {
            Error(SchemaDiagnosticCodes.ParseExpectedToken, "Expected ',' in 'array' type but found " + Current + ".");
            return null;
        }

        if (Current.Kind != SchemaTokenKind.Number)
        {
            Error(SchemaDiagnosticCodes.ParseExpectedNumber, "Expected an array length but found " + Current + ".");
            return null;
        }

        int? length = ReadInt32(Advance(), "Array length");
        if (length == null)
        {
            return null;
        }

        if (!Match(SchemaTokenKind.GreaterThan))
        {
            Error(SchemaDiagnosticCodes.ParseExpectedToken, "Expected '>' after array length but found " + Current + ".");
            return null;
        }

        return new ArrayTypeReference(element, length.Value);
    }

    private TypeReference? ParseOptionalType(int depth)
    {
        if (!Match(SchemaTokenKind.LessThan))
        {
            Error(SchemaDiagnosticCodes.ParseExpectedToken, "Expected '<' after 'optional' but found " + Current + ".");
            return null;
        }

        var element = ParseTypeReference(depth + 1);
        if (element == null)
        {
            return null;
        }

        if (!Match(SchemaTokenKind.GreaterThan))
        {
            Error(SchemaDiagnosticCodes.ParseExpectedToken, "Expected '>' to close 'optional' but found " + Current + ".");
            return null;
        }

        return new OptionalTypeReference(element);
    }

    private TypeReference? ParseFixedStringType()
    {
        if (!Match(SchemaTokenKind.LessThan))
        {
            Error(SchemaDiagnosticCodes.ParseExpectedToken, "Expected '<' after 'fixed_string' but found " + Current + ".");
            return null;
        }

        if (Current.Kind != SchemaTokenKind.Number)
        {
            Error(SchemaDiagnosticCodes.ParseExpectedNumber, "Expected a fixed string length but found " + Current + ".");
            return null;
        }

        int? length = ReadInt32(Advance(), "Fixed string length");
        if (length == null)
        {
            return null;
        }

        if (!Match(SchemaTokenKind.GreaterThan))
        {
            Error(
                SchemaDiagnosticCodes.ParseExpectedToken,
                "Expected '>' after fixed string length but found " + Current + ".");
            return null;
        }

        return new FixedStringTypeReference(length.Value);
    }

    private TypeReference? ParseContentIdType()
    {
        if (!Match(SchemaTokenKind.LessThan))
        {
            Error(SchemaDiagnosticCodes.ParseExpectedToken, "Expected '<' after 'content_id' but found " + Current + ".");
            return null;
        }

        string? name = ParseQualifiedName("Expected a content type name but found " + Current + ".");
        if (name == null)
        {
            return null;
        }

        if (!Match(SchemaTokenKind.GreaterThan))
        {
            Error(SchemaDiagnosticCodes.ParseExpectedToken, "Expected '>' to close 'content_id' but found " + Current + ".");
            return null;
        }

        return new ContentIdTypeReference(name);
    }

    private string? ParseQualifiedName(string message)
    {
        if (Current.Kind != SchemaTokenKind.Identifier)
        {
            Error(SchemaDiagnosticCodes.ParseExpectedIdentifier, message);
            return null;
        }

        return ParseQualifiedNameTail(Advance());
    }

    private string? ParseQualifiedNameTail(SchemaToken first)
    {
        var builder = new StringBuilder(first.Text);
        while (Current.Kind == SchemaTokenKind.Dot)
        {
            Advance();
            if (Current.Kind != SchemaTokenKind.Identifier)
            {
                Error(SchemaDiagnosticCodes.ParseExpectedIdentifier, "Expected a name segment after '.'.");
                return null;
            }

            builder.Append('.').Append(Advance().Text);
        }

        return builder.ToString();
    }

    // ----- recovery helpers --------------------------------------------------

    private int? ReadInt32(SchemaToken token, string description)
    {
        if (token.NumberOverflowed)
        {
            // The lexer already reported schema.lex.number_too_large for this literal;
            // do not add a second range diagnostic and never use the clamped value.
            return null;
        }

        if (token.NumberValue > int.MaxValue)
        {
            Error(
                SchemaDiagnosticCodes.ParseNumberOutOfRange,
                description + " must fit in a 32-bit signed integer.",
                token.Span);
            return null;
        }

        return (int)token.NumberValue;
    }

    private SchemaToken Advance()
    {
        SchemaToken token = _tokens[_index];
        if (_index < _tokens.Length - 1)
        {
            _index++;
        }

        return token;
    }

    private bool Match(SchemaTokenKind kind)
    {
        if (Current.Kind != kind)
        {
            return false;
        }

        Advance();
        return true;
    }

    private void Error(string code, string message)
    {
        Error(code, message, Current.Span);
    }

    private void Error(string code, string message, SourceSpan span)
    {
        _diagnostics.Add(new SchemaDiagnostic(code, SchemaSeverity.Error, message, span));
    }

    private void RecoverToDeclarationBoundary()
    {
        while (Current.Kind != SchemaTokenKind.EndOfFile)
        {
            if (Current.Kind == SchemaTokenKind.OpenBrace)
            {
                SkipBalancedBlock();
                continue;
            }

            if (Current.Kind == SchemaTokenKind.CloseBrace)
            {
                Advance();
                return;
            }

            if (Current.Kind == SchemaTokenKind.Identifier && SchemaKeywords.IsDeclarationKeyword(Current.Text))
            {
                return;
            }

            Advance();
        }
    }

    private void RecoverField()
    {
        SkipToFieldEnd();
        if (Current.Kind == SchemaTokenKind.Semicolon)
        {
            Advance();
        }
    }

    private void SkipToFieldEnd()
    {
        while (Current.Kind != SchemaTokenKind.EndOfFile
            && Current.Kind != SchemaTokenKind.Semicolon
            && Current.Kind != SchemaTokenKind.CloseBrace)
        {
            if (Current.Kind == SchemaTokenKind.OpenBrace)
            {
                SkipBalancedBlock();
                continue;
            }

            Advance();
        }
    }

    private void SkipToHeaderEnd()
    {
        while (Current.Kind != SchemaTokenKind.EndOfFile
            && Current.Kind != SchemaTokenKind.OpenBrace
            && Current.Kind != SchemaTokenKind.CloseParen)
        {
            Advance();
        }
    }

    private void SkipBalancedBlock()
    {
        if (Current.Kind != SchemaTokenKind.OpenBrace)
        {
            return;
        }

        int depth = 0;
        while (Current.Kind != SchemaTokenKind.EndOfFile)
        {
            SchemaTokenKind kind = Current.Kind;
            Advance();
            if (kind == SchemaTokenKind.OpenBrace)
            {
                depth++;
            }
            else if (kind == SchemaTokenKind.CloseBrace)
            {
                depth--;
                if (depth <= 0)
                {
                    return;
                }
            }
        }
    }

    private void SkipGenericArguments()
    {
        if (Current.Kind != SchemaTokenKind.LessThan)
        {
            return;
        }

        int depth = 0;
        while (Current.Kind != SchemaTokenKind.EndOfFile)
        {
            SchemaTokenKind kind = Current.Kind;
            Advance();
            if (kind == SchemaTokenKind.LessThan)
            {
                depth++;
            }
            else if (kind == SchemaTokenKind.GreaterThan)
            {
                depth--;
                if (depth <= 0)
                {
                    return;
                }
            }
        }
    }

    /// <summary>Parsed declaration header values.</summary>
    private readonly struct HeaderResult
    {
        internal HeaderResult(int? id, ChannelKind channel, ComponentFlags flags, bool success)
        {
            Id = id;
            Channel = channel;
            Flags = flags;
            Success = success;
        }

        internal int? Id { get; }

        internal ChannelKind Channel { get; }

        internal ComponentFlags Flags { get; }

        internal bool Success { get; }
    }
}
