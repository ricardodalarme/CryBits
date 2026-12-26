using CryBits.Contracts.Modules;
using System.Runtime.CompilerServices;
using CryBits.Content.Definitions;
using CryBits.Core.Collections;

namespace CryBits.Gameplay.Shared.Characters;

/// <summary>
/// The values of the text codes in the words a player was last shown, in the order of
/// <see cref="TextCodes.Of"/>. Only that player is told them.
/// </summary>
[Component("rpg.text_values", SeenBy = Audience.Owner)]
public struct TextValues : IEquatable<TextValues>
{
    private Entries _entries;
    private byte _count;

    /// <summary>How many values there are.</summary>
    public readonly int Count => _count;

    /// <summary>Reads one value.</summary>
    public readonly FixedString64 this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)_count, nameof(index));
            return _entries[index];
        }
    }

    /// <summary>Adds a value; values past <see cref="TextCodes.MaxCodes"/> are dropped.</summary>
    public void Add(FixedString64 value)
    {
        if (_count < TextCodes.MaxCodes)
        {
            _entries[_count++] = value;
        }
    }

    /// <inheritdoc />
    public readonly bool Equals(TextValues other)
    {
        if (_count != other._count)
        {
            return false;
        }

        for (var index = 0; index < _count; index++)
        {
            if (_entries[index] != other._entries[index])
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is TextValues other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
    {
        var hash = new HashCode();
        for (var index = 0; index < _count; index++)
        {
            hash.Add(_entries[index]);
        }

        return hash.ToHashCode();
    }

    /// <summary>Compares two values.</summary>
    public static bool operator ==(TextValues left, TextValues right) => left.Equals(right);

    /// <summary>Compares two values.</summary>
    public static bool operator !=(TextValues left, TextValues right) => !left.Equals(right);

    [InlineArray(TextCodes.MaxCodes)]
    private struct Entries
    {
        private FixedString64 _element;
    }
}
