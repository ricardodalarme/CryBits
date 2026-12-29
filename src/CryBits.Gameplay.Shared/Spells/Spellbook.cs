using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using CryBits.Content.Definitions.Spells;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Saving;

namespace CryBits.Gameplay.Shared.Spells;

/// <summary>One known spell and the tick it can be cast again.</summary>
/// <param name="Spell">The spell, or empty for a free slot.</param>
/// <param name="ReadyAtTick">The tick the cooldown ends.</param>
public readonly record struct SpellSlot(ContentId<SpellDefinition> Spell, Tick ReadyAtTick)
{
    /// <summary>Whether the slot holds no spell.</summary>
    public bool IsEmpty => Spell.IsEmpty;
}

/// <summary>The spells a character knows, in the order they were learned, with their cooldowns.</summary>
[Component("rpg.spellbook", Saved = true, Version = 1, SeenBy = Audience.Owner, EveryPlayer = true)]
public readonly struct Spellbook : IEquatable<Spellbook>
{
    /// <summary>The most spells one character can know.</summary>
    public const int Capacity = 32;

    [JsonInclude]
    [JsonPropertyName("slots")]
    private readonly SlotBuffer _slots;

    private Spellbook(SlotBuffer slots)
    {
        _slots = slots;
    }

    /// <summary>A book with no spells.</summary>
    public static Spellbook Empty => default;

    /// <summary>All slots, free ones included.</summary>
    [JsonIgnore]
    public ReadOnlySpan<SpellSlot> Slots => _slots.AsReadOnlySpan();

    /// <summary>The learned spells, in order, free slots left out.</summary>
    [JsonIgnore]
    public ImmutableArray<SpellSlot> Known
    {
        get
        {
            var count = 0;
            foreach (var slot in Slots)
            {
                count += slot.IsEmpty ? 0 : 1;
            }

            if (count == 0)
            {
                return [];
            }

            var known = ImmutableArray.CreateBuilder<SpellSlot>(count);
            foreach (var slot in Slots)
            {
                if (!slot.IsEmpty)
                {
                    known.Add(slot);
                }
            }

            return known.MoveToImmutable();
        }
    }

    /// <summary>Returns a copy with one slot replaced.</summary>
    public Spellbook WithSlot(int index, SpellSlot value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Capacity);
        var copy = _slots;
        copy[index] = value;
        return new Spellbook(copy);
    }

    /// <summary>The slot holding a spell, or -1.</summary>
    public int IndexOf(ContentId<SpellDefinition> spell)
    {
        var slots = Slots;
        for (var index = 0; index < slots.Length; index++)
        {
            if (slots[index].Spell == spell && !spell.IsEmpty)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Learns a spell. Fails when it is already known or the book is full.</summary>
    public bool TryLearn(ContentId<SpellDefinition> spell, out Spellbook learned)
    {
        learned = this;
        if (spell.IsEmpty || IndexOf(spell) >= 0)
        {
            return false;
        }

        var slots = Slots;
        for (var index = 0; index < slots.Length; index++)
        {
            if (slots[index].IsEmpty)
            {
                learned = WithSlot(index, new SpellSlot(spell, Tick.Zero));
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public bool Equals(Spellbook other) => Slots.SequenceEqual(other.Slots);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Spellbook other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashSpellbook(Slots);

    private static int HashSpellbook(ReadOnlySpan<SpellSlot> slots)
    {
        Span<byte> buffer = stackalloc byte[slots.Length * (StableValueHash.GuidSize + 8)];
        for (var i = 0; i < slots.Length; i++)
        {
            var dst = buffer[(i * (StableValueHash.GuidSize + 8))..];
            slots[i].Spell.Value.TryWriteBytes(dst);
            BinaryPrimitives.WriteInt64LittleEndian(dst[StableValueHash.GuidSize..], slots[i].ReadyAtTick.Value);
        }

        return StableValueHash.ToHash(buffer);
    }

    [InlineArray(Capacity)]
    private struct SlotBuffer
    {
        private SpellSlot _element0;

        public readonly ReadOnlySpan<SpellSlot> AsReadOnlySpan() =>
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), Capacity);
    }
}
