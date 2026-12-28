namespace CryBits.Editor.Panels.Definitions;

/// <summary>
/// One form-level authoring issue on a definition editor.
/// </summary>
/// <remarks>
/// A form issue describes what the author still has to supply before the typed edit can be staged, such
/// as a missing name key or a missing asset selection. It never restates a
/// <see cref="CryBits.Content.Validation.ContentValidator"/> rule: reference integrity, ranges, and
/// content rules stay the validator's job and reach the panel through the workspace validation pass.
/// </remarks>
/// <param name="Code">The stable editor issue code.</param>
/// <param name="Message">The human-readable detail.</param>
public sealed record DefinitionFormIssue(string Code, string Message)
{
    /// <summary>The definition form is incomplete: a name key is required.</summary>
    public const string RequiredName = "definition.editor.required-name";

    /// <summary>The definition form is incomplete: an asset reference is required.</summary>
    public const string RequiredAsset = "definition.editor.required-asset";

    /// <summary>The definition form is incomplete: a definition reference is required.</summary>
    public const string RequiredReference = "definition.editor.required-reference";

    /// <summary>An entered value cannot be represented by the content model.</summary>
    public const string InvalidValue = "definition.editor.invalid-value";

    /// <summary>A reference points at a definition that is not in the draft.</summary>
    public const string MissingReference = "definition.editor.missing-reference";

    /// <summary>A dialogue choice jumps to a node key that does not exist.</summary>
    public const string BrokenChoiceTarget = "definition.editor.dialogue-missing-next";

    /// <summary>A dialogue choice both starts and finishes a quest.</summary>
    public const string StartAndFinish = "definition.editor.dialogue-start-and-finish";

    /// <summary>A dialogue can be entered but never reaches an ending.</summary>
    public const string ChoiceWithoutEnd = "definition.editor.dialogue-no-end";

    /// <summary>No start and no choice leads to a dialogue line.</summary>
    public const string UnreachableLine = "definition.editor.dialogue-unreachable";
}
