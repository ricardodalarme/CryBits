using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using CryBits.Content.Definitions.Crafting;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Crafting;

/// <summary>The recipes a character has learned.</summary>
[Component("rpg.recipe_book", Saved = true, Version = 1, SeenBy = Audience.Owner, EveryPlayer = true)]
public readonly struct RecipeBook : IEquatable<RecipeBook>
{
    [JsonInclude]
    [JsonPropertyName("entries")]
    private readonly Entries _entries;

    private RecipeBook(Entries entries)
    {
        _entries = entries;
    }

    /// <summary>All entries, free ones included.</summary>
    [JsonIgnore]
    public ReadOnlySpan<ContentId<RecipeDefinition>> All => _entries.AsReadOnlySpan();

    /// <summary>How many recipes were learned.</summary>
    [JsonIgnore]
    public int Count
    {
        get
        {
            var count = 0;
            foreach (var entry in All)
            {
                count += entry.IsEmpty ? 0 : 1;
            }

            return count;
        }
    }

    /// <summary>Whether the recipe was learned.</summary>
    public bool Knows(ContentId<RecipeDefinition> recipe) => !recipe.IsEmpty && All.Contains(recipe);

    /// <summary>The book with one entry set; an empty id frees it.</summary>
    public RecipeBook WithEntry(int index, ContentId<RecipeDefinition> recipe)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, RecipeDefinition.MaxLearned);
        var entries = _entries;
        entries[index] = recipe;
        return new RecipeBook(entries);
    }

    /// <inheritdoc />
    public bool Equals(RecipeBook other) => All.SequenceEqual(other.All);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RecipeBook other && Equals(other);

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

    [InlineArray(RecipeDefinition.MaxLearned)]
    private struct Entries
    {
        private ContentId<RecipeDefinition> _element;

        public readonly ReadOnlySpan<ContentId<RecipeDefinition>> AsReadOnlySpan() =>
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element), RecipeDefinition.MaxLearned);
    }
}
