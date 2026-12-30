using CryBits.Content.Catalogs;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Definitions.Screen;
using CryBits.Editor.Panels.Definitions.Side;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>
/// How the Definitions screen edits one kind. A kind nobody registers gets the automatic form, so a module
/// needs no editor code.
/// </summary>
/// <param name="Type">The definition record.</param>
/// <param name="Group">The group of the kind tree.</param>
internal sealed record DefinitionKind(Type Type, string Group)
{
    public FormLayout Layout { get; init; } = FormLayout.Automatic;

    /// <summary>The panels above "Used by", top to bottom.</summary>
    public Func<DefinitionEditorContext, DefinitionForm, IReadOnlyList<SidePanelViewModel>>? Panels { get; init; }

    /// <summary>The second line of a row of the list.</summary>
    public Func<object, ContentSnapshot, string>? Subtitle { get; init; }

    /// <summary>Whether new definitions can start from a ready visual effect.</summary>
    public bool HasPresets { get; init; }

    public Func<DefinitionEditorContext, DefinitionKind, DefinitionEditor> Editor { get; init; } =
        static (context, kind) => new FormDefinitionEditor(context, kind);
}
