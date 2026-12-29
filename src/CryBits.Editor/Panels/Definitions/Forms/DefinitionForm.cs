using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Panels.Shell;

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
    private readonly FormReferenceChoices _references;
    private readonly DefinitionFormFields _fields;
    private IProjectSession? _session;
    private ContentSnapshot? _draft;

    internal LocalizationSet Localization { get; private set; } = LocalizationSet.Empty;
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
        _references = new FormReferenceChoices(() => _draft, assetName, assetThumbnail);
        _fields = new DefinitionFormFields(() => Localization, StageField, _references);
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
        Localization = LocalizationSet.Empty;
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
        Localization = draft?.Localization ?? LocalizationSet.Empty;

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
            Localization = snapshot.Localization;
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
            fields.Add(_fields.BuildField(spec));
        }

        Fields = fields;
        Adapter = new ImmutableRecordAdapter(Record, fields);
        OnPropertyChanged(nameof(Fields));
        OnPropertyChanged(nameof(Adapter));
        OnPropertyChanged(nameof(HasDefinition));
    }

    // The list control keeps the rows it handed over and builds its next change from them, so what a row
    // carries unseen, such as the authored value with its text keys, has to be what was just written.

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

    private void RefreshIssues()
    {
        if (Record is null)
        {
            SetIssues([]);
            return;
        }

        SetIssues(DefinitionFormIssues.Collect(Record, Schema, _draft, _references));
    }

    internal object StageField(DefinitionFieldSpec spec, object current, object next, List<WorkspaceEdit> extra) =>
        Stage(spec, current, next, extra);

    internal PropertyGridListColumn GridColumn(DefinitionListColumn column) => _fields.GridColumn(column);

    internal object? GridValue(DefinitionListColumn column, object row) => _fields.GridValue(column, row);

    internal object? ModelValue(DefinitionListColumn column, object row, object? value) =>
        _fields.ModelValue(column, row, value);

    private void SetIssues(ImmutableArray<DefinitionFormIssue> issues)
    {
        Issues = issues;
        OnPropertyChanged(nameof(Issues));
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
