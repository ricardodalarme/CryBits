using System.Collections.Immutable;

namespace CryBits.Rendering.DrawLists;

/// <summary>
/// An immutable, ordered sequence of draw commands.
/// </summary>
/// <remarks>
/// <para>
/// A draw list is the complete description of one frame (or one cached map chunk). It holds no
/// renderer state and no asset payload: every command references assets by identity, so a list can be
/// cached, replayed, compared in a test, or handed to a different backend.
/// </para>
/// <para>
/// Use <see cref="DrawListBuilder"/> to build a list. The builder owns the deterministic sort; the
/// list itself preserves the order it was given, which is the order a backend executes.
/// </para>
/// </remarks>
/// <param name="Commands">The commands in execution order.</param>
public sealed record DrawList(ImmutableArray<DrawCommand> Commands)
{
    /// <summary>A list with no commands.</summary>
    public static readonly DrawList Empty = new([]);

    /// <summary>The number of commands in the list.</summary>
    public int Count => Commands.IsDefault ? 0 : Commands.Length;

    /// <summary>Returns whether the list carries no command.</summary>
    public bool IsEmpty => Count == 0;

    /// <summary>Gets the commands, normalizing an uninitialized array to empty.</summary>
    /// <remarks>
    /// A <c>default</c> <see cref="ImmutableArray{T}"/> is a valid way to express "no commands" on a
    /// record, so the property never exposes an uninitialized array to a backend.
    /// </remarks>
    public ImmutableArray<DrawCommand> Items => Commands.IsDefault ? ImmutableArray<DrawCommand>.Empty : Commands;
}
