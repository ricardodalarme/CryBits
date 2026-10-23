using CryBits.Protocol.Schema.Model;
using System;
using System.Collections.Generic;

namespace CryBits.Protocol.Schema.Validation;

/// <summary>
/// Semantic validation for parsed schema documents. Validation is deterministic
/// and never throws for a document produced by the parser.
/// </summary>
public static class SchemaValidator
{
    /// <summary>Validates a schema document.</summary>
    /// <param name="document">Document to validate.</param>
    /// <returns>The document together with every diagnostic found, in declaration order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    public static SchemaValidationResult Validate(SchemaDocument document)
    {
        if (document is null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        var diagnostics = new List<SchemaDiagnostic>();
        var enumNames = CollectEnumNames(document);

        ValidateDeclarationNames(document, diagnostics);
        ValidateIds(document, diagnostics);

        for (int i = 0; i < document.Declarations.Count; i++)
        {
            ValidateDeclaration(document.Declarations[i], enumNames, diagnostics);
        }

        return new SchemaValidationResult(document, diagnostics);
    }

    private static HashSet<string> CollectEnumNames(SchemaDocument document)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < document.Declarations.Count; i++)
        {
            if (document.Declarations[i] is EnumDeclaration enumDeclaration)
            {
                names.Add(enumDeclaration.Name);
            }
        }

        return names;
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
        HashSet<string> enumNames,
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

        if (declaration is ComponentDeclaration component && (component.Flags & ~FlagMask) != 0)
        {
            diagnostics.Add(new SchemaDiagnostic(
                SchemaDiagnosticCodes.FlagInvalid,
                SchemaSeverity.Error,
                "Component '" + component.Name + "' uses an unknown flag.",
                component.Span));
        }

        ValidateFields(declaration, diagnostics);

        for (int i = 0; i < declaration.Fields.Count; i++)
        {
            var field = declaration.Fields[i];
            ValidateType(field.Type, enumNames, field.Span, insideArray: false, insideOptional: false, diagnostics);
        }
    }

    private static void ValidateEnum(EnumDeclaration declaration, List<SchemaDiagnostic> diagnostics)
    {
        var names = new Dictionary<string, EnumMember>(StringComparer.Ordinal);
        for (int i = 0; i < declaration.Members.Count; i++)
        {
            var member = declaration.Members[i];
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

    private static void ValidateFields(SchemaDeclaration declaration, List<SchemaDiagnostic> diagnostics)
    {
        var ids = new Dictionary<int, FieldDeclaration>();
        var names = new Dictionary<string, FieldDeclaration>(StringComparer.Ordinal);

        for (int i = 0; i < declaration.Fields.Count; i++)
        {
            var field = declaration.Fields[i];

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
        HashSet<string> enumNames,
        SourceSpan span,
        bool insideArray,
        bool insideOptional,
        List<SchemaDiagnostic> diagnostics)
    {
        switch (type.TypeKind)
        {
            case TypeReferenceKind.Primitive:
            case TypeReferenceKind.AssetId:
            case TypeReferenceKind.ContentId:
                return;

            case TypeReferenceKind.Named:
                var named = (NamedTypeReference)type;
                if (!enumNames.Contains(named.Name))
                {
                    diagnostics.Add(new SchemaDiagnostic(
                        SchemaDiagnosticCodes.TypeUnknownNamedType,
                        SchemaSeverity.Error,
                        "Named type '" + named.Name + "' does not resolve to a declared enum.",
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

                if (!insideArray && array.Element.TypeKind == TypeReferenceKind.Array)
                {
                    diagnostics.Add(new SchemaDiagnostic(
                        SchemaDiagnosticCodes.TypeArrayOfArray,
                        SchemaSeverity.Error,
                        "Arrays cannot directly contain another array.",
                        span));
                }

                ValidateType(array.Element, enumNames, span, insideArray: true, insideOptional, diagnostics);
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

                ValidateType(optional.Element, enumNames, span, insideArray, insideOptional: true, diagnostics);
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

    private const ComponentFlags FlagMask =
        ComponentFlags.Replicated | ComponentFlags.ServerOnly | ComponentFlags.Persistent;

    private static bool IsKnownChannel(ChannelKind channel)
    {
        return channel == ChannelKind.Control
            || channel == ChannelKind.Commands
            || channel == ChannelKind.Bulk
            || channel == ChannelKind.Snapshots;
    }

    private static string Format(int value)
    {
        return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
