using System.Collections.Immutable;

namespace CryBits.Rendering.DrawLists;

/// <summary>
/// Collects draw commands and produces a deterministically ordered <see cref="DrawList"/>.
/// </summary>
/// <remarks>
/// <para>
/// Draw commands are sorted by layer, then by Y sort value, then by the order they were added. The
/// final tiebreaker makes the result a stable sort: two characters on the same layer and the same Y
/// keep the order the scene builder added them in, which is itself sorted by durable identity.
/// </para>
/// <para>
/// Structural commands (<see cref="SetCamera"/> and <see cref="SetScissor"/>) are not part of the
/// layer sort. They are emitted first, in insertion order, because they configure the transform and
/// clip for the draws that follow. A scene with a mid-frame clip must therefore build separate lists
/// rather than reordering a single one.
/// </para>
/// </remarks>
public sealed class DrawListBuilder
{
    private readonly List<DrawCommand> _structural = [];
    private readonly List<DrawCommand> _draws = [];

    /// <summary>The number of commands added so far.</summary>
    public int Count => _structural.Count + _draws.Count;

    /// <summary>Adds one command.</summary>
    /// <param name="command">The command to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is <see langword="null"/>.</exception>
    public void Add(DrawCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command is SetCamera or SetScissor)
        {
            _structural.Add(command);
        }
        else
        {
            _draws.Add(command);
        }
    }

    /// <summary>Adds every command of another list.</summary>
    /// <param name="list">The list to append.</param>
    /// <exception cref="ArgumentNullException"><paramref name="list"/> is <see langword="null"/>.</exception>
    public void AddRange(DrawList list)
    {
        ArgumentNullException.ThrowIfNull(list);

        ImmutableArray<DrawCommand> commands = list.Items;
        for (var index = 0; index < commands.Length; index++)
        {
            Add(commands[index]);
        }
    }

    /// <summary>Removes every added command without producing a list.</summary>
    public void Clear()
    {
        _structural.Clear();
        _draws.Clear();
    }

    /// <summary>Produces the ordered, immutable list.</summary>
    /// <returns>The draw list. The builder can be reused afterwards.</returns>
    public DrawList Build()
    {
        var ordered = new DrawCommand[_draws.Count];
        var sequence = new int[_draws.Count];
        for (var index = 0; index < _draws.Count; index++)
        {
            ordered[index] = _draws[index];
            sequence[index] = index;
        }

        Array.Sort(sequence, (left, right) =>
        {
            int comparison = LayerOf(ordered[left]).CompareTo(LayerOf(ordered[right]));
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = YSortOf(ordered[left]).CompareTo(YSortOf(ordered[right]));
            return comparison != 0 ? comparison : left.CompareTo(right);
        });

        var commands = ImmutableArray.CreateBuilder<DrawCommand>(_structural.Count + ordered.Length);
        commands.AddRange(_structural);
        foreach (var index in sequence)
        {
            commands.Add(ordered[index]);
        }

        return new DrawList(commands.MoveToImmutable());
    }

    /// <summary>Gets the render layer of a draw command.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The layer, or zero for a command that does not draw.</returns>
    private static int LayerOf(DrawCommand command) => command switch
    {
        DrawSprite sprite => sprite.Layer,
        DrawQuad quad => quad.Layer,
        DrawText text => text.Layer,
        DrawNineSlice slice => slice.Layer,
        _ => 0,
    };

    /// <summary>Gets the Y sort value of a draw command.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The Y sort value, or zero for a command that does not draw.</returns>
    private static int YSortOf(DrawCommand command) => command switch
    {
        DrawSprite sprite => sprite.YSort,
        DrawQuad quad => quad.YSort,
        DrawText text => text.YSort,
        DrawNineSlice slice => slice.YSort,
        _ => 0,
    };
}
