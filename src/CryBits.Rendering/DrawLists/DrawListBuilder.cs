using System.Collections.Immutable;

namespace CryBits.Rendering.DrawLists;

/// <summary>
/// Collects draw commands and produces a deterministically ordered <see cref="DrawList"/>.
/// </summary>
/// <remarks>
/// <para>
/// Structural commands (<see cref="SetCamera"/> and <see cref="SetScissor"/>) keep the exact position
/// they were added at. They split the list into contiguous draw runs, and only the commands inside one
/// run are sorted: by layer, then by Y sort value, then by the order they were added. The final
/// tiebreaker makes the sort stable, so two characters on the same layer and the same Y keep the order
/// the scene builder added them in, which is itself sorted by durable identity.
/// </para>
/// <para>
/// Preserving structural positions is what makes a mid-frame camera or clip expressible. A caller can
/// append an overlay that switches to a screen-space camera or clips a region without changing the
/// transform of the commands that were already added, and a draw added after the structural command is
/// the only thing the new state applies to.
/// </para>
/// </remarks>
public sealed class DrawListBuilder
{
    private readonly List<DrawCommand> _commands = [];

    /// <summary>The number of commands added so far.</summary>
    public int Count => _commands.Count;

    /// <summary>Adds one command.</summary>
    /// <param name="command">The command to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is <see langword="null"/>.</exception>
    public void Add(DrawCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        _commands.Add(command);
    }

    /// <summary>Adds every command of another list.</summary>
    /// <param name="list">The list to append.</param>
    /// <exception cref="ArgumentNullException"><paramref name="list"/> is <see langword="null"/>.</exception>
    public void AddRange(DrawList list)
    {
        ArgumentNullException.ThrowIfNull(list);

        var commands = list.Items;
        for (var index = 0; index < commands.Length; index++)
        {
            Add(commands[index]);
        }
    }

    /// <summary>Removes every added command without producing a list.</summary>
    public void Clear() => _commands.Clear();

    /// <summary>Produces the ordered, immutable list.</summary>
    /// <returns>The draw list. The builder can be reused afterwards.</returns>
    /// <remarks>
    /// Each contiguous run of draw commands is stable-sorted on its own. A structural command stays
    /// where it was inserted, so the returned list executes in the same frame order the caller
    /// expressed.
    /// </remarks>
    public DrawList Build()
    {
        var destination = ImmutableArray.CreateBuilder<DrawCommand>(_commands.Count);
        var run = new List<DrawCommand>();

        foreach (var command in _commands)
        {
            if (command is SetCamera or SetScissor)
            {
                Flush(run, destination);
                destination.Add(command);
            }
            else
            {
                run.Add(command);
            }
        }

        Flush(run, destination);
        return new DrawList(destination.MoveToImmutable());
    }

    /// <summary>Stable-sorts one run of draw commands and appends it.</summary>
    /// <param name="run">The buffered run; it is cleared.</param>
    /// <param name="destination">The list under construction.</param>
    private static void Flush(List<DrawCommand> run, ImmutableArray<DrawCommand>.Builder destination)
    {
        if (run.Count == 0)
        {
            return;
        }

        if (run.Count == 1)
        {
            destination.Add(run[0]);
            run.Clear();
            return;
        }

        var sequence = new int[run.Count];
        for (var index = 0; index < sequence.Length; index++)
        {
            sequence[index] = index;
        }

        Array.Sort(sequence, (left, right) =>
        {
            var comparison = LayerOf(run[left]).CompareTo(LayerOf(run[right]));
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = YSortOf(run[left]).CompareTo(YSortOf(run[right]));
            return comparison != 0 ? comparison : left.CompareTo(right);
        });

        foreach (var index in sequence)
        {
            destination.Add(run[index]);
        }

        run.Clear();
    }

    /// <summary>Gets the render layer of a draw command.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The layer.</returns>
    private static int LayerOf(DrawCommand command) =>
        command switch
        {
            DrawSprite sprite => sprite.Layer,
            DrawQuad quad => quad.Layer,
            DrawText text => text.Layer,
            DrawNineSlice slice => slice.Layer,
            SetScissor or SetCamera => 0,
        };

    /// <summary>Gets the Y sort value of a draw command.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The Y sort value.</returns>
    private static int YSortOf(DrawCommand command) =>
        command switch
        {
            DrawSprite sprite => sprite.YSort,
            DrawQuad quad => quad.YSort,
            DrawText text => text.YSort,
            DrawNineSlice slice => slice.YSort,
            SetScissor or SetCamera => 0,
        };
}
