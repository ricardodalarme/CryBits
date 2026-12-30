using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Session;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>Events: pages of commands.</summary>
internal sealed class EventDefinitionEditor : DefinitionEditor
{
    public EventDefinitionEditor(DefinitionEditorContext context)
        : base(ContentType.Of<EventDefinition>())
    {
        Form = new EventEditorForm(context.AssetName);
        Form.EditStaged += OnEditStaged;
    }

    public EventEditorForm Form { get; }

    public override Guid Id => Form.Id;

    public override bool IsNew => Form.IsNew;

    public override object Body => Form;

    public override void Attach(IProjectSession? session) => Form.AttachSession(session);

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
        base.Dispose();
    }

    private void OnEditStaged(object? sender, EventArgs e) => RaiseEditStaged();
}
