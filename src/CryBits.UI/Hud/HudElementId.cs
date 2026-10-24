namespace CryBits.UI.Hud;

/// <summary>
/// The stable identity of one HUD element.
/// </summary>
/// <remarks>
/// <para>
/// An id is authored data, not an index: a document revision, a theme swap, or a content publish cannot
/// renumber it. Bindings resolve elements by id, so a renamed or missing element fails at startup instead
/// of silently binding to whatever element happened to occupy the old position.
/// </para>
/// <para>
/// The value is normalized like the other text identities in the engine: <see langword="null"/> and the
/// empty string are the same identity, and comparison is ordinal. The validator rejects an id that is not
/// a lowercase dotted name (<c>[a-z0-9._-]</c>, starting with a letter).
/// </para>
/// </remarks>
public readonly record struct HudElementId : IComparable<HudElementId>
{
    private readonly string? _value;

    /// <summary>Creates an element id.</summary>
    /// <param name="value">The id text; <see langword="null"/> means the empty id.</param>
    public HudElementId(string? value) => _value = value;

    /// <summary>The empty id, used for "no parent" and for an unset binding.</summary>
    public static readonly HudElementId Empty = default;

    /// <summary>Returns <see langword="true"/> when the id carries no text.</summary>
    public bool IsEmpty => string.IsNullOrEmpty(_value);

    /// <summary>The id text. Never <see langword="null"/>.</summary>
    public string Value => _value ?? string.Empty;

    /// <inheritdoc />
    public int CompareTo(HudElementId other) => string.CompareOrdinal(Value, other.Value);

    /// <inheritdoc />
    public bool Equals(HudElementId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    /// <inheritdoc />
    public override string ToString() => Value;
}
