using System.ComponentModel.DataAnnotations;
using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>Builds the property-grid fields and list values of a generated definition form.</summary>
internal sealed class DefinitionFormFields
{
    private readonly Func<LocalizationSet> _localization;
    private readonly Func<DefinitionFieldSpec, object, object, List<WorkspaceEdit>, object> _stage;
    private readonly FormReferenceChoices _references;

    internal DefinitionFormFields(
        Func<LocalizationSet> localization,
        Func<DefinitionFieldSpec, object, object, List<WorkspaceEdit>, object> stage,
        FormReferenceChoices references
    )
    {
        _localization = localization;
        _stage = stage;
        _references = references;
    }

    internal PropertyGridField BuildField(DefinitionFieldSpec spec)
    {
        switch (spec.Kind)
        {
            case DefinitionFieldKind.LocalizationText:
                return new PropertyGridField
                {
                    Name = spec.Name,
                    DisplayName = spec.DisplayName,
                    Category = spec.Category,
                    Description = spec.Description,
                    ValueType = typeof(string),
                    Attributes = spec.Attributes,
                    Unit = spec.Unit,
                    Getter = current =>
                        GameText.Read(
                            _localization(),
                            (LocalizationKey)(spec.Getter(current) ?? LocalizationKey.Empty)
                        ),
                    Setter = (current, value) => ApplyLocalization(spec, current, value as string ?? string.Empty),
                };

            case DefinitionFieldKind.Text:
                return ScalarField(spec, typeof(string), (current, value) =>
                {
                    var text = value as string ?? string.Empty;
                    if (spec.IsRequired && text.Trim().Length == 0)
                    {
                        throw new ArgumentException(FormattableString.Invariant($"{spec.DisplayName} is required."));
                    }

                    return spec.Setter(current, text);
                }) with { ColorAlpha = spec.ColorAlpha };

            case DefinitionFieldKind.Integer:
            case DefinitionFieldKind.LongInteger:
                return ScalarField(spec, spec.ValueType, (current, value) =>
                {
                    var coerced = RecordAccess.Coerce(value, spec.ValueType)
                        ?? throw new ArgumentException(
                            FormattableString.Invariant($"Type a whole number for {spec.DisplayName}.")
                        );
                    ValidateRange(spec, coerced);
                    return spec.Setter(current, coerced);
                });

            case DefinitionFieldKind.Boolean:
                return ScalarField(spec, typeof(bool), (current, value) =>
                {
                    if (value is not bool flag)
                    {
                        throw new ArgumentException(
                            FormattableString.Invariant($"{spec.DisplayName} must be true or false.")
                        );
                    }

                    return spec.Setter(current, flag);
                });

            case DefinitionFieldKind.Enum:
                return ScalarField(spec, spec.ValueType, (current, value) =>
                {
                    if (value is null || !Enum.IsDefined(spec.ValueType, value))
                    {
                        throw new ArgumentException(
                            FormattableString.Invariant($"{spec.DisplayName} is not a valid choice.")
                        );
                    }

                    return spec.Setter(current, value);
                });

            case DefinitionFieldKind.Flags:
                return ScalarField(spec, spec.ValueType, (current, value) =>
                {
                    if (!IsValidFlagsValue(spec.ValueType, value))
                    {
                        throw new ArgumentException(
                            FormattableString.Invariant(
                                $"{spec.DisplayName} contains a value that is not one of its flags."
                            )
                        );
                    }

                    return spec.Setter(current, value);
                });

            case DefinitionFieldKind.Choice:
            {
                var choices = FormReferenceChoices.NullableEnumChoices(spec.ValueType).ToArray();
                return new PropertyGridField
                {
                    Name = spec.Name,
                    DisplayName = spec.DisplayName,
                    Category = spec.Category,
                    Description = spec.Description,
                    ValueType = typeof(ReferenceChoice),
                    Attributes = spec.Attributes,
                    Unit = spec.Unit,
                    Choices = choices,
                    CanClear = true,
                    Getter = current => FormReferenceChoices.ChoiceForEnum(spec.Getter(current)),
                    Setter = (current, value) => ApplyNullableEnum(spec, current, value as ReferenceChoice),
                };
            }

            case DefinitionFieldKind.Reference:
            {
                var choices = _references.Choices(spec);
                return new PropertyGridField
                {
                    Name = spec.Name,
                    DisplayName = spec.DisplayName,
                    Category = spec.Category,
                    Description = spec.Description,
                    ValueType = typeof(ReferenceChoice),
                    Attributes = spec.Attributes,
                    Unit = spec.Unit,
                    Choices = choices,
                    CanClear = spec.OptionalReference,
                    IsAsset = spec.ReferenceKind == DefinitionReferenceKind.Asset,
                    Getter = current => FormReferenceChoices.ChoiceForReference(spec, spec.Getter(current), choices),
                    Setter = (current, value) => ApplyReference(spec, current, value as ReferenceChoice),
                };
            }

            case DefinitionFieldKind.List:
            {
                var columns = spec.ListColumns.Select(GridColumn).ToArray();
                return new PropertyGridField
                {
                    Name = spec.Name,
                    DisplayName = spec.DisplayName,
                    Category = spec.Category,
                    Description = spec.Description,
                    ValueType = typeof(PropertyGridListValue),
                    Attributes = spec.Attributes,
                    Unit = spec.Unit,
                    ListColumns = columns,
                    Getter = current => ReadList(spec, current, columns),
                    Setter = (current, value) => ApplyList(spec, current, value as PropertyGridListValue),
                };
            }

            default:
                throw new NotSupportedException(
                    FormattableString.Invariant($"The field kind '{spec.Kind}' is not supported.")
                );
        }
    }

    private PropertyGridField ScalarField(
        DefinitionFieldSpec spec,
        Type valueType,
        Func<object, object?, object> apply
    ) =>
        new()
        {
            Name = spec.Name,
            DisplayName = spec.DisplayName,
            Category = spec.Category,
            Description = spec.Description,
            ValueType = valueType,
            Attributes = spec.Attributes,
            Unit = spec.Unit,
            Getter = current => spec.Getter(current),
            Setter = (current, value) => _stage(spec, current, apply(current, value), []),
        };

    private object ApplyLocalization(DefinitionFieldSpec spec, object current, string text)
    {
        var key = (LocalizationKey)(spec.Getter(current) ?? LocalizationKey.Empty);
        var trimmed = text.Trim();
        if (spec.IsRequired && trimmed.Length == 0)
        {
            throw new ArgumentException(FormattableString.Invariant($"{spec.DisplayName} is required."));
        }

        if (string.Equals(GameText.Read(_localization(), key), text, StringComparison.Ordinal))
        {
            return current;
        }

        var (nextKey, edit) = GameText.Write(
            _localization(),
            key,
            text,
            spec.LocalizationPrefix ?? "definition",
            spec.LocalizationSuffix ?? "text"
        );
        var next = spec.Setter(current, nextKey);
        List<WorkspaceEdit> edits = [];
        if (edit is not null)
        {
            edits.Add(edit);
        }

        return _stage(spec, current, next, edits);
    }

    private object ApplyReference(DefinitionFieldSpec spec, object current, ReferenceChoice? choice)
    {
        var selected = choice ?? ReferenceChoice.None;
        var nextValue = FormReferenceChoices.ReferenceToTarget(
            spec.ValueType,
            selected,
            spec.OptionalReference,
            spec.DisplayName
        );
        var next = spec.Setter(current, nextValue);
        return _stage(spec, current, next, []);
    }

    private object ApplyNullableEnum(DefinitionFieldSpec spec, object current, ReferenceChoice? choice)
    {
        var selected = choice ?? ReferenceChoice.None;
        var underlying = Nullable.GetUnderlyingType(spec.ValueType) ?? spec.ValueType;
        object? nextValue = null;
        if (!selected.IsNone)
        {
            nextValue = Enum.Parse(underlying, selected.Id!, ignoreCase: false);
        }

        var next = spec.Setter(current, nextValue);
        return _stage(spec, current, next, []);
    }

    private static void Carry(DefinitionFieldSpec spec, object record, PropertyGridListValue rows)
    {
        var written = RecordAccess.ReadList(spec.Getter(record));
        for (var column = 0; column < spec.ListColumns.Count; column++)
        {
            if (spec.ListColumns[column].Kind != DefinitionFieldKind.Carried)
            {
                continue;
            }

            for (var row = 0; row < rows.Rows.Count && row < written.Count; row++)
            {
                if (column < rows.Rows[row].Values.Length)
                {
                    rows.Rows[row].Values[column] = spec.ListColumns[column].Read(written[row]);
                }
            }
        }
    }

    private object ApplyList(DefinitionFieldSpec spec, object current, PropertyGridListValue? value)
    {
        var source = value ?? new PropertyGridListValue([]);
        var rowTypeActual = spec.ListRowType
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"The list field '{spec.Name}' has no row type.")
            );
        var existingRows = RecordAccess.ReadList(spec.Getter(current));
        var edits = new List<WorkspaceEdit>();
        var rows = new List<object>(source.Rows.Count);
        for (var rowIndex = 0; rowIndex < source.Rows.Count; rowIndex++)
        {
            var row =
                rowIndex < existingRows.Count ? existingRows[rowIndex] : RecordAccess.CreateDefaultRow(rowTypeActual);
            if (rowIndex >= existingRows.Count && row is LookDefinition newLook && newLook.Id.IsEmpty)
            {
                row = newLook with { Id = new ContentId<LookDefinition>(Guid.CreateVersion7()) };
            }

            var gridRow = source.Rows[rowIndex];
            for (var columnIndex = 0; columnIndex < spec.ListColumns.Count; columnIndex++)
            {
                var specColumn = spec.ListColumns[columnIndex];
                var editorValue = columnIndex < gridRow.Values.Length ? gridRow.Values[columnIndex] : null;
                var raw = FromEditorValue(
                    specColumn,
                    row,
                    editorValue,
                    edits,
                    FormattableString.Invariant($"{spec.DisplayName} row {rowIndex + 1}, {specColumn.DisplayName}")
                );
                ValidateColumn(specColumn, raw, rowIndex + 1, spec.DisplayName);
                row = specColumn.Write(row, raw);
            }

            rows.Add(row);
        }

        var next = spec.Setter(current, rows);
        var staged = _stage(spec, current, next, edits);
        Carry(spec, staged, source);
        return staged;
    }

    private static bool IsValidFlagsValue(Type type, object? value)
    {
        if (!FlagsCellEditFactory.IsFlags(type) || value is null || value.GetType() != type)
        {
            return false;
        }

        ulong known = 0;
        foreach (var flag in Enum.GetValues(type))
        {
            known |= FlagsFieldControl.ToBits(flag);
        }

        var bits = FlagsFieldControl.ToBits(value);
        return (bits & ~known) == 0;
    }

    private static void ValidateRange(DefinitionFieldSpec spec, object value)
    {
        if (value is not int and not long)
        {
            return;
        }

        var number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        foreach (var attribute in spec.Attributes.OfType<RangeAttribute>())
        {
            var minimum = Convert.ToDecimal(attribute.Minimum, CultureInfo.InvariantCulture);
            var maximum = Convert.ToDecimal(attribute.Maximum, CultureInfo.InvariantCulture);
            if (number < minimum || number > maximum)
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"{spec.DisplayName} must be between {minimum} and {maximum}.")
                );
            }
        }
    }

    private static void ValidateColumn(DefinitionListColumn column, object? value, int row, string listDisplay)
    {
        if (value is int or long && column.Kind is DefinitionFieldKind.Integer or DefinitionFieldKind.LongInteger)
        {
            var number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            if (column.Minimum is { } minimum && number < minimum)
            {
                throw new ArgumentException(
                    FormattableString.Invariant(
                        $"{listDisplay} row {row} {column.DisplayName} must be at least {minimum}."
                    )
                );
            }

            if (column.Maximum is { } maximum && number > maximum)
            {
                throw new ArgumentException(
                    FormattableString.Invariant(
                        $"{listDisplay} row {row} {column.DisplayName} must be at most {maximum}."
                    )
                );
            }
        }

        if (
            !column.Optional
            && column.Kind == DefinitionFieldKind.Reference
            && FormReferenceChoices.IsEmptyIdentity(value)
        )
        {
            throw new ArgumentException(
                FormattableString.Invariant($"{listDisplay} row {row} needs a {column.DisplayName}.")
            );
        }
    }

    private PropertyGridListValue ReadList(DefinitionFieldSpec spec, object current, PropertyGridListColumn[] columns)
    {
        var rows = RecordAccess.ReadList(spec.Getter(current));
        var result = new List<PropertyGridListRow>(rows.Count);
        foreach (var row in rows)
        {
            var values = new object?[columns.Length];
            for (var index = 0; index < columns.Length; index++)
            {
                var column = spec.ListColumns[index];
                values[index] = ToEditorValue(column, column.Read(row));
            }

            result.Add(new PropertyGridListRow(values));
        }

        return new PropertyGridListValue(result);
    }

    /// <summary>Describes a list column for a view that hosts one outside a generated form.</summary>
    internal PropertyGridListColumn GridColumn(DefinitionListColumn column) => GridColumn(column, []);

    private PropertyGridListColumn GridColumn(
        DefinitionListColumn column,
        Dictionary<IReadOnlyList<DefinitionListColumn>, PropertyGridListColumn[]> converted
    ) =>
        (column.Kind == DefinitionFieldKind.List ? GridListColumn(column, converted) : BuildListColumn(column)) with
        {
            VisibleFor = column.VisibleFor,
        };

    /// <summary>The grid value of a column's model value.</summary>
    internal object? GridValue(DefinitionListColumn column, object row) => ToEditorValue(column, column.Read(row));

    /// <summary>The model value of a column's grid value.</summary>
    internal object? ModelValue(DefinitionListColumn column, object row, object? value) =>
        FromEditorValue(column, row, value, []);

    private PropertyGridListColumn BuildListColumn(DefinitionListColumn column)
    {
        switch (column.Kind)
        {
            case DefinitionFieldKind.Reference:
            {
                var choices = _references.ColumnChoices(column);
                var defaultValue = column.Optional
                    ? ReferenceChoice.None
                    : choices.FirstOrDefault(static choice => !choice.IsNone) ?? ReferenceChoice.None;
                return new PropertyGridListColumn
                {
                    Name = column.Name,
                    DisplayName = column.DisplayName,
                    ValueType = typeof(ReferenceChoice),
                    Choices = choices,
                    CanClear = column.Optional,
                    IsAsset = column.ReferenceKind == DefinitionReferenceKind.Asset,
                    DefaultValue = defaultValue,
                };
            }

            case DefinitionFieldKind.Choice:
            {
                var choices = FormReferenceChoices.NullableEnumChoices(column.ValueType).ToArray();
                return new PropertyGridListColumn
                {
                    Name = column.Name,
                    DisplayName = column.DisplayName,
                    ValueType = typeof(ReferenceChoice),
                    Choices = choices,
                    CanClear = true,
                    DefaultValue = ReferenceChoice.None,
                };
            }

            case DefinitionFieldKind.Enum:
            {
                var options = column.Options ?? Enum.GetValues(column.ValueType).Cast<object>().ToArray();
                return new PropertyGridListColumn
                {
                    Name = column.Name,
                    DisplayName = column.DisplayName,
                    ValueType = column.ValueType,
                    Options = options,
                    DefaultValue = column.DefaultValue ?? options.FirstOrDefault(),
                };
            }

            case DefinitionFieldKind.Boolean:
                return new PropertyGridListColumn
                {
                    Name = column.Name,
                    DisplayName = column.DisplayName,
                    ValueType = typeof(bool),
                    DefaultValue = false,
                };

            case DefinitionFieldKind.Carried:
                return new PropertyGridListColumn
                {
                    Name = column.Name,
                    DisplayName = column.DisplayName,
                    ValueType = column.ValueType,
                };

            case DefinitionFieldKind.LongInteger:
                return new PropertyGridListColumn
                {
                    Name = column.Name,
                    DisplayName = column.DisplayName,
                    ValueType = typeof(long),
                    Unit = column.Unit,
                    Minimum = column.Minimum,
                    Maximum = column.Maximum,
                    DefaultValue = column.DefaultValue is null
                        ? column.Minimum ?? 0
                        : Convert.ToInt64(column.DefaultValue, CultureInfo.InvariantCulture),
                };

            case DefinitionFieldKind.Integer:
                return new PropertyGridListColumn
                {
                    Name = column.Name,
                    DisplayName = column.DisplayName,
                    ValueType = typeof(int),
                    Unit = column.Unit,
                    Minimum = column.Minimum,
                    Maximum = column.Maximum,
                    DefaultValue = column.DefaultValue is null
                        ? column.Minimum ?? 0
                        : Convert.ToInt32(column.DefaultValue, CultureInfo.InvariantCulture),
                };

            default:
                return new PropertyGridListColumn
                {
                    Name = column.Name,
                    DisplayName = column.DisplayName,
                    ValueType = typeof(string),
                    ColorAlpha = column.ColorAlpha,
                    DefaultValue = column.DefaultValue as string ?? string.Empty,
                };
        }
    }

    // A condition group lists its own columns, so each list of columns is converted once and then shared.
    private PropertyGridListColumn GridListColumn(
        DefinitionListColumn column,
        Dictionary<IReadOnlyList<DefinitionListColumn>, PropertyGridListColumn[]> converted
    )
    {
        if (!converted.TryGetValue(column.NestedColumns, out var nested))
        {
            nested = new PropertyGridListColumn[column.NestedColumns.Count];
            converted.Add(column.NestedColumns, nested);
            for (var index = 0; index < nested.Length; index++)
            {
                var child = column.NestedColumns[index];
                nested[index] = GridColumn(child, converted);
            }
        }

        return new PropertyGridListColumn
        {
            Name = column.Name,
            DisplayName = column.DisplayName,
            ValueType = typeof(PropertyGridListValue),
            NestedColumns = nested,
            IsGroup = column.IsGroup,
            DefaultValue = new PropertyGridListValue([]),
        };
    }

    private object? ToEditorValue(DefinitionListColumn column, object? raw)
    {
        switch (column.Kind)
        {
            case DefinitionFieldKind.Reference:
            {
                var choices = _references.ColumnChoices(column);
                return raw is null
                    ? ReferenceChoice.None
                    : FormReferenceChoices.ReferenceChoiceForIdentity(raw, choices, column.DisplayName);
            }

            case DefinitionFieldKind.Choice:
            {
                if (raw is null)
                {
                    return ReferenceChoice.None;
                }

                var id = raw.ToString();
                return FormReferenceChoices.IdChoice(id!);
            }

            case DefinitionFieldKind.LocalizationText:
                return GameText.Read(_localization(), (LocalizationKey)(raw ?? LocalizationKey.Empty));

            case DefinitionFieldKind.List when column.NestedColumns.Count > 0:
                return ReadNestedList(column, raw);

            default:
                return raw;
        }
    }

    private PropertyGridListValue ReadNestedList(DefinitionListColumn column, object? raw)
    {
        var rows = RecordAccess.ReadList(raw);
        var result = new List<PropertyGridListRow>(rows.Count);
        foreach (var row in rows)
        {
            var values = new object?[column.NestedColumns.Count];
            for (var index = 0; index < column.NestedColumns.Count; index++)
            {
                var nested = column.NestedColumns[index];
                values[index] = ToEditorValue(nested, nested.Read(row));
            }

            result.Add(new PropertyGridListRow(values));
        }

        return new PropertyGridListValue(result);
    }

    private object? FromEditorValue(
        DefinitionListColumn column,
        object row,
        object? editorValue,
        List<WorkspaceEdit> edits,
        string? path = null
    )
    {
        switch (column.Kind)
        {
            case DefinitionFieldKind.Reference:
                return FormReferenceChoices.ReferenceToTarget(
                    column.ValueType,
                    editorValue as ReferenceChoice ?? ReferenceChoice.None,
                    column.Optional,
                    column.DisplayName
                );
            case DefinitionFieldKind.Choice:
            {
                var choice = editorValue as ReferenceChoice ?? ReferenceChoice.None;
                if (choice.IsNone)
                {
                    return null;
                }

                var underlying = Nullable.GetUnderlyingType(column.ValueType) ?? column.ValueType;
                return Enum.Parse(underlying, choice.Id!, ignoreCase: false);
            }

            case DefinitionFieldKind.LocalizationText:
            {
                var currentKey = (LocalizationKey)(column.Read(row) ?? LocalizationKey.Empty);
                var text = editorValue as string ?? string.Empty;
                var (nextKey, edit) = GameText.Write(
                    _localization(),
                    currentKey,
                    text,
                    "list",
                    column.Name.ToLowerInvariant()
                );
                if (edit is not null)
                {
                    edits.Add(edit);
                }

                return nextKey;
            }

            case DefinitionFieldKind.List when column.NestedColumns.Count > 0:
                return ApplyNestedList(
                    column,
                    row,
                    editorValue as PropertyGridListValue,
                    edits,
                    path ?? column.DisplayName
                );

            default:
                return RecordAccess.Coerce(editorValue, column.ValueType);
        }
    }

    private object ApplyNestedList(
        DefinitionListColumn column,
        object row,
        PropertyGridListValue? value,
        List<WorkspaceEdit> edits,
        string within
    )
    {
        var elementType = column.ListRowType
            ?? (column.ValueType.IsGenericType ? column.ValueType.GetGenericArguments()[0] : null)
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"The nested list column '{column.Name}' has no row type.")
            );
        var existingRows = RecordAccess.ReadList(column.Read(row));
        var source = value ?? new PropertyGridListValue([]);
        var rows = new List<object>(source.Rows.Count);
        for (var rowIndex = 0; rowIndex < source.Rows.Count; rowIndex++)
        {
            var nestedRow =
                rowIndex < existingRows.Count ? existingRows[rowIndex] : RecordAccess.CreateDefaultRow(elementType);
            var gridRow = source.Rows[rowIndex];
            for (var columnIndex = 0; columnIndex < column.NestedColumns.Count; columnIndex++)
            {
                var specColumn = column.NestedColumns[columnIndex];
                var editorValue = columnIndex < gridRow.Values.Length ? gridRow.Values[columnIndex] : null;
                var raw = FromEditorValue(
                    specColumn,
                    nestedRow,
                    editorValue,
                    edits,
                    FormattableString.Invariant($"{within} row {rowIndex + 1}, {specColumn.DisplayName}")
                );
                ValidateColumn(specColumn, raw, rowIndex + 1, within);
                nestedRow = specColumn.Write(nestedRow, raw);
            }

            rows.Add(nestedRow);
        }

        return RecordAccess.CreateImmutableArray(elementType, rows);
    }
}
