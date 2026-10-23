namespace CryBits.Protocol.Schema.Model;

/// <summary>Numeric limits enforced by the schema validator.</summary>
public static class SchemaLimits
{
    /// <summary>Smallest wire id (messages, commands, events).</summary>
    public const int WireIdMin = 1;

    /// <summary>Largest wire id (messages, commands, events).</summary>
    public const int WireIdMax = 65535;

    /// <summary>Smallest component id.</summary>
    public const int ComponentIdMin = 1;

    /// <summary>Largest component id.</summary>
    public const int ComponentIdMax = 65535;

    /// <summary>Smallest field id.</summary>
    public const int FieldIdMin = 1;

    /// <summary>Largest field id (<c>2^29 - 1</c>).</summary>
    public const int FieldIdMax = 536870911;

    /// <summary>Smallest permitted array length.</summary>
    public const int ArrayLengthMin = 1;

    /// <summary>Largest permitted array length.</summary>
    public const int ArrayLengthMax = 65535;

    /// <summary>Smallest permitted fixed string length.</summary>
    public const int FixedStringLengthMin = 1;

    /// <summary>Largest permitted fixed string length.</summary>
    public const int FixedStringLengthMax = 4096;

    /// <summary>
    /// Largest permitted nesting depth of a type reference. Deeper nesting is
    /// reported as <see cref="SchemaDiagnosticCodes.TypeNestingTooDeep"/> instead of
    /// recursing without bound.
    /// </summary>
    public const int TypeNestingMax = 32;
}
