using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Rendering.Views;

/// <summary>The presentation view of one accepted quest and its progress.</summary>
/// <param name="Quest">The quest definition, or <see cref="ContentId{T}.Empty"/> for an unused slot.</param>
/// <param name="Kills0">Defeats counted for the first objective.</param>
/// <param name="Kills1">Defeats counted for the second objective.</param>
/// <param name="Kills2">Defeats counted for the third objective.</param>
/// <param name="Kills3">Defeats counted for the fourth objective.</param>
/// <param name="Done">Whether the quest was handed in.</param>
public readonly record struct QuestEntryView(
    ContentId<QuestDefinition> Quest,
    int Kills0,
    int Kills1,
    int Kills2,
    int Kills3,
    bool Done)
{
    /// <summary>The number of objectives a quest can track.</summary>
    public const int MaxObjectives = 4;

    /// <summary>The empty slot.</summary>
    public static readonly QuestEntryView Empty = new(
        ContentId<QuestDefinition>.Empty,
        0,
        0,
        0,
        0,
        false);

    /// <summary>Returns whether the slot holds no quest.</summary>
    public bool IsEmpty => Quest.IsEmpty;

    /// <summary>Gets the defeats counted for one objective.</summary>
    /// <param name="objective">The objective index, from zero to three.</param>
    /// <returns>The number of defeats counted.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="objective"/> is not a valid objective index (0 through 3).
    /// </exception>
    public int Kills(int objective)
    {
        if ((uint)objective >= MaxObjectives)
        {
            throw new ArgumentOutOfRangeException(
                nameof(objective),
                objective,
                $"A quest objective index must be smaller than {MaxObjectives}.");
        }

        return objective switch
        {
            0 => Kills0,
            1 => Kills1,
            2 => Kills2,
            _ => Kills3,
        };
    }
}

/// <summary>
/// The presentation view of the quests a character accepted, active and handed in.
/// </summary>
/// <remarks>
/// <para>
/// The view mirrors the replicated <c>QuestLog</c> body: a fixed array of
/// <see cref="Capacity"/> slots, each holding a quest identity, four defeat counts and a
/// handed-in flag. Empty slots carry an empty identity.
/// </para>
/// <para>
/// The entries are stored in an <see cref="ImmutableArray{T}"/> so a view handed to the interface
/// can never be mutated by a later snapshot.
/// </para>
/// </remarks>
public sealed class QuestLogView
{
    /// <summary>The number of quest slots the wire body carries.</summary>
    public const int Capacity = 128;

    private readonly ImmutableArray<QuestEntryView> _entries;

    /// <summary>Creates a quest log view.</summary>
    /// <param name="entries">The slots in slot order.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="entries"/> is the default (uninitialized) array.
    /// </exception>
    public QuestLogView(ImmutableArray<QuestEntryView> entries)
    {
        if (entries.IsDefault)
        {
            throw new ArgumentException("The quest slot collection must be initialized.", nameof(entries));
        }

        _entries = entries;
    }

    /// <summary>An empty quest log: every slot has no quest.</summary>
    public static QuestLogView Empty { get; } = CreateEmpty();

    /// <summary>The slots in slot order.</summary>
    public ImmutableArray<QuestEntryView> Entries => _entries;

    /// <summary>Gets one slot.</summary>
    /// <param name="slot">The zero-based slot index.</param>
    /// <returns>The quest entry stored in the slot.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="slot"/> is outside the view.</exception>
    public QuestEntryView this[int slot]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(slot);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, _entries.Length);
            return _entries[slot];
        }
    }

    /// <summary>Gets the slot that holds a quest, or -1.</summary>
    /// <param name="quest">The quest identity to find.</param>
    /// <returns>The slot index, or -1 when the quest is not in the log.</returns>
    public int IndexOf(ContentId<QuestDefinition> quest)
    {
        for (var slot = 0; slot < _entries.Length; slot++)
        {
            if (_entries[slot].Quest == quest)
            {
                return slot;
            }
        }

        return -1;
    }

    private static QuestLogView CreateEmpty()
    {
        var builder = ImmutableArray.CreateBuilder<QuestEntryView>(Capacity);
        for (var slot = 0; slot < Capacity; slot++)
        {
            builder.Add(QuestEntryView.Empty);
        }

        return new QuestLogView(builder.MoveToImmutable());
    }
}
