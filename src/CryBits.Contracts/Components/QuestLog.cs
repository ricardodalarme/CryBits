using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using System.Runtime.CompilerServices;

namespace CryBits.Contracts.Components;

/// <summary>One accepted quest and how far it is.</summary>
/// <param name="Quest">The quest.</param>
/// <param name="Kills0">Defeats counted for the first objective.</param>
/// <param name="Kills1">Defeats counted for the second objective.</param>
/// <param name="Kills2">Defeats counted for the third objective.</param>
/// <param name="Kills3">Defeats counted for the fourth objective.</param>
/// <param name="Done">Whether it was handed in.</param>
public readonly record struct QuestEntry(
    ContentId<QuestDefinition> Quest,
    int Kills0,
    int Kills1,
    int Kills2,
    int Kills3,
    bool Done)
{
    /// <summary>The defeats counted for one objective.</summary>
    public int Kills(int objective) => objective switch
    {
        0 => Kills0,
        1 => Kills1,
        2 => Kills2,
        _ => Kills3,
    };

    /// <summary>A copy with the defeats of one objective replaced.</summary>
    public QuestEntry WithKills(int objective, int value) => objective switch
    {
        0 => this with { Kills0 = value },
        1 => this with { Kills1 = value },
        2 => this with { Kills2 = value },
        _ => this with { Kills3 = value },
    };
}

/// <summary>The quests a character accepted, active and handed in.</summary>
public readonly struct QuestLog : IEquatable<QuestLog>
{
    /// <summary>The most quests a character can have accepted, finished ones included.</summary>
    public const int Capacity = 32;

    private readonly QuestEntries _entries;

    private QuestLog(QuestEntries entries) => _entries = entries;

    /// <summary>The entry at a slot; a slot without a quest has an empty identity.</summary>
    public QuestEntry this[int slot] => _entries[slot];

    /// <summary>The slot that holds a quest, or -1.</summary>
    public int IndexOf(ContentId<QuestDefinition> quest)
    {
        for (var slot = 0; slot < Capacity; slot++)
        {
            if (_entries[slot].Quest == quest)
            {
                return slot;
            }
        }

        return -1;
    }

    /// <summary>A copy with one slot replaced.</summary>
    public QuestLog With(int slot, QuestEntry entry)
    {
        var entries = _entries;
        entries[slot] = entry;
        return new QuestLog(entries);
    }

    /// <inheritdoc />
    public bool Equals(QuestLog other)
    {
        for (var slot = 0; slot < Capacity; slot++)
        {
            if (_entries[slot] != other._entries[slot])
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is QuestLog other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _entries[0].GetHashCode();

    /// <summary>Compares two logs.</summary>
    public static bool operator ==(QuestLog left, QuestLog right) => left.Equals(right);

    /// <summary>Compares two logs.</summary>
    public static bool operator !=(QuestLog left, QuestLog right) => !left.Equals(right);

    [InlineArray(Capacity)]
    private struct QuestEntries
    {
        private QuestEntry _element;
    }
}
