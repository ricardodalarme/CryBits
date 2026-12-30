using CryBits.Editor.Panels.Definitions.Side;

namespace CryBits.Editor.Panels.Definitions.Screen;

/// <summary>The right panel of the kinds whose center shows something else than the form.</summary>
internal sealed record FormInspectorViewModel(FormBodyViewModel Form, SideStackViewModel Side);
