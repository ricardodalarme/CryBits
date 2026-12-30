using CryBits.Content.Definitions;
using CryBits.Editor.Panels.Effects;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>Visual effects: the form, with the live effect beside it.</summary>
internal sealed class VisualEffectDefinitionEditor : FormDefinitionEditor
{
    public VisualEffectDefinitionEditor(DefinitionEditorContext context, DefinitionKind kind)
        : base(context, kind)
    {
        Preview = new EffectPreviewViewModel(
            () => (context.Draft(), Form.Record as VisualEffectDefinition),
            context.Images
        );
    }

    public EffectPreviewViewModel Preview { get; }

    public override object Inspector => Preview;

    public override double InspectorWidth => 380;
}
