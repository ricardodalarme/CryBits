using CryBits.Editor.Panels.Definitions.Kinds;
using CryBits.Editor.Panels.Definitions.Side;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>The right panel of a dialogue: the selected line with its choices, and who uses the dialogue.</summary>
internal sealed record DialogueInspectorViewModel(DialogueDefinitionEditor Editor, UsedByPanelViewModel UsedBy);
