namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>One line of a preview.</summary>
internal sealed record PreviewLine(string Text, bool IsTitle = false, bool IsDim = false);
