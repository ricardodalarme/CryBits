using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Spells;
using CryBits.Editor.Rendering;
using CryBits.Rendering.DrawLists;

namespace CryBits.Editor.Panels.Previews;

/// <summary>A spell being cast, over and over.</summary>
internal sealed class SpellCastPanelViewModel(EditorAssetImageSource images) : ScenePanelViewModel(images)
{
    private SpellDefinition? _spell;

    public override string Title => "Cast preview";

    protected override bool Show(object? definition, ContentSnapshot draft)
    {
        _spell = definition as SpellDefinition;
        if (_spell is null)
        {
            return false;
        }

        var times = SpellScene.Times(_spell, draft);
        Caption = FormattableString.Invariant($"Goes off after {times.Cast:0.0} s");
        Caption += times.Flight > 0 ? FormattableString.Invariant($", flies {times.Flight:0.0} s.") : ".";
        Caption += " Sounds play in the game, not here.";
        return true;
    }

    protected override (DrawList List, CameraView Camera)? Draw(int width, int height) =>
        Game is { } game && _spell is { } spell ? SpellScene.Build(game, spell, Seconds, width, height) : null;
}
