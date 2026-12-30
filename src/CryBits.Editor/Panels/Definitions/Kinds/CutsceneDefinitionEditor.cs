using CryBits.Editor.Panels.Cutscenes;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>Cutscenes: the form, with the time line and picture beside it.</summary>
internal sealed class CutsceneDefinitionEditor : FormDefinitionEditor
{
    public CutsceneDefinitionEditor(DefinitionEditorContext context, DefinitionKind kind)
        : base(context, kind)
    {
        Preview = new CutscenePreviewViewModel(() => (context.Draft(), Form), context.Images);
    }

    public CutscenePreviewViewModel Preview { get; }

    public override object Inspector => Preview;

    public override double InspectorWidth => 420;
}
