using CryBits.Editor.Panels.Definitions.Side;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>The right panel of an event: the selected command, the page settings and who uses the event.</summary>
internal sealed record EventInspectorViewModel(EventEditorForm Form, UsedByPanelViewModel UsedBy);
