namespace CryBits.Protocol.Schema.Model;

/// <summary>A declared field of a message, component, command, or event.</summary>
public sealed class FieldDeclaration
{
    /// <summary>Initializes a new field.</summary>
    /// <param name="id">Field id.</param>
    /// <param name="name">Field name.</param>
    /// <param name="type">Field type reference.</param>
    /// <param name="defaultValue">Canonical default value text, or <see langword="null"/> when absent.</param>
    /// <param name="span">Source span of the field id token.</param>
    public FieldDeclaration(int id, string name, TypeReference type, string? defaultValue, SourceSpan span)
    {
        Id = id;
        Name = name ?? throw new System.ArgumentNullException(nameof(name));
        Type = type ?? throw new System.ArgumentNullException(nameof(type));
        DefaultValue = defaultValue;
        Span = span;
    }

    /// <summary>Field id.</summary>
    public int Id { get; }

    /// <summary>Field name.</summary>
    public string Name { get; }

    /// <summary>Field type reference.</summary>
    public TypeReference Type { get; }

    /// <summary>
    /// Canonical default value text, or <see langword="null"/> when absent. Numeric
    /// defaults are stored without leading zeros using invariant formatting.
    /// </summary>
    public string? DefaultValue { get; }

    /// <summary>Source span of the field id token.</summary>
    public SourceSpan Span { get; }

    /// <summary>Returns the field id and name.</summary>
    /// <returns>A deterministic identifying string.</returns>
    public override string ToString()
    {
        return Id.ToString(System.Globalization.CultureInfo.InvariantCulture) + ": " + Name;
    }
}
