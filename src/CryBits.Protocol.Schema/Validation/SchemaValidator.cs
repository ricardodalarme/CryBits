using CryBits.Protocol.Schema.Model;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace CryBits.Protocol.Schema.Validation;

/// <summary>
/// Semantic validation for parsed schema documents. Validation is deterministic
/// and never throws for a document produced by the parser.
/// </summary>
public static class SchemaValidator
{
    /// <summary>Validates a schema document.</summary>
    /// <param name="document">Document to validate.</param>
    /// <returns>The document together with every diagnostic found, ordered by source position, then by diagnostic code.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    public static SchemaValidationResult Validate(SchemaDocument document)
    {
        if (document is null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        var diagnostics = new List<SchemaDiagnostic>();
        Dictionary<string, EnumDeclaration> enums = CollectEnums(document);
        Dictionary<string, StructDeclaration> structs = CollectStructs(document);

        ValidateDeclarationNames(document, diagnostics);
        ValidateIds(document, diagnostics);
        ValidateStructCycles(structs, diagnostics);

        for (int i = 0; i < document.Declarations.Count; i++)
        {
            ValidateDeclaration(document.Declarations[i], enums, structs, diagnostics);
        }

        SchemaDiagnosticOrder.Sort(diagnostics);
        return new SchemaValidationResult(document, diagnostics);
    }

    private static Dictionary<string, StructDeclaration> CollectStructs(SchemaDocument document)
    {
        var structs = new Dictionary<string, StructDeclaration>(StringComparer.Ordinal);
        for (int i = 0; i < document.Declarations.Count; i++)
        {
            if (document.Declarations[i] is StructDeclaration structDeclaration
                && !structs.ContainsKey(structDeclaration.Name))
            {
                structs.Add(structDeclaration.Name, structDeclaration);
            }
        }

        return structs;
    }

    private static Dictionary<string, EnumDeclaration> CollectEnums(SchemaDocument document)
    {
        var enums = new Dictionary<string, EnumDeclaration>(StringComparer.Ordinal);
        for (int i = 0; i < document.Declarations.Count; i++)
        {
            if (document.Declarations[i] is EnumDeclaration enumDeclaration
                && !enums.ContainsKey(enumDeclaration.Name))
            {
                enums.Add(enumDeclaration.Name, enumDeclaration);
            }
        }

        return enums;
    }

    private static void ValidateDeclarationNames(SchemaDocument document, List<SchemaDiagnostic> diagnostics)
    {
        var names = new Dictionary<string, SchemaDeclaration>(StringComparer.Ordinal);
        for (int i = 0; i < document.Declarations.Count; i++)
        {
            var declaration = document.Declarations[i];
            if (names.TryGetValue(declaration.Name, out SchemaDeclaration? original))
            {
                diagnostics.Add(new SchemaDiagnostic(
                    SchemaDiagnosticCodes.DuplicateDeclarationName,
                    SchemaSeverity.Error,
                    "Declaration name '" + declaration.Name + "' is already used by "
                        + original.DeclarationKind.ToString().ToLowerInvariant() + " at " + original.Span + ".",
                    declaration.Span));
            }
            else
            {
                names.Add(declaration.Name, declaration);
            }
        }
    }

    private static void ValidateIds(SchemaDocument document, List<SchemaDiagnostic> diagnostics)
    {
        var wireIds = new Dictionary<int, SchemaDeclaration>();
        var componentIds = new Dictionary<int, SchemaDeclaration>();

        for (int i = 0; i < document.Declarations.Count; i++)
        {
            var declaration = document.Declarations[i];
            switch (declaration.DeclarationKind)
            {
                case SchemaDeclarationKind.Message:
                case SchemaDeclarationKind.Command:
                case SchemaDeclarationKind.Event:
                    ValidateSpaceId(
                        declaration,
                        SchemaLimits.WireIdMin,
                        SchemaLimits.WireIdMax,
                        SchemaDiagnosticCodes.IdWireOutOfRange,
                        SchemaDiagnosticCodes.DuplicateWireId,
                        "wire id",
                        wireIds,
                        diagnostics);
                    break;
                case SchemaDeclarationKind.Component:
                    ValidateSpaceId(
                        declaration,
                        SchemaLimits.ComponentIdMin,
                        SchemaLimits.ComponentIdMax,
                        SchemaDiagnosticCodes.IdComponentOutOfRange,
                        SchemaDiagnosticCodes.DuplicateComponentId,
                        "component id",
                        componentIds,
                        diagnostics);
                    break;
                default:
                    break;
            }
        }
    }

    private static void ValidateSpaceId(
        SchemaDeclaration declaration,
        int minimum,
        int maximum,
        string outOfRangeCode,
        string duplicateCode,
        string description,
        Dictionary<int, SchemaDeclaration> seen,
        List<SchemaDiagnostic> diagnostics)
    {
        if (!declaration.Id.HasValue)
        {
            diagnostics.Add(new SchemaDiagnostic(
                SchemaDiagnosticCodes.IdMissing,
                SchemaSeverity.Error,
                declaration.DeclarationKind + " '" + declaration.Name + "' requires an id.",
                declaration.Span));
            return;
        }

        int id = declaration.Id.Value;
        if (id == 0)
        {
            diagnostics.Add(new SchemaDiagnostic(
                SchemaDiagnosticCodes.IdZero,
                SchemaSeverity.Error,
                "The " + description + " of '" + declaration.Name + "' must not be zero.",
                declaration.Span));
            return;
        }

        if (id < minimum || id > maximum)
        {
            diagnostics.Add(new SchemaDiagnostic(
                outOfRangeCode,
                SchemaSeverity.Error,
                "The " + description + " " + Format(id) + " of '" + declaration.Name
                    + "' must be between " + Format(minimum) + " and " + Format(maximum) + ".",
                declaration.Span));
            return;
        }

        if (seen.TryGetValue(id, out SchemaDeclaration? original))
        {
            diagnostics.Add(new SchemaDiagnostic(
                duplicateCode,
                SchemaSeverity.Error,
                "The " + description + " " + Format(id) + " of '" + declaration.Name
                    + "' is already used by '" + original.Name + "' at " + original.Span + ".",
                declaration.Span));
            return;
        }

        seen.Add(id, declaration);
    }

    private static void ValidateDeclaration(
        SchemaDeclaration declaration,
        Dictionary<string, EnumDeclaration> enums,
        Dictionary<string, StructDeclaration> structs,
        List<SchemaDiagnostic> diagnostics)
    {
        if (declaration is EnumDeclaration enumDeclaration)
        {
            ValidateEnum(enumDeclaration, diagnostics);
        }

        if (declaration is MessageDeclaration message && !IsKnownChannel(message.Channel))
        {
            diagnostics.Add(new SchemaDiagnostic(
                SchemaDiagnosticCodes.ChannelInvalid,
                SchemaSeverity.Error,
                "Message '" + message.Name + "' uses an unknown channel.",
                message.Span));
        }

        if (declaration is ComponentDeclaration component)
        {
            if ((component.Flags & ~FlagMask) != 0)
            {
                diagnostics.Add(new SchemaDiagnostic(
                    SchemaDiagnosticCodes.FlagInvalid,
                    SchemaSeverity.Error,
                    "Component '" + component.Name + "' uses an unknown flag.",
                    component.Span));
            }

            if ((component.Flags & ComponentFlags.ServerOnly) != 0
                && (component.Flags & ComponentFlags.Replicated) != 0)
            {
                diagnostics.Add(new SchemaDiagnostic(
                    SchemaDiagnosticCodes.FlagConflict,
                    SchemaSeverity.Error,
                    "Component '" + component.Name + "' combines 'server_only' with 'replicated'; "
                        + "'server_only' implies the component is not replicated.",
                    component.Span));
            }
        }

        ValidateFields(declaration, enums, structs, diagnostics);

        for (int i = 0; i < declaration.Fields.Count; i++)
        {
            var field = declaration.Fields[i];
            bool nestingReported = false;
            ValidateType(
                field.Type,
                enums,
                structs,
                field.Span,
                insideArray: false,
                insideOptional: false,
                arrayViaOptional: false,
                depth: 0,
                ref nestingReported,
                diagnostics);
        }
    }

    private static void ValidateEnum(EnumDeclaration declaration, List<SchemaDiagnostic> diagnostics)
    {
        var names = new Dictionary<string, EnumMember>(StringComparer.Ordinal);
        for (int i = 0; i < declaration.Members.Count; i++)
        {
            var member = declaration.Members[i];
            if (string.Equals(member.Name, "value__", StringComparison.Ordinal))
            {
                diagnostics.Add(new SchemaDiagnostic(
                    SchemaDiagnosticCodes.EnumMemberNameReserved,
                    SchemaSeverity.Error,
                    "Enum member 'value__' of '" + declaration.Name
                        + "' is reserved by the C# compiler (CS0076) and cannot be emitted.",
                    member.Span));
                continue;
            }

            if (names.TryGetValue(member.Name, out EnumMember? original))
            {
                diagnostics.Add(new SchemaDiagnostic(
                    SchemaDiagnosticCodes.DuplicateEnumMemberName,
                    SchemaSeverity.Error,
                    "Enum member '" + member.Name + "' of '" + declaration.Name
                        + "' is already declared at " + original.Span + ".",
                    member.Span));
            }
            else
            {
                names.Add(member.Name, member);
            }
        }
    }

    private static void ValidateFields(
        SchemaDeclaration declaration,
        Dictionary<string, EnumDeclaration> enums,
        Dictionary<string, StructDeclaration> structs,
        List<SchemaDiagnostic> diagnostics)
    {
        var ids = new Dictionary<int, FieldDeclaration>();
        var names = new Dictionary<string, FieldDeclaration>(StringComparer.Ordinal);

        for (int i = 0; i < declaration.Fields.Count; i++)
        {
            var field = declaration.Fields[i];

            if (field.DefaultValue != null)
            {
                ValidateDefaultValue(field, enums, structs, diagnostics);
            }

            if (field.Id == 0)
            {
                diagnostics.Add(new SchemaDiagnostic(
                    SchemaDiagnosticCodes.IdZero,
                    SchemaSeverity.Error,
                    "Field '" + field.Name + "' of '" + declaration.Name + "' must not use id 0.",
                    field.Span));
            }
            else if (field.Id < SchemaLimits.FieldIdMin || field.Id > SchemaLimits.FieldIdMax)
            {
                diagnostics.Add(new SchemaDiagnostic(
                    SchemaDiagnosticCodes.IdFieldOutOfRange,
                    SchemaSeverity.Error,
                    "Field '" + field.Name + "' of '" + declaration.Name + "' uses id " + Format(field.Id)
                        + "; field ids must be between " + Format(SchemaLimits.FieldIdMin) + " and "
                        + Format(SchemaLimits.FieldIdMax) + ".",
                    field.Span));
            }
            else if (ids.TryGetValue(field.Id, out FieldDeclaration? originalId))
            {
                diagnostics.Add(new SchemaDiagnostic(
                    SchemaDiagnosticCodes.DuplicateFieldId,
                    SchemaSeverity.Error,
                    "Field id " + Format(field.Id) + " of '" + declaration.Name + "' is already used by field '"
                        + originalId.Name + "' at " + originalId.Span + ".",
                    field.Span));
            }
            else
            {
                ids.Add(field.Id, field);
            }

            if (names.TryGetValue(field.Name, out FieldDeclaration? originalName))
            {
                diagnostics.Add(new SchemaDiagnostic(
                    SchemaDiagnosticCodes.DuplicateFieldName,
                    SchemaSeverity.Error,
                    "Field name '" + field.Name + "' of '" + declaration.Name + "' is already used at "
                        + originalName.Span + ".",
                    field.Span));
            }
            else
            {
                names.Add(field.Name, field);
            }
        }

        ValidateReservedRanges(declaration, diagnostics);
    }

    /// <summary>
    /// Validates a field default against the field type. Defaults are literal text:
    /// <c>true</c>/<c>false</c> for <c>bool</c>, a decimal literal in the primitive's
    /// range for integer primitives, and a declared member value for named enums.
    /// </summary>
    private static void ValidateDefaultValue(
        FieldDeclaration field,
        Dictionary<string, EnumDeclaration> enums,
        Dictionary<string, StructDeclaration> structs,
        List<SchemaDiagnostic> diagnostics)
    {
        string text = field.DefaultValue!;

        switch (field.Type.TypeKind)
        {
            case TypeReferenceKind.Primitive:
                var primitive = ((PrimitiveTypeReference)field.Type).Primitive;
                if (primitive == PrimitiveKind.Bool)
                {
                    if (!string.Equals(text, "true", StringComparison.Ordinal)
                        && !string.Equals(text, "false", StringComparison.Ordinal))
                    {
                        AddDefaultDiagnostic(field, text, "bool", "'true' or 'false'", diagnostics);
                    }

                    return;
                }

                if (!TryGetIntegerRange(primitive, out long minimum, out long maximum))
                {
                    // string, bytes, uuid, and hash32 are not representable by a
                    // numeric or boolean literal.
                    AddDefaultDiagnostic(
                        field,
                        text,
                        PrimitiveName(primitive),
                        "no default value",
                        diagnostics);
                    return;
                }

                if (!TryParseInteger(text, out long value) || value < minimum || value > maximum)
                {
                    AddDefaultDiagnostic(
                        field,
                        text,
                        PrimitiveName(primitive),
                        "an integer between " + Format(minimum) + " and " + Format(maximum),
                        diagnostics);
                }

                return;

            case TypeReferenceKind.Named:
                var named = (NamedTypeReference)field.Type;
                if (structs.ContainsKey(named.Name))
                {
                    AddDefaultDiagnostic(
                        field,
                        text,
                        named.Name,
                        "no default value; structs are embedded by value",
                        diagnostics);
                    return;
                }

                if (!enums.TryGetValue(named.Name, out EnumDeclaration? enumDeclaration))
                {
                    // The unresolved named type itself is reported separately.
                    return;
                }

                if (!TryParseInteger(text, out long enumValue) || !ContainsValue(enumDeclaration, enumValue))
                {
                    AddDefaultDiagnostic(
                        field,
                        text,
                        enumDeclaration.Name,
                        "a declared member value",
                        diagnostics);
                }

                return;

            default:
                // Other type kinds cannot be represented by a literal default; the
                // parser only admits numeric and boolean literals, so nothing to check.
                return;
        }
    }

    private static void AddDefaultDiagnostic(
        FieldDeclaration field,
        string text,
        string typeName,
        string expectation,
        List<SchemaDiagnostic> diagnostics)
    {
        diagnostics.Add(new SchemaDiagnostic(
            SchemaDiagnosticCodes.FieldInvalidDefault,
            SchemaSeverity.Error,
            "Default value '" + text + "' of field '" + field.Name + "' is not valid for type '"
                + typeName + "'; expected " + expectation + ".",
            field.Span));
    }

    private static bool TryParseInteger(string text, out long value)
    {
        return long.TryParse(
            text,
            NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out value);
    }

    private static bool ContainsValue(EnumDeclaration declaration, long value)
    {
        for (int i = 0; i < declaration.Members.Count; i++)
        {
            if (declaration.Members[i].Value == value)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryGetIntegerRange(PrimitiveKind kind, out long minimum, out long maximum)
    {
        switch (kind)
        {
            case PrimitiveKind.U8:
                minimum = 0;
                maximum = byte.MaxValue;
                return true;
            case PrimitiveKind.U16:
                minimum = 0;
                maximum = ushort.MaxValue;
                return true;
            case PrimitiveKind.U32:
                minimum = 0;
                maximum = uint.MaxValue;
                return true;
            case PrimitiveKind.U64:
                minimum = 0;
                maximum = long.MaxValue;
                return true;
            case PrimitiveKind.I8:
                minimum = sbyte.MinValue;
                maximum = sbyte.MaxValue;
                return true;
            case PrimitiveKind.I16:
                minimum = short.MinValue;
                maximum = short.MaxValue;
                return true;
            case PrimitiveKind.I32:
                minimum = int.MinValue;
                maximum = int.MaxValue;
                return true;
            case PrimitiveKind.I64:
                minimum = long.MinValue;
                maximum = long.MaxValue;
                return true;
            default:
                minimum = 0;
                maximum = 0;
                return false;
        }
    }

    private static string PrimitiveName(PrimitiveKind kind)
    {
        switch (kind)
        {
            case PrimitiveKind.U8:
                return "u8";
            case PrimitiveKind.U16:
                return "u16";
            case PrimitiveKind.U32:
                return "u32";
            case PrimitiveKind.U64:
                return "u64";
            case PrimitiveKind.I8:
                return "i8";
            case PrimitiveKind.I16:
                return "i16";
            case PrimitiveKind.I32:
                return "i32";
            case PrimitiveKind.I64:
                return "i64";
            case PrimitiveKind.Bool:
                return "bool";
            case PrimitiveKind.String:
                return "string";
            case PrimitiveKind.Bytes:
                return "bytes";
            case PrimitiveKind.Uuid:
                return "uuid";
            case PrimitiveKind.Hash32:
                return "hash32";
            default:
                return kind.ToString();
        }
    }

    private static void ValidateReservedRanges(SchemaDeclaration declaration, List<SchemaDiagnostic> diagnostics)
    {
        var ranges = declaration.ReservedRanges;
        for (int i = 0; i < ranges.Count; i++)
        {
            ReservedRange range = ranges[i];

            if (range.Start > range.End)
            {
                diagnostics.Add(new SchemaDiagnostic(
                    SchemaDiagnosticCodes.ReservedInvalidRange,
                    SchemaSeverity.Error,
                    "Reserved range " + range + " of '" + declaration.Name + "' starts after it ends.",
                    declaration.Span));
            }

            if (range.Start < SchemaLimits.FieldIdMin || range.End > SchemaLimits.FieldIdMax)
            {
                diagnostics.Add(new SchemaDiagnostic(
                    SchemaDiagnosticCodes.ReservedOutOfBounds,
                    SchemaSeverity.Error,
                    "Reserved range " + range + " of '" + declaration.Name + "' falls outside field ids "
                        + Format(SchemaLimits.FieldIdMin) + ".." + Format(SchemaLimits.FieldIdMax) + ".",
                    declaration.Span));
            }

            for (int j = 0; j < i; j++)
            {
                if (range.Overlaps(ranges[j]))
                {
                    diagnostics.Add(new SchemaDiagnostic(
                        SchemaDiagnosticCodes.ReservedOverlap,
                        SchemaSeverity.Error,
                        "Reserved range " + range + " of '" + declaration.Name + "' overlaps reserved range "
                            + ranges[j] + ".",
                        declaration.Span));
                    break;
                }
            }
        }

        for (int i = 0; i < declaration.Fields.Count; i++)
        {
            var field = declaration.Fields[i];
            for (int j = 0; j < ranges.Count; j++)
            {
                if (ranges[j].Contains(field.Id))
                {
                    diagnostics.Add(new SchemaDiagnostic(
                        SchemaDiagnosticCodes.ReservedFieldOverlap,
                        SchemaSeverity.Error,
                        "Field '" + field.Name + "' of '" + declaration.Name + "' uses id " + Format(field.Id)
                            + " which is covered by reserved range " + ranges[j] + ".",
                        field.Span));
                }
            }
        }
    }

    private static void ValidateType(
        TypeReference type,
        Dictionary<string, EnumDeclaration> enums,
        Dictionary<string, StructDeclaration> structs,
        SourceSpan span,
        bool insideArray,
        bool insideOptional,
        bool arrayViaOptional,
        int depth,
        ref bool nestingReported,
        List<SchemaDiagnostic> diagnostics)
    {
        if (depth > SchemaLimits.TypeNestingMax)
        {
            if (!nestingReported)
            {
                nestingReported = true;
                diagnostics.Add(new SchemaDiagnostic(
                    SchemaDiagnosticCodes.TypeNestingTooDeep,
                    SchemaSeverity.Error,
                    "Type nesting exceeds the maximum of " + Format(SchemaLimits.TypeNestingMax) + " levels.",
                    span));
            }

            return;
        }

        switch (type.TypeKind)
        {
            case TypeReferenceKind.Primitive:
            case TypeReferenceKind.AssetId:
            case TypeReferenceKind.ContentId:
                return;
            case TypeReferenceKind.Named:
                var named = (NamedTypeReference)type;
                if (!enums.ContainsKey(named.Name) && !structs.ContainsKey(named.Name))
                {
                    diagnostics.Add(new SchemaDiagnostic(
                        SchemaDiagnosticCodes.TypeUnknownNamedType,
                        SchemaSeverity.Error,
                        "Named type '" + named.Name + "' does not resolve to a declared enum or struct.",
                        span));
                }

                return;

            case TypeReferenceKind.Array:
                var array = (ArrayTypeReference)type;
                if (array.Length < SchemaLimits.ArrayLengthMin || array.Length > SchemaLimits.ArrayLengthMax)
                {
                    diagnostics.Add(new SchemaDiagnostic(
                        SchemaDiagnosticCodes.TypeArrayLengthOutOfRange,
                        SchemaSeverity.Error,
                        "Array length " + Format(array.Length) + " must be between "
                            + Format(SchemaLimits.ArrayLengthMin) + " and " + Format(SchemaLimits.ArrayLengthMax) + ".",
                        span));
                }

                if (!nestingReported)
                {
                    // Direct array-of-array and an array reached inside an array only
                    // through 'optional' are both rejected: neither has a fixed wire
                    // size. Report at most one nesting diagnostic per field chain.
                    if (!insideArray && array.Element.TypeKind == TypeReferenceKind.Array)
                    {
                        nestingReported = true;
                        diagnostics.Add(new SchemaDiagnostic(
                            SchemaDiagnosticCodes.TypeArrayOfArray,
                            SchemaSeverity.Error,
                            "Arrays cannot directly contain another array.",
                            span));
                    }
                    else if (arrayViaOptional)
                    {
                        nestingReported = true;
                        diagnostics.Add(new SchemaDiagnostic(
                            SchemaDiagnosticCodes.TypeArrayThroughOptional,
                            SchemaSeverity.Error,
                            "An array cannot be nested inside another array through 'optional'; "
                                + "an optional array element has no fixed wire size.",
                            span));
                    }
                }

                ValidateType(
                    array.Element,
                    enums,
                    structs,
                    span,
                    insideArray: true,
                    insideOptional: false,
                    arrayViaOptional: false,
                    depth: depth + 1,
                    ref nestingReported,
                    diagnostics);
                return;

            case TypeReferenceKind.Optional:
                var optional = (OptionalTypeReference)type;
                if (!insideOptional && optional.Element.TypeKind == TypeReferenceKind.Optional)
                {
                    diagnostics.Add(new SchemaDiagnostic(
                        SchemaDiagnosticCodes.TypeOptionalOfOptional,
                        SchemaSeverity.Error,
                        "'optional' cannot directly wrap another 'optional'.",
                        span));
                }

                ValidateType(
                    optional.Element,
                    enums,
                    structs,
                    span,
                    insideArray,
                    insideOptional: true,
                    arrayViaOptional: arrayViaOptional || insideArray,
                    depth: depth + 1,
                    ref nestingReported,
                    diagnostics);
                return;

            case TypeReferenceKind.FixedString:
                var fixedString = (FixedStringTypeReference)type;
                if (fixedString.Length < SchemaLimits.FixedStringLengthMin
                    || fixedString.Length > SchemaLimits.FixedStringLengthMax)
                {
                    diagnostics.Add(new SchemaDiagnostic(
                        SchemaDiagnosticCodes.TypeFixedStringLengthOutOfRange,
                        SchemaSeverity.Error,
                        "Fixed string length " + Format(fixedString.Length) + " must be between "
                            + Format(SchemaLimits.FixedStringLengthMin) + " and "
                            + Format(SchemaLimits.FixedStringLengthMax) + ".",
                        span));
                }

                return;

            default:
                return;
        }
    }

    private static void ValidateStructCycles(
        Dictionary<string, StructDeclaration> structs,
        List<SchemaDiagnostic> diagnostics)
    {
        if (structs.Count == 0)
        {
            return;
        }

        var names = new List<string>(structs.Keys);
        names.Sort(StringComparer.Ordinal);

        var reported = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < names.Count; i++)
        {
            string start = names[i];
            if (reported.Contains(start))
            {
                continue;
            }

            var path = new List<string>();
            var onPath = new HashSet<string>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            if (!TryFindStructCycle(start, start, structs, onPath, path, visited))
            {
                continue;
            }

            for (int p = 0; p < path.Count; p++)
            {
                reported.Add(path[p]);
            }

            diagnostics.Add(new SchemaDiagnostic(
                SchemaDiagnosticCodes.TypeRecursiveStruct,
                SchemaSeverity.Error,
                "Struct '" + start + "' references itself by value through "
                    + string.Join(" -> ", path) + "; a struct layout must be finite.",
                structs[start].Span));
        }
    }

    private static bool TryFindStructCycle(
        string start,
        string current,
        Dictionary<string, StructDeclaration> structs,
        HashSet<string> onPath,
        List<string> path,
        HashSet<string> visited)
    {
        onPath.Add(current);
        path.Add(current);

        var references = new List<string>();
        CollectReferencedStructs(structs[current], structs, references);
        references.Sort(StringComparer.Ordinal);

        for (int i = 0; i < references.Count; i++)
        {
            string next = references[i];
            if (string.Equals(next, start, StringComparison.Ordinal))
            {
                path.Add(start);
                return true;
            }

            if (onPath.Contains(next) || visited.Contains(next))
            {
                // A cycle that does not include the start struct is reported when
                // that cycle's own (ordinal-smallest) member is visited.
                continue;
            }

            if (TryFindStructCycle(start, next, structs, onPath, path, visited))
            {
                return true;
            }
        }

        path.RemoveAt(path.Count - 1);
        onPath.Remove(current);
        visited.Add(current);
        return false;
    }

    /// <summary>
    /// Collects the struct names a field type embeds by value. Arrays, optionals,
    /// and nested generics all embed their element inline, so all of them count.
    /// </summary>
    private static void CollectReferencedStructs(
        SchemaDeclaration declaration,
        Dictionary<string, StructDeclaration> structs,
        List<string> names)
    {
        for (int i = 0; i < declaration.Fields.Count; i++)
        {
            CollectReferencedStructs(declaration.Fields[i].Type, structs, names);
        }
    }

    private static void CollectReferencedStructs(
        TypeReference type,
        Dictionary<string, StructDeclaration> structs,
        List<string> names)
    {
        switch (type)
        {
            case NamedTypeReference named:
                if (structs.ContainsKey(named.Name) && !names.Contains(named.Name))
                {
                    names.Add(named.Name);
                }

                return;
            case ArrayTypeReference array:
                CollectReferencedStructs(array.Element, structs, names);
                return;
            case OptionalTypeReference optional:
                CollectReferencedStructs(optional.Element, structs, names);
                return;
            default:
                return;
        }
    }

    private const ComponentFlags FlagMask =
        ComponentFlags.Replicated | ComponentFlags.ServerOnly | ComponentFlags.Persistent;

    private static bool IsKnownChannel(ChannelKind channel)
    {
        return channel == ChannelKind.Control
            || channel == ChannelKind.Commands
            || channel == ChannelKind.Bulk
            || channel == ChannelKind.Snapshots;
    }

    private static string Format(long value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }
}
