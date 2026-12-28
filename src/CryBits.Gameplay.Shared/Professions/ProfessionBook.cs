using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Professions;

/// <summary>How much one character has practised one profession.</summary>
/// <param name="Profession">The profession, or empty for a free entry.</param>
/// <param name="Experience">All the experience gained in it.</param>
public readonly record struct ProfessionEntry(ContentId<ProfessionDefinition> Profession, long Experience);

/// <summary>The professions of a character.</summary>
[Component("rpg.professions", Saved = true, Version = 1, SeenBy = Audience.Owner, EveryPlayer = true)]
public readonly struct ProfessionBook : IEquatable<ProfessionBook>
{
    [JsonInclude]
    [JsonPropertyName("entries")]
    private readonly Entries _entries;

    private ProfessionBook(Entries entries)
    {
        _entries = entries;
    }

    /// <summary>All entries, free ones included.</summary>
    [JsonIgnore]
    public ReadOnlySpan<ProfessionEntry> All => _entries.AsReadOnlySpan();

    /// <summary>The experience in a profession, zero when it was never practised.</summary>
    public long Experience(ContentId<ProfessionDefinition> profession)
    {
        foreach (var entry in All)
        {
            if (entry.Profession == profession)
            {
                return entry.Experience;
            }
        }

        return 0;
    }

    /// <summary>The book with a profession set to a total, unchanged when it has no room for one more.</summary>
    public ProfessionBook With(ContentId<ProfessionDefinition> profession, long experience)
    {
        var entries = _entries;
        var free = -1;
        for (var index = 0; index < ProfessionDefinition.MaxProfessions; index++)
        {
            if (entries[index].Profession == profession)
            {
                entries[index] = new ProfessionEntry(profession, experience);
                return new ProfessionBook(entries);
            }

            if (free < 0 && entries[index].Profession.IsEmpty)
            {
                free = index;
            }
        }

        if (free >= 0)
        {
            entries[free] = new ProfessionEntry(profession, experience);
        }

        return new ProfessionBook(entries);
    }

    /// <inheritdoc />
    public bool Equals(ProfessionBook other) => All.SequenceEqual(other.All);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ProfessionBook other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = default(HashCode);
        foreach (var entry in All)
        {
            hash.Add(entry);
        }

        return hash.ToHashCode();
    }

    [InlineArray(ProfessionDefinition.MaxProfessions)]
    private struct Entries
    {
        private ProfessionEntry _element;

        public readonly ReadOnlySpan<ProfessionEntry> AsReadOnlySpan() =>
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element), ProfessionDefinition.MaxProfessions);
    }
}
