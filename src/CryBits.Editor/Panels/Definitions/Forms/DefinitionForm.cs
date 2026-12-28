using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Panels.Text;
using CryBits.Editor.ViewModels;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>
/// One definition edited through a generated, descriptor-driven property-grid form.
/// </summary>
/// <remarks>
/// The form never changes a record in place and never edits a catalog directly. Reading a field returns
/// the current immutable value; writing validates the value, creates a workspace edit (plus a
/// localization edit when translated text changed) and updates the adapter only after the workspace
/// accepts the edit. Undo, redo, reverting and saving therefore use the same path as every other editor
/// change.
/// </remarks>
public sealed class DefinitionForm : ViewModelBase
{
    private readonly DefinitionFormRegistry _registry;
    private readonly Func<AssetId, string?>? _assetName;
    private readonly Func<AssetId, string?>? _assetThumbnail;
    private IProjectSession? _session;
    private ContentSnapshot? _draft;
    private LocalizationSet _localization = LocalizationSet.Empty;
    private bool _existsInDraft;

    /// <summary>Creates a form for one definition type.</summary>
    public DefinitionForm(
        Type definitionType,
        DefinitionFormRegistry? registry = null,
        IProjectSession? session = null,
        Func<AssetId, string?>? assetName = null,
        Func<AssetId, string?>? assetThumbnail = null
    )
    {
        ArgumentNullException.ThrowIfNull(definitionType);
        DefinitionType = definitionType;
        _registry = registry ?? DefinitionFormRegistry.Default;
        Schema = _registry.SchemaFor(definitionType);
        _assetName = assetName;
        _assetThumbnail = assetThumbnail;
        AttachSession(session);
    }

    /// <summary>Raised after the form staged a workspace edit.</summary>
    public event EventHandler? EditStaged;

    /// <summary>Attaches or detaches the workspace session the form stages edits into.</summary>
    public void AttachSession(IProjectSession? session)
    {
        if (ReferenceEquals(_session, session))
        {
            UpdateDraftFromSession();
            return;
        }

        DetachSession();
        _session = session;
        if (_session is not null)
        {
            _session.StateChanged += OnSessionStateChanged;
            UpdateDraftFromSession();
        }
    }

    /// <summary>Detaches the current session.</summary>
    public void DetachSession()
    {
        _session?.StateChanged -= OnSessionStateChanged;
        _session = null;

        _draft = null;
        _localization = LocalizationSet.Empty;
    }

    /// <summary>The definition type the form edits.</summary>
    public Type DefinitionType { get; }

    /// <summary>The schema the form was generated from.</summary>
    public DefinitionFormSchema Schema { get; }

    /// <summary>The identity of the edited definition.</summary>
    public Guid Id { get; private set; } = Guid.Empty;

    /// <summary>Whether the definition does not exist in the draft yet.</summary>
    public bool IsNew { get; private set; } = true;

    /// <summary>Whether a definition record is loaded.</summary>
    public bool HasDefinition => Record is not null;

    /// <summary>The current immutable record, or <see langword="null"/> when no form is loaded.</summary>
    public object? Record { get; private set; }

    /// <summary>The property-grid adapter over the current record.</summary>
    public ImmutableRecordAdapter? Adapter { get; private set; }

    /// <summary>The form-completeness issues of the current record.</summary>
    public ImmutableArray<DefinitionFormIssue> Issues { get; private set; } = [];

    /// <summary>Whether this is a new definition the author has not touched yet.</summary>
    public bool IsPristine { get; private set; }

    /// <summary>Whether the form is currently staging its own edit.</summary>
    public bool IsApplying { get; private set; }

    /// <summary>The fields of the generated form.</summary>
    public IReadOnlyList<PropertyGridField> Fields { get; private set; } = [];

    /// <summary>Loads an existing definition into the form.</summary>
    public void LoadExisting(object definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!DefinitionType.IsInstanceOfType(definition))
        {
            throw new ArgumentException(
                FormattableString.Invariant(
                    $"The form edits '{DefinitionType.Name}', not '{definition.GetType().Name}'."
                ),
                nameof(definition)
            );
        }

        Record = definition;
        Id = ReadId(definition);
        IsNew = false;
        _existsInDraft = true;
        IsPristine = false;
        RebuildAdapter();
        RefreshIssues();
    }

    /// <summary>Starts a new definition with a fresh identity.</summary>
    public void StartNew(Guid? id = null)
    {
        Id = id ?? Guid.CreateVersion7();
        Record = RecordAccess.CreateDefaultDefinition(DefinitionType, Id);
        IsNew = true;
        _existsInDraft = false;
        IsPristine = true;
        RebuildAdapter();
        RefreshIssues();
    }

    /// <summary>Updates the form from the current draft after undo, redo, or an external edit.</summary>
    public void Sync(ContentSnapshot? draft, object? draftValue, bool sameId)
    {
        _draft = draft;
        _localization = draft?.Localization ?? LocalizationSet.Empty;

        if (IsApplying)
        {
            return;
        }

        if (draftValue is not null)
        {
            Record = draftValue;
            Id = ReadId(draftValue);
            IsNew = false;
            _existsInDraft = true;
            IsPristine = false;
            RebuildAdapter();
            RefreshIssues();
            return;
        }

        if (!sameId && _existsInDraft)
        {
            // The selected document disappeared; the module decides what to select next.
            Record = null;
            _existsInDraft = false;
            IsNew = true;
            RebuildAdapter();
            RefreshIssues();
        }
    }

    /// <summary>Clears the form.</summary>
    public void Clear()
    {
        Record = null;
        Id = Guid.Empty;
        IsNew = true;
        _existsInDraft = false;
        IsPristine = false;
        RebuildAdapter();
        RefreshIssues();
    }

    /// <summary>Reads the current editor value of a field.</summary>
    public object? GetValue(string fieldName)
    {
        var field = RequireField(fieldName);
        return field.Getter(Record ?? throw new InvalidOperationException("No definition is loaded."));
    }

    /// <summary>Writes a field through its property-grid descriptor.</summary>
    public void SetValue(string fieldName, object? value)
    {
        IsPristine = false;
        var adapter = Adapter ?? throw new InvalidOperationException("No definition is loaded.");
        var descriptor = adapter.GetProperties()[fieldName]
            ?? throw new KeyNotFoundException(FormattableString.Invariant($"The form has no field '{fieldName}'."));
        descriptor.SetValue(adapter, value);
    }

    /// <summary>Selects a reference by identity, matching the reference picker choice.</summary>
    public void SelectReference(string fieldName, Guid? id)
    {
        var field = RequireField(fieldName);
        var choices = field.Choices ?? [];
        var key = id?.ToString("D");
        var choice = key is null
            ? ReferenceChoice.None
            : choices.FirstOrDefault(candidate => string.Equals(candidate.Id, key, StringComparison.OrdinalIgnoreCase))
                ?? new ReferenceChoice(key, key);
        SetValue(fieldName, choice);
    }

    /// <summary>Returns the field description with the supplied name.</summary>
    public PropertyGridField Field(string fieldName) => RequireField(fieldName);

    /// <summary>Returns the choices offered by a reference field.</summary>
    public IReadOnlyList<ReferenceChoice> ChoicesOf(string fieldName) => RequireField(fieldName).Choices ?? [];

    /// <summary>Stages a remove edit for the selected definition.</summary>
    public WorkspaceEdit? CreateRemoveEdit()
    {
        if (Record is null || Id == Guid.Empty)
        {
            return null;
        }

        return DefinitionEdit.Remove(ContentType.Of(DefinitionType), Id);
    }

    private void OnSessionStateChanged(object? sender, EventArgs e)
    {
        // The module's reload path calls Sync; keep the draft cache fresh even during our own apply.
        if (IsApplying)
        {
            UpdateDraftFromSession();
        }
    }

    private void UpdateDraftFromSession()
    {
        if (_session is not null && _session.TryGetDraftSnapshot(out var snapshot))
        {
            _draft = snapshot;
            _localization = snapshot.Localization;
        }
    }

    private PropertyGridField RequireField(string name) =>
        Fields.FirstOrDefault(field => string.Equals(field.Name, name, StringComparison.Ordinal))
        ?? throw new KeyNotFoundException(FormattableString.Invariant($"The form has no field '{name}'."));

    private void RebuildAdapter()
    {
        if (Record is null)
        {
            Fields = [];
            Adapter = null;
            OnPropertyChanged(nameof(Fields));
            OnPropertyChanged(nameof(Adapter));
            OnPropertyChanged(nameof(HasDefinition));
            return;
        }

        var fields = new List<PropertyGridField>(Schema.Fields.Count);
        foreach (var spec in Schema.Fields)
        {
            fields.Add(BuildField(spec));
        }

        Fields = fields;
        Adapter = new ImmutableRecordAdapter(Record, fields);
        OnPropertyChanged(nameof(Fields));
        OnPropertyChanged(nameof(Adapter));
        OnPropertyChanged(nameof(HasDefinition));
    }

    private PropertyGridField BuildField(DefinitionFieldSpec spec)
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
                    Getter = current =>
                        GameText.Read(_localization, (LocalizationKey)(spec.Getter(current) ?? LocalizationKey.Empty)),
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
                });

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
                var choices = NullableEnumChoices(spec.ValueType).ToArray();
                return new PropertyGridField
                {
                    Name = spec.Name,
                    DisplayName = spec.DisplayName,
                    Category = spec.Category,
                    Description = spec.Description,
                    ValueType = typeof(ReferenceChoice),
                    Attributes = spec.Attributes,
                    Choices = choices,
                    CanClear = true,
                    Getter = current => ChoiceForEnum(spec.Getter(current)),
                    Setter = (current, value) => ApplyNullableEnum(spec, current, value as ReferenceChoice),
                };
            }

            case DefinitionFieldKind.Reference:
            {
                var choices = BuildReferenceChoices(spec).ToArray();
                return new PropertyGridField
                {
                    Name = spec.Name,
                    DisplayName = spec.DisplayName,
                    Category = spec.Category,
                    Description = spec.Description,
                    ValueType = typeof(ReferenceChoice),
                    Attributes = spec.Attributes,
                    Choices = choices,
                    CanClear = spec.OptionalReference,
                    Getter = current => ChoiceForReference(spec, spec.Getter(current), choices),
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
            Getter = current => spec.Getter(current),
            Setter = (current, value) => Stage(spec, current, apply(current, value), []),
        };

    private object ApplyLocalization(DefinitionFieldSpec spec, object current, string text)
    {
        var key = (LocalizationKey)(spec.Getter(current) ?? LocalizationKey.Empty);
        var trimmed = text.Trim();
        if (spec.IsRequired && trimmed.Length == 0)
        {
            throw new ArgumentException(FormattableString.Invariant($"{spec.DisplayName} is required."));
        }

        if (string.Equals(GameText.Read(_localization, key), text, StringComparison.Ordinal))
        {
            return current;
        }

        var (nextKey, edit) = GameText.Write(
            _localization,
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

        return Stage(spec, current, next, edits);
    }

    private object ApplyReference(DefinitionFieldSpec spec, object current, ReferenceChoice? choice)
    {
        var selected = choice ?? ReferenceChoice.None;
        var nextValue = ReferenceToTarget(spec.ValueType, selected, spec.OptionalReference, spec.DisplayName);
        var next = spec.Setter(current, nextValue);
        return Stage(spec, current, next, []);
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
        return Stage(spec, current, next, []);
    }

    // The list control keeps the rows it handed over and builds its next change from them, so what a row
    // carries unseen, such as the authored value with its text keys, has to be what was just written.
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
                var raw = FromEditorValue(specColumn, row, editorValue, edits);
                ValidateColumn(specColumn, raw, rowIndex + 1, spec.DisplayName);
                row = specColumn.Write(row, raw);
            }

            rows.Add(row);
        }

        var next = spec.Setter(current, rows);
        var staged = Stage(spec, current, next, edits);
        Carry(spec, staged, source);
        return staged;
    }

    private object Stage(DefinitionFieldSpec spec, object current, object next, List<WorkspaceEdit> extra)
    {
        if (ReferenceEquals(current, next) || (extra.Count == 0 && ContentEquality.AreEqual(current, next)))
        {
            return current;
        }

        if (_session is null)
        {
            Record = next;
            _existsInDraft = true;
            IsNew = false;
            RefreshIssues();
            return next;
        }

        var definitionEdit = IsNew || !_existsInDraft ? DefinitionEdit.Add(next) : DefinitionEdit.Update(Id, next);
        var all = new List<WorkspaceEdit>(extra.Count + 1);
        all.AddRange(extra);
        all.Add(definitionEdit);

        IsApplying = true;
        var applied = false;
        try
        {
            _session.ApplyAll(all);
            Record = next;
            _existsInDraft = true;
            IsNew = false;
            UpdateDraftFromSession();
            OnPropertyChanged(nameof(IsNew));
            applied = true;
        }
        catch (ArgumentException exception)
        {
            throw new ArgumentException(exception.Message, spec.Name, exception);
        }
        finally
        {
            IsApplying = false;
        }

        if (applied)
        {
            RefreshIssues();
            EditStaged?.Invoke(this, EventArgs.Empty);
        }

        return next;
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

        if (!column.Optional && column.Kind == DefinitionFieldKind.Reference && IsEmptyIdentity(value))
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
    internal PropertyGridListColumn GridColumn(DefinitionListColumn column) =>
        BuildListColumn(column) with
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
                var choices = BuildReferenceChoices(
                        new DefinitionFieldSpec
                        {
                            Name = column.Name,
                            DisplayName = column.DisplayName,
                            ValueType = column.ValueType,
                            Kind = DefinitionFieldKind.Reference,
                            Getter = static _ => null,
                            Setter = static (record, _) => record,
                            ReferenceKind = column.ReferenceKind,
                            ReferenceType = column.ReferenceType,
                            AssetKind = column.AssetKind,
                            OptionalReference = column.Optional,
                        }
                    )
                    .ToArray();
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
                    DefaultValue = defaultValue,
                };
            }

            case DefinitionFieldKind.Choice:
            {
                var choices = NullableEnumChoices(column.ValueType).ToArray();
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
                var options = Enum.GetValues(column.ValueType).Cast<object>().ToArray();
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

            case DefinitionFieldKind.List:
            {
                var nested = column.NestedColumns.Select(GridColumn).ToArray();
                return new PropertyGridListColumn
                {
                    Name = column.Name,
                    DisplayName = column.DisplayName,
                    ValueType = typeof(PropertyGridListValue),
                    NestedColumns = nested,
                    DefaultValue = new PropertyGridListValue([]),
                };
            }

            case DefinitionFieldKind.LongInteger:
                return new PropertyGridListColumn
                {
                    Name = column.Name,
                    DisplayName = column.DisplayName,
                    ValueType = typeof(long),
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
                    DefaultValue = column.DefaultValue as string ?? string.Empty,
                };
        }
    }

    private object? ToEditorValue(DefinitionListColumn column, object? raw)
    {
        switch (column.Kind)
        {
            case DefinitionFieldKind.Reference:
            {
                var choices = BuildReferenceChoiceList(column);
                return raw is null
                    ? ReferenceChoice.None
                    : ReferenceChoiceForIdentity(raw, choices, column.DisplayName);
            }

            case DefinitionFieldKind.Choice:
            {
                if (raw is null)
                {
                    return ReferenceChoice.None;
                }

                var id = raw.ToString();
                return IdChoice(id!);
            }

            case DefinitionFieldKind.LocalizationText:
                return GameText.Read(_localization, (LocalizationKey)(raw ?? LocalizationKey.Empty));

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
        List<WorkspaceEdit> edits
    )
    {
        switch (column.Kind)
        {
            case DefinitionFieldKind.Reference:
                return ReferenceToTarget(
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
                    _localization,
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
                return ApplyNestedList(column, row, editorValue as PropertyGridListValue, edits);

            default:
                return RecordAccess.Coerce(editorValue, column.ValueType);
        }
    }

    private object ApplyNestedList(
        DefinitionListColumn column,
        object row,
        PropertyGridListValue? value,
        List<WorkspaceEdit> edits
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
                var raw = FromEditorValue(specColumn, nestedRow, editorValue, edits);
                ValidateColumn(specColumn, raw, rowIndex + 1, column.DisplayName);
                nestedRow = specColumn.Write(nestedRow, raw);
            }

            rows.Add(nestedRow);
        }

        return RecordAccess.CreateImmutableArray(elementType, rows);
    }

    private ReferenceChoice[] BuildReferenceChoiceList(DefinitionListColumn column) =>
        [
            .. BuildReferenceChoices(
                new DefinitionFieldSpec
                {
                    Name = column.Name,
                    DisplayName = column.DisplayName,
                    ValueType = column.ValueType,
                    Kind = DefinitionFieldKind.Reference,
                    Getter = static _ => null,
                    Setter = static (record, _) => record,
                    ReferenceKind = column.ReferenceKind,
                    ReferenceType = column.ReferenceType,
                    AssetKind = column.AssetKind,
                    OptionalReference = column.Optional,
                }
            ),
        ];

    private IEnumerable<ReferenceChoice> BuildReferenceChoices(DefinitionFieldSpec spec)
    {
        if (spec.OptionalReference)
        {
            yield return ReferenceChoice.None;
        }

        foreach (var choice in ReferenceChoices(spec))
        {
            yield return choice;
        }
    }

    private IEnumerable<ReferenceChoice> ReferenceChoices(DefinitionFieldSpec spec)
    {
        if (_draft is null)
        {
            yield break;
        }

        switch (spec.ReferenceKind)
        {
            case DefinitionReferenceKind.Asset:
                foreach (var asset in _draft.Assets.Items)
                {
                    if (asset.Id.IsEmpty || (spec.AssetKind is { } only && asset.Kind != only))
                    {
                        continue;
                    }

                    var label = _assetName?.Invoke(asset.Id)
                        ?? FormattableString.Invariant($"{asset.Kind} · {asset.Id.Value:D}");
                    var thumbnail = _assetThumbnail?.Invoke(asset.Id);
                    yield return new ReferenceChoice(asset.Id.Value.ToString("D"), label, thumbnail);
                }

                break;

            case DefinitionReferenceKind.Map:
                foreach (var map in _draft.Maps.Items)
                {
                    if (map.Definition.Id.IsEmpty)
                    {
                        continue;
                    }

                    yield return new ReferenceChoice(
                        map.Definition.Id.Value.ToString("D"),
                        DefinitionLabel.For(map.Definition.Id.Value, map.Definition.Name, _draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Class:
                foreach (var definition in _draft.Definitions.Classes.Items)
                {
                    yield return new ReferenceChoice(
                        definition.Id.Value.ToString("D"),
                        DefinitionLabel.For(definition.Id.Value, definition.Name, _draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Item:
                foreach (var definition in _draft.Definitions.Items.Items)
                {
                    yield return new ReferenceChoice(
                        definition.Id.Value.ToString("D"),
                        DefinitionLabel.For(definition.Id.Value, definition.Name, _draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Npc:
                foreach (var definition in _draft.Definitions.Npcs.Items)
                {
                    yield return new ReferenceChoice(
                        definition.Id.Value.ToString("D"),
                        DefinitionLabel.For(definition.Id.Value, definition.Name, _draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Shop:
                foreach (var definition in _draft.Definitions.Shops.Items)
                {
                    yield return new ReferenceChoice(
                        definition.Id.Value.ToString("D"),
                        DefinitionLabel.For(definition.Id.Value, definition.Name, _draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Tileset:
                foreach (var definition in _draft.Definitions.Tilesets.Items)
                {
                    yield return new ReferenceChoice(
                        definition.Id.Value.ToString("D"),
                        DefinitionLabel.For(definition.Id.Value, definition.Name, _draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Dialogue:
                foreach (var definition in _draft.Definitions.Get<DialogueDefinition>().Items)
                {
                    yield return new ReferenceChoice(
                        definition.Id.Value.ToString("D"),
                        DialogueLabel.For(definition, _draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Quest:
                foreach (var definition in _draft.Definitions.Get<QuestDefinition>().Items)
                {
                    yield return new ReferenceChoice(
                        definition.Id.Value.ToString("D"),
                        DefinitionLabel.For(definition.Id.Value, definition.Name, _draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Definition when spec.ReferenceType is { } target:
                foreach (var definition in ContentType.Of(target).Items(_draft.Definitions))
                {
                    var id = ReadId(definition);
                    var name = ReadName(definition);
                    var label = DefinitionLabel.For(id, name, _draft.Localization);
                    yield return new ReferenceChoice(id.ToString("D"), label);
                }

                break;
        }
    }

    private static ReferenceChoice ChoiceForReference(
        DefinitionFieldSpec spec,
        object? raw,
        IReadOnlyList<ReferenceChoice> choices
    )
    {
        if (raw is null || IsEmptyIdentity(raw))
        {
            return ReferenceChoice.None;
        }

        return ReferenceChoiceForIdentity(raw, choices, spec.DisplayName);
    }

    private static ReferenceChoice ReferenceChoiceForIdentity(
        object raw,
        IReadOnlyList<ReferenceChoice> choices,
        string displayName
    )
    {
        var id = IdentityToString(raw);
        var existing = choices.FirstOrDefault(choice =>
            string.Equals(choice.Id, id, StringComparison.OrdinalIgnoreCase)
        );
        if (existing is not null)
        {
            return existing;
        }

        return new ReferenceChoice(
            id,
            FormattableString.Invariant($"Missing {displayName.ToLowerInvariant()} {ShortId(id)}")
        );
    }

    private static string ShortId(string id) => id.Length > 8 ? id[..8] : id;

    private static object ReferenceToTarget(Type targetType, ReferenceChoice choice, bool optional, string displayName)
    {
        var nullable = Nullable.GetUnderlyingType(targetType);
        var effective = nullable ?? targetType;
        if (choice.IsNone)
        {
            if (!optional)
            {
                throw new ArgumentException(FormattableString.Invariant($"Choose a value for {displayName}."));
            }

            return nullable is not null ? null! : EmptyIdentity(effective);
        }

        var id = Guid.Parse(choice.Id!);
        object value;
        if (effective == typeof(AssetId))
        {
            value = new AssetId(id);
        }
        else if (effective == typeof(MapId))
        {
            value = new MapId(id);
        }
        else
        {
            value = Activator.CreateInstance(effective, id)
                ?? throw new InvalidOperationException(
                    FormattableString.Invariant($"Cannot create '{effective.Name}' from an identity.")
                );
        }

        return value;
    }

    private static object EmptyIdentity(Type idType) =>
        idType.GetField("Empty", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
        ?? Activator.CreateInstance(idType)!;

    private static IEnumerable<ReferenceChoice> NullableEnumChoices(Type valueType)
    {
        var underlying = Nullable.GetUnderlyingType(valueType) ?? valueType;
        yield return ReferenceChoice.None;
        foreach (var name in Enum.GetNames(underlying))
        {
            yield return IdChoice(name);
        }
    }

    private static ReferenceChoice IdChoice(string id) => new(id, DefinitionFormSchema.Humanize(id));

    private static ReferenceChoice ChoiceForEnum(object? raw)
    {
        if (raw is null)
        {
            return ReferenceChoice.None;
        }

        var name = raw.ToString() ?? string.Empty;
        return new ReferenceChoice(name, DefinitionFormSchema.Humanize(name));
    }

    private void RefreshIssues()
    {
        if (Record is null)
        {
            SetIssues([]);
            return;
        }

        var builder = ImmutableArray.CreateBuilder<DefinitionFormIssue>();
        builder.AddRange(
            ModuleReferences
                .Problems(Record)
                .Select(static problem => new DefinitionFormIssue(DefinitionFormIssue.InvalidValue, problem))
        );
        foreach (var spec in Schema.Fields)
        {
            var value = spec.Getter(Record);
            switch (spec.Kind)
            {
                case DefinitionFieldKind.LocalizationText when spec.IsRequired:
                    if (value is LocalizationKey key && key.IsEmpty)
                    {
                        builder.Add(
                            new DefinitionFormIssue(
                                DefinitionFormIssue.RequiredName,
                                FormattableString.Invariant($"{spec.DisplayName} is required.")
                            )
                        );
                    }

                    break;

                case DefinitionFieldKind.Text when spec.IsRequired:
                    if (string.IsNullOrWhiteSpace(value as string))
                    {
                        builder.Add(
                            new DefinitionFormIssue(
                                DefinitionFormIssue.InvalidValue,
                                FormattableString.Invariant($"{spec.DisplayName} is required.")
                            )
                        );
                    }

                    break;

                case DefinitionFieldKind.Reference when spec.IsRequired || !spec.OptionalReference:
                    if (value is null || IsEmptyIdentity(value))
                    {
                        builder.Add(
                            new DefinitionFormIssue(
                                spec.ReferenceKind == DefinitionReferenceKind.Asset
                                    ? DefinitionFormIssue.RequiredAsset
                                    : DefinitionFormIssue.RequiredReference,
                                FormattableString.Invariant($"{spec.DisplayName} is required.")
                            )
                        );
                    }

                    break;

                case DefinitionFieldKind.Reference when !IsEmptyIdentity(value) && value is not null:
                {
                    var id = IdentityToString(value);
                    var known = ReferenceChoices(spec)
                        .Any(choice => string.Equals(choice.Id, id, StringComparison.OrdinalIgnoreCase));
                    if (!known && _draft is not null)
                    {
                        builder.Add(
                            new DefinitionFormIssue(
                                DefinitionFormIssue.MissingReference,
                                FormattableString.Invariant(
                                    $"{spec.DisplayName} refers to a definition that does not exist."
                                )
                            )
                        );
                    }

                    break;
                }

                case DefinitionFieldKind.List:
                    foreach (var row in RecordAccess.ReadList(value))
                    {
                        CheckListColumns(spec.ListColumns, row, spec.DisplayName);
                    }

                    break;
            }
        }

        SetIssues(builder.ToImmutable());

        void CheckListColumns(IReadOnlyList<DefinitionListColumn> columns, object row, string listDisplay)
        {
            foreach (var column in columns)
            {
                if (column.Kind == DefinitionFieldKind.List && column.NestedColumns.Count > 0)
                {
                    foreach (var nestedRow in RecordAccess.ReadList(column.Read(row)))
                    {
                        CheckListColumns(column.NestedColumns, nestedRow, listDisplay);
                    }

                    continue;
                }

                var columnValue = column.Read(row);
                if (!column.Optional && column.Kind == DefinitionFieldKind.Reference && IsEmptyIdentity(columnValue))
                {
                    builder.Add(
                        new DefinitionFormIssue(
                            DefinitionFormIssue.RequiredReference,
                            FormattableString.Invariant(
                                $"Choose an item on every {listDisplay.ToLowerInvariant()} row."
                            )
                        )
                    );
                }
            }
        }
    }

    private void SetIssues(ImmutableArray<DefinitionFormIssue> issues)
    {
        Issues = issues;
        OnPropertyChanged(nameof(Issues));
    }

    private static bool IsEmptyIdentity(object? value)
    {
        if (value is null)
        {
            return true;
        }

        if (value is AssetId asset)
        {
            return asset.IsEmpty;
        }

        if (value is MapId map)
        {
            return map.IsEmpty;
        }

        if (
            value
            is ContentId<ClassDefinition>
                or ContentId<ItemDefinition>
                or ContentId<NpcDefinition>
                or ContentId<ShopDefinition>
                or ContentId<TilesetDefinition>
                or ContentId<DialogueDefinition>
                or ContentId<QuestDefinition>
        )
        {
            return (bool)(value.GetType().GetProperty("IsEmpty")!.GetValue(value) ?? true);
        }

        if (value.GetType().IsGenericType && value.GetType().GetGenericTypeDefinition() == typeof(ContentId<>))
        {
            return (bool)(value.GetType().GetProperty("IsEmpty")!.GetValue(value) ?? true);
        }

        return false;
    }

    private static string IdentityToString(object value)
    {
        if (value is AssetId asset)
        {
            return asset.Value.ToString("D");
        }

        if (value is MapId map)
        {
            return map.Value.ToString("D");
        }

        var property = value.GetType().GetProperty("Value");
        return property?.GetValue(value) is Guid id ? id.ToString("D") : value.ToString() ?? string.Empty;
    }

    internal static Guid ReadId(object definition)
    {
        var property = definition.GetType().GetProperty("Id")
            ?? throw new InvalidOperationException(
                FormattableString.Invariant($"'{definition.GetType().Name}' has no identity.")
            );
        var value = property.GetValue(definition);
        if (value is null)
        {
            return Guid.Empty;
        }

        var guidProperty = value.GetType().GetProperty("Value");
        return guidProperty?.GetValue(value) is Guid id ? id : Guid.Empty;
    }

    internal static LocalizationKey ReadName(object definition)
    {
        var property = definition.GetType().GetProperty("Name");
        return property?.GetValue(definition) is LocalizationKey key ? key : LocalizationKey.Empty;
    }
}
