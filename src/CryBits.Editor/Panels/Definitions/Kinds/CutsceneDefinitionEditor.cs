using CryBits.Content.Catalogs;
using CryBits.Editor.Panels.Cutscenes;
using CryBits.Editor.Panels.Definitions.Fields;
using CryBits.Editor.Panels.Definitions.Screen;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>Cutscenes: the form, with the time line and picture beside it.</summary>
internal sealed class CutsceneDefinitionEditor : FormDefinitionEditor
{
    public CutsceneDefinitionEditor(DefinitionEditorContext context, DefinitionKind kind)
        : base(context, kind)
    {
        Preview = new CutscenePreviewViewModel(() => (context.Draft(), Form), context.Images);
        _inspector = new FormInspectorViewModel(Fields, Side);
        Preview.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CutscenePreviewViewModel.SelectedStep) && _steps is { } steps)
            {
                var index = Preview.SelectedStep;
                if (index >= 0 && index < steps.Rows.Count)
                {
                    steps.SelectedRow = steps.Rows[index];
                }
            }
        };
    }

    private readonly FormInspectorViewModel _inspector;
    private ListFieldViewModel? _steps;

    public CutscenePreviewViewModel Preview { get; }

    public override object Body => Preview;

    public override object Inspector => _inspector;

    public override double InspectorWidth => 380;

    public override void Load(object definition, ContentSnapshot draft)
    {
        base.Load(definition, draft);
        Follow();
    }

    public override void StartNew(ContentSnapshot draft)
    {
        base.StartNew(draft);
        Follow();
    }

    public override void Refresh(ContentSnapshot draft)
    {
        base.Refresh(draft);
        Follow();
    }

    // The step picked on the time line is the one the right panel edits, and the other way round.
    private void Follow()
    {
        if (Fields.Find("Steps") is not ListFieldViewModel steps || ReferenceEquals(steps, _steps))
        {
            return;
        }

        _steps = steps;
        steps.OneAtATime = true;
        steps.AddElsewhere = true;
        Preview.AddStep = steps.AddMenu;
        steps.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ListFieldViewModel.SelectedRow) && steps.SelectedRow is { } row)
            {
                Preview.SelectedStep = row.Index;
            }
        };
        if (steps.SelectedRow is { } first)
        {
            Preview.SelectedStep = first.Index;
        }
    }
}
