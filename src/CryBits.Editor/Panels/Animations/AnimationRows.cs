using Avalonia.Media;
using CryBits.Content.Pipeline.Folders;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Animations;

/// <summary>One step of an animation as the chosen direction shows it.</summary>
/// <param name="Number">The place in the animation, from 1.</param>
/// <param name="Picture">The picture, or <see langword="null"/> when the image cannot be read.</param>
/// <param name="Milliseconds">How long it stays.</param>
/// <param name="Mirrored">Whether the picture is flipped.</param>
/// <param name="Marks">What happens at this step, in words.</param>
public sealed record StepRow(int Number, IImage? Picture, int Milliseconds, bool Mirrored = false, string Marks = "")
{
    /// <summary>How the thumbnail is flipped.</summary>
    public double Flip => Mirrored ? -1 : 1;

    /// <inheritdoc />
    public override string ToString() => FormattableString.Invariant($"Step {Number}, {Time}");

    /// <summary>How long the step shows, in seconds.</summary>
    public string Time => FormattableString.Invariant($"{Milliseconds / 1000d:0.###} s");
}

/// <summary>A direction of the chosen sheet.</summary>
/// <param name="Index">The row in the order the game uses.</param>
/// <param name="Name">What the maker reads.</param>
public sealed record FacingChoice(int Index, string Name)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>One character sheet.</summary>
/// <param name="Id">The asset identity.</param>
/// <param name="Name">The file name.</param>
public sealed record SheetEntry(AssetId Id, string Name)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>A layout a sheet can be cut with.</summary>
/// <param name="Kind">The pattern.</param>
/// <param name="Name">What the maker reads.</param>
public sealed record PatternChoice(SheetPatternKind Kind, string Name)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>The order a sheet lists its directions in.</summary>
/// <param name="Code">The letters U, R, D and L.</param>
/// <param name="Name">What the maker reads.</param>
public sealed record OrderChoice(string Code, string Name)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}
