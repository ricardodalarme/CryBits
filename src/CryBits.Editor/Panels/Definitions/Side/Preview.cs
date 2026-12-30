using Avalonia.Media;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>What a player would see: a picture or a colour, and some lines.</summary>
internal sealed record Preview(IReadOnlyList<PreviewLine> Lines, string? ImagePath = null, IBrush? Swatch = null);
