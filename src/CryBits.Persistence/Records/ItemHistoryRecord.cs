using CryBits.Core.History;

namespace CryBits.Persistence.Records;

/// <summary>
/// One append-only entry of the item and money history ledger.
/// </summary>
/// <remarks>
/// A row is never updated or deleted by the repository (except by an explicit retention prune); it records
/// one change of one item or currency for one character, with the character's balance of that item before
/// and after the change so a day or a trail can be read without replaying every older row. <see
/// cref="TraceId"/> follows an item lot from creation through every move and destruction. <see
/// cref="OtherCharacterId"/> names the other side of a trade or a pickup. <see cref="Reference"/> carries
/// the trade identity when <see cref="Reason"/> is <c>"trade"</c>; <see
/// cref="GroundKey"/> names the ground stack of a drop or pickup.
/// </remarks>
/// <param name="Id">The row identity.</param>
/// <param name="TraceId">The item lot identity followed across movements.</param>
/// <param name="OccurredAt">When the change was recorded.</param>
/// <param name="Tick">The authoritative tick of the change.</param>
/// <param name="Kind">Whether the item or money was created, moved or destroyed.</param>
/// <param name="Reason">Why the change happened.</param>
/// <param name="IsMoney">Whether the item is the game's currency.</param>
/// <param name="CharacterId">The character whose holding changed.</param>
/// <param name="OtherCharacterId">The other character, or <see langword="null"/> when there is none.</param>
/// <param name="ItemId">The item definition of the stack.</param>
/// <param name="Amount">How many units changed; positive.</param>
/// <param name="Before">The character's count of the item before the change.</param>
/// <param name="After">The character's count of the item after the change.</param>
/// <param name="Reference">The trade identity for a trade entry, or zero.</param>
/// <param name="GroundKey">The ground stack identity for a drop or pickup, or <see langword="null"/>.</param>
public sealed record ItemHistoryRecord(
    Guid Id,
    Guid TraceId,
    DateTimeOffset OccurredAt,
    long Tick,
    ItemHistoryKind Kind,
    string Reason,
    bool IsMoney,
    Guid CharacterId,
    Guid? OtherCharacterId,
    Guid ItemId,
    int Amount,
    int Before,
    int After,
    long Reference,
    Guid? GroundKey
)
{
    /// <summary>The most characters a history reason name may hold.</summary>
    public const int MaxReasonLength = 64;

    /// <summary>The row identity.</summary>
    public Guid Id
    {
        get;
        init => field = RequireId(value, nameof(Id));
    } = RequireId(Id, nameof(Id));

    /// <summary>The item lot identity followed across movements.</summary>
    public Guid TraceId
    {
        get;
        init => field = RequireId(value, nameof(TraceId));
    } = RequireId(TraceId, nameof(TraceId));

    /// <summary>The authoritative tick of the change.</summary>
    public long Tick
    {
        get;
        init => field = RequireNonNegative(value, nameof(Tick));
    } = RequireNonNegative(Tick, nameof(Tick));

    /// <summary>The character whose holding changed.</summary>
    public Guid CharacterId
    {
        get;
        init => field = RequireId(value, nameof(CharacterId));
    } = RequireId(CharacterId, nameof(CharacterId));

    /// <summary>The other character, or <see langword="null"/> when there is none.</summary>
    public Guid? OtherCharacterId
    {
        get;
        init => field = OptionalId(value, nameof(OtherCharacterId));
    } = OptionalId(OtherCharacterId, nameof(OtherCharacterId));

    /// <summary>The item definition of the stack.</summary>
    public Guid ItemId
    {
        get;
        init => field = RequireId(value, nameof(ItemId));
    } = RequireId(ItemId, nameof(ItemId));

    /// <summary>How many units changed; positive.</summary>
    public int Amount
    {
        get;
        init => field = RequirePositive(value, nameof(Amount));
    } = RequirePositive(Amount, nameof(Amount));

    /// <summary>The character's count of the item before the change.</summary>
    public int Before
    {
        get;
        init => field = RequireNonNegative(value, nameof(Before));
    } = RequireNonNegative(Before, nameof(Before));

    /// <summary>The character's count of the item after the change.</summary>
    public int After
    {
        get;
        init => field = RequireNonNegative(value, nameof(After));
    } = RequireNonNegative(After, nameof(After));

    /// <summary>The trade identity for a trade entry, or zero.</summary>
    public long Reference
    {
        get;
        init => field = RequireNonNegative(value, nameof(Reference));
    } = RequireNonNegative(Reference, nameof(Reference));

    /// <summary>The ground stack identity for a drop or pickup, or <see langword="null"/>.</summary>
    public Guid? GroundKey
    {
        get;
        init => field = OptionalId(value, nameof(GroundKey));
    } = OptionalId(GroundKey, nameof(GroundKey));

    private static Guid RequireId(Guid value, string name) =>
        value == Guid.Empty ? throw new ArgumentException("A history identity must not be empty.", name) : value;

    private static Guid? OptionalId(Guid? value, string name) =>
        value == Guid.Empty
            ? throw new ArgumentException("An optional history identity must be null, not empty.", name)
            : value;

    private static int RequirePositive(int value, string name) =>
        value <= 0 ? throw new ArgumentOutOfRangeException(name, value, "The value must be positive.") : value;

    private static int RequireNonNegative(int value, string name) =>
        value < 0 ? throw new ArgumentOutOfRangeException(name, value, "The value must not be negative.") : value;

    private static long RequireNonNegative(long value, string name) =>
        value < 0 ? throw new ArgumentOutOfRangeException(name, value, "The value must not be negative.") : value;
}
