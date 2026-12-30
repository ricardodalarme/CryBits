using CryBits.Content.Definitions;
using CryBits.Editor.Panels.Definitions.Forms;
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
        _inspector = new EffectPartsViewModel(Form, Fields, Side, context.AssetName, context.UndoGroup);
        _inspector.SelectionChanged += part => Preview.Selected = part;
        Preview.Pick = _inspector.Select;
        Preview.Write = Retime;
    }

    private readonly EffectPartsViewModel _inspector;

    public override bool CanFilter => false;

    public EffectPreviewViewModel Preview { get; }

    public override object Body => Preview;

    public override object Inspector => _inspector;

    public override double InspectorWidth => 380;

    public override void Dispose()
    {
        _inspector.Dispose();
        base.Dispose();
    }

    // Only what changed is written, so one drag is one step to undo.
    private void Retime(EffectTiming timing)
    {
        if (Form.Record is not VisualEffectDefinition effect)
        {
            return;
        }

        var (start, length) = Current(effect, timing);
        // A clip dragged by its start changes where it is and how long it lasts.
        List<(string Field, int Value)> changes = [];
        if (timing.StartField is { } startField && timing.Start != start)
        {
            changes.Add((startField, timing.Start));
        }

        if (timing.LengthField is { } lengthField && timing.Length != length)
        {
            changes.Add((lengthField, timing.Length));
        }

        if (changes.Count == 0)
        {
            return;
        }

        if (timing.List is { } list)
        {
            FormRows.Set(Form, list, timing.Row, [.. changes]);
        }
        else
        {
            using var oneStep = Form.BeginUndoGroup();
            foreach (var (field, value) in changes)
            {
                Form.SetValue(field, value);
            }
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
