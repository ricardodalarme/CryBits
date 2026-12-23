using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Components;

namespace CryBits.Simulation.Systems.Common;

/// <summary>
/// Maps content-defined vital definitions onto the fixed-capacity <see cref="CustomVitals"/> component.
/// </summary>
public static class CustomVitalsRules
{
    /// <summary>Creates the starting pools from content and optional saved current values.</summary>
    /// <param name="content">The pinned content snapshot that owns the vital catalog.</param>
    /// <param name="saved">Saved current values by vital key, or <see langword="null"/> when none were saved.</param>
    /// <returns>The pools in catalog order, clamped into each definition's range.</returns>
    public static CustomVitals CreateFromContent(
        ContentSnapshot content,
        IReadOnlyDictionary<string, int>? saved)
    {
        ArgumentNullException.ThrowIfNull(content);

        var all = content.Definitions.Vitals.All;
        var count = Math.Min(all.Length, CustomVitals.Capacity);
        var pools = default(CustomVitals);
        for (var index = 0; index < count; index++)
        {
            var definition = all[index];
            var maximum = Math.Max(0, definition.Maximum);
            var current = saved is not null && saved.TryGetValue(definition.Key, out var stored)
                ? stored
                : definition.StartingAmount;
            current = Math.Clamp(current, 0, maximum);
            pools = pools.With(index, current, maximum);
        }

        return pools;
    }

    /// <summary>Clamps every pool into the current content definitions, zeroing undefined indexes.</summary>
    /// <param name="content">The pinned content snapshot that owns the vital catalog.</param>
    /// <param name="pools">The pools to clamp.</param>
    /// <returns>The clamped pools; a shrinking maximum lowers the current value and never heals it.</returns>
    public static CustomVitals ClampToContent(ContentSnapshot content, in CustomVitals pools)
    {
        ArgumentNullException.ThrowIfNull(content);

        var all = content.Definitions.Vitals.All;
        var count = Math.Min(all.Length, CustomVitals.Capacity);
        var result = default(CustomVitals);
        for (var index = 0; index < CustomVitals.Capacity; index++)
        {
            if (index >= count)
            {
                result = result.With(index, 0, 0);
                continue;
            }

            var definition = all[index];
            var maximum = Math.Max(0, definition.Maximum);
            var current = Math.Clamp(pools.Current(index), 0, maximum);
            result = result.With(index, current, maximum);
        }

        return result;
    }

    /// <summary>Finds the catalog index of a vital key.</summary>
    /// <param name="definitions">The definition set that owns the vital catalog.</param>
    /// <param name="key">The stable vital key.</param>
    /// <param name="index">The zero-based catalog index when found.</param>
    /// <returns><see langword="true"/> when the key is defined and fits in the component.</returns>
    public static bool TryIndex(DefinitionSet definitions, string key, out int index)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var all = definitions.Vitals.All;
        var count = Math.Min(all.Length, CustomVitals.Capacity);
        for (var candidate = 0; candidate < count; candidate++)
        {
            if (string.Equals(all[candidate].Key, key, StringComparison.Ordinal))
            {
                index = candidate;
                return true;
            }
        }

        index = -1;
        return false;
    }

    /// <summary>Builds a saved-value lookup by vital key.</summary>
    /// <param name="states">The saved current values.</param>
    /// <returns>The lookup used when spawning a character.</returns>
    public static Dictionary<string, int> ToLookup(
        IReadOnlyList<(string Key, int Value)> states)
    {
        var lookup = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < states.Count; index++)
        {
            lookup[states[index].Key] = states[index].Value;
        }

        return lookup;
    }
}
