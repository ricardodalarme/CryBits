using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Panels.Definitions.Side;
using CryBits.Editor.Ui.Reveal;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>Dialogues: lines and choices, as a list or a graph.</summary>
internal sealed class DialogueDefinitionEditor : DefinitionEditor
{
    public DialogueDefinitionEditor(DefinitionEditorContext context)
        : base(ContentType.Of<DialogueDefinition>())
    {
        Form = new DialogueEditorForm(context.Session(), context.Dialogs);
        Graph = new DialogueGraph(Form, context.ProjectFolder);
        Form.EditStaged += OnEditStaged;
        Form.DiagnosticsChanged += OnStateChanged;
        Form.PropertyChanged += OnFormChanged;
        _inspector = new DialogueInspectorViewModel(this, new UsedByPanelViewModel(context, Kind, () => Form.Id));
    }

    private readonly DialogueInspectorViewModel _inspector;

    public DialogueEditorForm Form { get; }

    public DialogueGraph Graph { get; }

    public override Guid Id => Form.Id;

    public override bool IsNew => Form.IsNew;

    public override bool IsApplying => Form.IsApplying;

    public override object Body => this;

    public override void Reveal(ValidationPath path)
    {
        if (path.Steps is not [{ Name: "nodes", Index: { } node }, ..] || node >= Form.Nodes.Count)
        {
            return;
        }

        var row = Form.Nodes[node];
        Graph.Select(row.Key);
        if (path.Steps is [_, { Name: "choices", Index: { } choice }, ..] && choice < row.Choices.Count)
        {
            row.SelectedChoice = row.Choices[choice];
        }
    }

    public override object Inspector => _inspector;

    public override double InspectorWidth => 340;

    public override void Refresh(ContentSnapshot draft) => _inspector.UsedBy.Refresh(Form.IsNew ? null : Form, draft);

    public override ImmutableArray<DefinitionFormIssue> Issues => Form.Issues;

    public override void Attach(IProjectSession session) => Form.AttachSession(session);

    public override void Load(object definition, ContentSnapshot draft) =>
        Form.LoadExisting((DialogueDefinition)definition, draft);

    public override void Sync(ContentSnapshot? draft, object? definition)
    {
        Form.Sync(draft, definition as DialogueDefinition, force: false);
        if (definition is null && Form.IsNew && draft is not null)
        {
            Form.RefreshChoices();
        }
    }

    public override void StartNew(ContentSnapshot draft) => Form.StartNew(draft);

    public override void Flush()
    {
        // A dialogue nobody wrote in is not added just because the author looked elsewhere.
        if (Form.IsNew && Form.Nodes.All(static node => node.Text.Length == 0 && node.Choices.Count == 0))
        {
            return;
        }

        Form.Commit();
    }

    public override string? CommitPending()
    {
        var staged = Form.Commit();
        RaiseStateChanged();
        return staged ? "Dialogue changes staged." : null;
    }

    public override string Commit()
    {
        var staged = Form.Commit();
        RaiseStateChanged();
        return staged ? "Dialogue changes staged." : "No dialogue changes.";
    }

    public override void Clear()
    {
        Form.Clear();
        Graph.Forget();
    }

    public override void Dispose()
    {
        Form.EditStaged -= OnEditStaged;
        Form.DiagnosticsChanged -= OnStateChanged;
        Form.PropertyChanged -= OnFormChanged;
        _inspector.UsedBy.Dispose();
        Form.DetachSession();
        base.Dispose();
    }

    private void OnEditStaged(object? sender, EventArgs e) => RaiseEditStaged();

    private void OnStateChanged(object? sender, EventArgs e) => RaiseStateChanged();

    private void OnFormChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DialogueEditorForm.IsNew))
        {
            RaiseStateChanged();
        }
    }
}
