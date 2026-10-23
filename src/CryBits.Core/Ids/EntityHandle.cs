namespace CryBits.Core.Ids;

/// <summary>
/// A process-local, generational handle to an entity slot.
/// </summary>
/// <remarks>
/// The generation is incremented whenever a slot is recycled. A stale handle can therefore
/// never alias a newer entity that occupies the same slot index.
/// </remarks>
public readonly record struct EntityHandle(uint Index, uint Generation) : IComparable<EntityHandle>
{
    /// <summary>The explicit "no entity" value. Never use <see langword="default"/> as a sentinel.</summary>
    public static readonly EntityHandle None = new(uint.MaxValue, 0);

    /// <summary>Returns <see langword="true"/> when this handle is <see cref="None"/>.</summary>
    public bool IsNone => Index == uint.MaxValue;

    /// <inheritdoc />
    public int CompareTo(EntityHandle other)
    {
        var index = Index.CompareTo(other.Index);
        return index != 0 ? index : Generation.CompareTo(other.Generation);
    }

    /// <inheritdoc />
    public override string ToString() => IsNone ? "none" : $"{Index}:{Generation}";
}
