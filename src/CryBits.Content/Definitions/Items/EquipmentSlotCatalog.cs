using CryBits.Content.Catalogs;

namespace CryBits.Content.Definitions.Items;

/// <summary>
/// Maps content-defined equipment slots onto the fixed slot indexes of <c>EquipmentState</c>.
/// </summary>
/// <remarks>
/// The six built-in slots occupy indexes 0 to 5, matching <see cref="EquipmentSlot"/>. Content-defined
/// slots follow from index 6 in catalog order, each expanded into its <see cref="EquipmentSlotDefinition.Copies"/>
/// copies. The mapping is a pure function of the definition set, so server, client and content agree
/// without storing an index anywhere.
/// </remarks>
public static class EquipmentSlotCatalog
{
    /// <summary>The number of built-in equipment slots.</summary>
    public const int BuiltInCapacity = 6;

    /// <summary>The largest total number of equipment slots a game can hold.</summary>
    public const int MaxTotalSlots = 16;

    /// <summary>The number of content-defined slot positions a game has.</summary>
    /// <param name="definitions">The definition set.</param>
    /// <returns>The sum of every slot's copies.</returns>
    public static int CustomSlotCount(DefinitionSet definitions)
    {
        var total = 0;
        foreach (var slot in definitions.EquipmentSlots.All)
        {
            total += Math.Max(1, slot.Copies);
        }

        return total;
    }

    /// <summary>Resolves a content slot index relative to index 6 into its definition and copy.</summary>
    /// <param name="definitions">The definition set.</param>
    /// <param name="customIndex">The zero-based custom slot index.</param>
    /// <param name="definition">The slot definition.</param>
    /// <param name="copy">The zero-based copy index of that definition.</param>
    /// <returns><see langword="true"/> when the index names a slot.</returns>
    public static bool TryGet(
        DefinitionSet definitions,
        int customIndex,
        out EquipmentSlotDefinition? definition,
        out int copy
    )
    {
        definition = null;
        copy = 0;
        if (customIndex < 0)
        {
            return false;
        }

        var offset = 0;
        foreach (var candidate in definitions.EquipmentSlots.All)
        {
            var copies = Math.Max(1, candidate.Copies);
            if (customIndex < offset + copies)
            {
                definition = candidate;
                copy = customIndex - offset;
                return true;
            }

            offset += copies;
        }

        return false;
    }

    /// <summary>Finds the absolute slot index of one content slot copy.</summary>
    /// <param name="definitions">The definition set.</param>
    /// <param name="key">The slot key, such as <c>ring</c>.</param>
    /// <param name="copy">The zero-based copy index.</param>
    /// <returns>The absolute index from 0, or -1 when the slot does not exist.</returns>
    public static int IndexOf(DefinitionSet definitions, string key, int copy = 0)
    {
        var offset = BuiltInCapacity;
        foreach (var candidate in definitions.EquipmentSlots.All)
        {
            var copies = Math.Max(1, candidate.Copies);
            if (string.Equals(candidate.Key, key, StringComparison.Ordinal))
            {
                return copy >= 0 && copy < copies ? offset + copy : -1;
            }

            offset += copies;
        }

        return -1;
    }

    /// <summary>Returns the absolute slot index range of a content slot definition.</summary>
    /// <param name="definitions">The definition set.</param>
    /// <param name="slotId">The slot definition identity.</param>
    /// <param name="first">The first absolute index.</param>
    /// <param name="copies">The number of copies.</param>
    /// <returns><see langword="true"/> when the definition exists.</returns>
    public static bool TryRange(
        DefinitionSet definitions,
        Core.Ids.ContentId<EquipmentSlotDefinition> slotId,
        out int first,
        out int copies
    )
    {
        first = -1;
        copies = 0;
        var offset = BuiltInCapacity;
        foreach (var candidate in definitions.EquipmentSlots.All)
        {
            var count = Math.Max(1, candidate.Copies);
            if (candidate.Id == slotId)
            {
                first = offset;
                copies = count;
                return true;
            }

            offset += count;
        }

        return false;
    }
}
