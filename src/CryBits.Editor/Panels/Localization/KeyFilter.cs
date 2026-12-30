namespace CryBits.Editor.Panels.Localization;

/// <summary>Which rows the key table shows.</summary>
public enum KeyFilterKind
{
    /// <summary>Every key.</summary>
    All,

    /// <summary>Keys the locale does not translate.</summary>
    Missing,

    /// <summary>Translations with other placeholders than the fallback.</summary>
    Placeholders,
}

/// <summary>One segment of the key filter, with how many rows it has.</summary>
/// <param name="Kind">The rows it shows.</param>
/// <param name="Count">How many there are.</param>
public sealed record KeyFilter(KeyFilterKind Kind, int Count)
{
    /// <summary>What the segment says.</summary>
    public string Title => Kind == KeyFilterKind.All ? "All" : FormattableString.Invariant($"{Kind} {Count}");

    /// <inheritdoc />
    public override string ToString() => Kind.ToString();
}
