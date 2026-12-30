using CryBits.Content.Definitions;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Definitions.Screen;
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
        _inspector = new FormInspectorViewModel(Fields, Side);
        Preview.Write = Retime;
    }

    private readonly FormInspectorViewModel _inspector;

    public EffectPreviewViewModel Preview { get; }

    public override object Body => Preview;

    public override object Inspector => _inspector;

    public override double InspectorWidth => 380;

    // Only what changed is written, so one drag is one step to undo.
    private void Retime(EffectTiming timing)
    {
        if (Form.Record is not VisualEffectDefinition effect)
        {
            return;
        }

        var (start, length) = Current(effect, timing);
        var (field, value) =
            timing.StartField is not null && timing.Start != start
                ? (timing.StartField, timing.Start)
                : (timing.LengthField, timing.Length);
        if (field is null || (field == timing.LengthField && value == length))
        {
            return;
        }

        if (timing.List is { } list)
        {
            FormRows.Set(Form, list, timing.Row, (field, value));
        }
        else
        {
            Form.SetValue(field, value);
        }
    }

    private static (int Start, int Length) Current(VisualEffectDefinition effect, EffectTiming timing) =>
        timing.List switch
        {
            "Particles" => (effect.Particles[timing.Row].StartMs, effect.Particles[timing.Row].EmitMs),
            "Pictures" => (effect.Pictures[timing.Row].StartMs, effect.Pictures[timing.Row].DurationMs),
            _ => timing.LengthField switch
            {
                "LightMs" => (effect.LightStartMs, effect.LightMs),
                null => (effect.SoundDelayMs, 0),
                _ => (0, -1),
            },
        };
}
