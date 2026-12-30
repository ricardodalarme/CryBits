using Avalonia.Media;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>What a player would see: a colour, and some lines.</summary>
internal sealed record Preview(IReadOnlyList<PreviewLine> Lines, IBrush? Swatch = null);
