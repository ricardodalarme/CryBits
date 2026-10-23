namespace CryBits.Protocol.Schema.Model;

/// <summary>A single member of an enum declaration.</summary>
public sealed class EnumMember
{
    /// <summary>Initializes a new enum member.</summary>
    /// <param name="name">Member name.</param>
    /// <param name="value">Signed 32-bit wire value.</param>
    /// <param name="span">Source span of the member name.</param>
    public EnumMember(string name, int value, SourceSpan span)
    {
        Name = name ?? throw new System.ArgumentNullException(nameof(name));
        Value = value;
        Span = span;
    }

    /// <summary>Member name.</summary>
    public string Name { get; }

    /// <summary>Signed 32-bit wire value.</summary>
    public int Value { get; }

    /// <summary>Source span of the member name.</summary>
    public SourceSpan Span { get; }

    /// <summary>Returns the member name and value.</summary>
    /// <returns>A deterministic identifying string.</returns>
    public override string ToString()
    {
        return Name + " = " + Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
