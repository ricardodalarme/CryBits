namespace CryBits.Persistence.EntityFrameworkCore.Entities;

/// <summary>The stored shape of an <see cref="Records.ItemHistoryRecord"/>.</summary>
public sealed class ItemHistoryEntity
{
    /// <summary>The row identity.</summary>
    public Guid Id { get; set; }

    /// <summary>The item lot identity followed across movements.</summary>
    public Guid TraceId { get; set; }

    /// <summary>When the change was recorded.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>The authoritative tick of the change.</summary>
    public long Tick { get; set; }

    /// <summary>The kind of change.</summary>
    public byte Kind { get; set; }

    /// <summary>Why the change happened; a short text name.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>Whether the item is the game's currency.</summary>
    public bool IsMoney { get; set; }

    /// <summary>The character whose holding changed.</summary>
    public Guid CharacterId { get; set; }

    /// <summary>The other character, or <see langword="null"/> when there is none.</summary>
    public Guid? OtherCharacterId { get; set; }

    /// <summary>The item definition of the stack.</summary>
    public Guid ItemId { get; set; }

    /// <summary>How many units changed.</summary>
    public int Amount { get; set; }

    /// <summary>The count before the change.</summary>
    public int Before { get; set; }

    /// <summary>The count after the change.</summary>
    public int After { get; set; }

    /// <summary>The trade identity for a trade entry, or zero.</summary>
    public long Reference { get; set; }

    /// <summary>The ground stack identity for a drop or pickup, or <see langword="null"/>.</summary>
    public Guid? GroundKey { get; set; }
}
