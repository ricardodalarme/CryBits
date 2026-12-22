namespace CryBits.Content.Pipeline.Workspace.Documents;

/// <summary>
/// Stable identity of one typed UI document.
/// </summary>
/// <remarks>
/// The identifier is compared and ordered by its underlying UUID only; it carries no presentation
/// meaning. Creation is an authority-boundary operation, which is why this type deliberately exposes
/// no <c>New()</c> helper.
/// </remarks>
/// <param name="Value">The underlying UUID.</param>
public readonly record struct UiDocumentId(Guid Value) : IComparable<UiDocumentId>
{
    /// <summary>The empty UI document identity. Never assign this to a real document.</summary>
    public static readonly UiDocumentId Empty = new(Guid.Empty);

    /// <summary>Returns <see langword="true"/> when this identity carries no value.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <inheritdoc />
    public int CompareTo(UiDocumentId other) => Value.CompareTo(other.Value);
}
