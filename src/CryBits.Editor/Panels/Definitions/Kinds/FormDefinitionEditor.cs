using System.Collections.Immutable;
using System.ComponentModel;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Panels.Definitions.Fields;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Definitions.Screen;
using CryBits.Editor.Panels.Definitions.Side;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>The editor of a kind whose form comes from its record.</summary>
internal class FormDefinitionEditor : DefinitionEditor
{
    public FormDefinitionEditor(DefinitionEditorContext context, DefinitionKind kind)
        : base(ContentType.Of(kind.Type))
    {
        Form = new DefinitionForm(
            kind.Type,
            context.Session(),
            context.Forms,
            assetName: context.AssetName,
            assetThumbnail: context.AssetThumbnail
        );
        Form.EditStaged += OnEditStaged;
        Form.PropertyChanged += OnFormChanged;
        Fields = new FormBodyViewModel(
            Form,
            kind.Layout,
            new FieldContext(context.Dialogs, kind.Layout.Tables) { UndoGroup = context.UndoGroup }
        );
        Side = new SideStackViewModel([
            .. kind.Panels?.Invoke(context, Form) ?? [],
            new UsedByPanelViewModel(context, Kind, () => Form.Id),
        ]);
    }

    public DefinitionForm Form { get; }

    /// <summary>The form as laid out fields, for the kinds that show it elsewhere.</summary>
    protected FormBodyViewModel Fields { get; }

    /// <summary>The read-only panels, the last being who uses the definition.</summary>
    protected SideStackViewModel Side { get; }

    public override Guid Id => Form.Id;

    public override bool IsNew => Form.IsNew;

    public override bool IsApplying => Form.IsApplying;

    public override object Body => Fields;

    public override bool CanFilter => true;

    public override string Filter
    {
        get => Fields.Filter;
        set => Fields.Filter = value;
    }

    public override object? Inspector => Side;

    public override ImmutableArray<DefinitionFormIssue> Issues => Form.IsPristine ? [] : Form.Issues;

    public override void Attach(IProjectSession session) => Form.AttachSession(session);

    public override void Load(object definition, ContentSnapshot draft)
    {
        Form.Sync(draft, definition, sameId: true);
        Form.LoadExisting(definition);
        Fields.Show();
    }

    public override void Sync(ContentSnapshot? draft, object? definition)
    {
        if (definition is not null || Form.HasDefinition)
        {
            Form.Sync(draft, definition, sameId: true);
        }
    }

    public override void StartNew(ContentSnapshot draft)
    {
        Form.Sync(draft, null, sameId: true);
        Form.StartNew();
        Fields.Show();
    }

    public override void Flush() => Fields.Flush();

    public override void Refresh(ContentSnapshot draft) => Side.Refresh(Form.Record, draft);

    public override void Clear() => Form.Clear();

    public override void Dispose()
    {
        Form.EditStaged -= OnEditStaged;
        Form.PropertyChanged -= OnFormChanged;
        Fields.Dispose();
        Side.Dispose();
        Form.DetachSession();
        base.Dispose();
    }

    private void OnEditStaged(object? sender, EventArgs e) => RaiseEditStaged();

    private void OnFormChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DefinitionForm.IsNew))
        {
            RaiseStateChanged();
        }
    }
}
