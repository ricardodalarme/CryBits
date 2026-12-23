namespace CryBits.Client.Interface;

/// <summary>One visible thing of the interface, in window pixels.</summary>
/// <param name="Name">What a command targets: the instance name, <c>name:index</c>, or empty.</param>
/// <param name="Kind">The control, <c>Text</c>, <c>Group</c> or <c>Backdrop</c>.</param>
/// <param name="Text">What it shows.</param>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public sealed record UiNode(string Name, string Kind, string Text, int X, int Y, int Width, int Height)
{
    /// <summary>The kind of a node that only holds others.</summary>
    public const string Group = "Group";

    /// <summary>The kind of the rectangle drawn behind a panel.</summary>
    public const string Backdrop = "Backdrop";

    /// <summary>The nodes inside.</summary>
    public IReadOnlyList<UiNode> Children { get; init; } = [];

    /// <summary>Whether it takes input now.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Whether typed text goes to it.</summary>
    public bool Focused { get; init; }

    /// <summary>The right edge.</summary>
    public int Right => X + Width;

    /// <summary>The bottom edge.</summary>
    public int Bottom => Y + Height;
}
