using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Panels.Definitions.EventEditing;
using CryBits.Editor.Panels.Definitions.Side;
using CryBits.Editor.Ui.Reveal;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>Events: pages of commands.</summary>
internal sealed class EventDefinitionEditor : DefinitionEditor
{
    public EventDefinitionEditor(DefinitionEditorContext context)
        : base(ContentType.Of<EventDefinition>())
    {
        Form = new EventEditorForm(context.Session(), context.AssetName, context.Dialogs);
        Form.EditStaged += OnEditStaged;
        _inspector = new EventInspectorViewModel(Form, new UsedByPanelViewModel(context, Kind, () => Form.Id));
    }

    private readonly EventInspectorViewModel _inspector;

    public EventEditorForm Form { get; }

    public override Guid Id => Form.Id;

    public override bool IsNew => Form.IsNew;

    public override object Body => Form;

    public override void Reveal(ValidationPath path) => Form.Reveal(path);

    public override object Inspector => _inspector;

    public override double InspectorWidth => 320;

    public override void Refresh(ContentSnapshot draft) => _inspector.UsedBy.Refresh(Form.Definition, draft);

    public override void Attach(IProjectSession session) => Form.AttachSession(session);

    public override void Load(object definition, ContentSnapshot draft) =>
        Form.Load((EventDefinition)definition, draft);

    public override void Sync(ContentSnapshot? draft, object? definition) =>
        Form.Sync(draft, definition as EventDefinition);

    public override void StartNew(ContentSnapshot draft) => Form.StartNew(draft);

    public override string Commit() => Form.Commit() ? "Event added." : "Changes are staged as you edit.";

    public override void Clear() => Form.Clear();

    public override void Dispose()
    {
        Form.EditStaged -= OnEditStaged;
        _inspector.UsedBy.Dispose();
        Form.DetachSession();
        base.Dispose();
    }

    private void OnEditStaged(object? sender, EventArgs e) => RaiseEditStaged();
}
