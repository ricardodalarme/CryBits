using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>The primitive value kinds an authored effect field can carry.</summary>
public enum EffectFieldKind : byte
{
    /// <summary>A signed 64-bit integer.</summary>
    Integer = 0,

    /// <summary>A boolean.</summary>
    Boolean = 1,

    /// <summary>Invariant text.</summary>
    Text = 2,

    /// <summary>A 128-bit identity.</summary>
    Guid = 3,
}

/// <summary>
/// One immutable primitive value of a custom effect field.
/// </summary>
/// <remarks>
/// Only exact and portable kinds are carried, so a custom effect compiles and round-trips the same on
/// every platform: a signed 64-bit integer, a boolean, invariant text, or an identity. Floating point
/// and wall-clock values are never content.
/// </remarks>
public readonly record struct EffectValue
{
    private EffectValue(EffectFieldKind kind, long number, bool boolean, string? text, Guid identity)
    {
        Kind = kind;
        Number = number;
        Boolean = boolean;
        Text = text;
        Identity = identity;
    }

    /// <summary>The value kind.</summary>
    public EffectFieldKind Kind { get; }

    /// <summary>The integer value when <see cref="Kind"/> is <see cref="EffectFieldKind.Integer"/>.</summary>
    public long Number { get; }

    /// <summary>The boolean value when <see cref="Kind"/> is <see cref="EffectFieldKind.Boolean"/>.</summary>
    public bool Boolean { get; }

    /// <summary>The text value when <see cref="Kind"/> is <see cref="EffectFieldKind.Text"/>.</summary>
    public string? Text { get; }

    /// <summary>The identity value when <see cref="Kind"/> is <see cref="EffectFieldKind.Guid"/>.</summary>
    public Guid Identity { get; }

    /// <summary>Creates an integer value.</summary>
    /// <param name="value">The integer.</param>
    /// <returns>The field value.</returns>
    public static EffectValue FromInteger(long value) =>
        new(EffectFieldKind.Integer, value, false, null, Guid.Empty);

    /// <summary>Creates a boolean value.</summary>
    /// <param name="value">The boolean.</param>
    /// <returns>The field value.</returns>
    public static EffectValue FromBoolean(bool value) =>
        new(EffectFieldKind.Boolean, 0, value, null, Guid.Empty);

    /// <summary>Creates an invariant text value.</summary>
    /// <param name="value">The text; must not be <see langword="null"/>.</param>
    /// <returns>The field value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public static EffectValue FromText(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new(EffectFieldKind.Text, 0, false, value, Guid.Empty);
    }

    /// <summary>Creates an identity value.</summary>
    /// <param name="value">The identity.</param>
    /// <returns>The field value.</returns>
    public static EffectValue FromGuid(Guid value) =>
        new(EffectFieldKind.Guid, 0, false, null, value);
}

/// <summary>One named primitive pointer of an effect.</summary>
/// <param name="Name">The field name, matched ordinally.</param>
/// <param name="Value">The field value.</param>
public readonly record struct EffectField(string Name, EffectValue Value);

/// <summary>
/// The immutable, ordinally ordered primitive fields of one custom effect.
/// </summary>
/// <remarks>
/// A module registers an effect kind with an <see cref="IEffectCodec{TEffect}"/> and serializes its
/// record to and from this shape. Authoring JSON, the content bundle, and editor JSON all encode the
/// same primitive fields, so a custom effect stays an open set without a closed switch owning the
/// vocabulary (ADR-067).
/// </remarks>
public sealed class EffectFields
{
    private readonly ImmutableArray<EffectField> _fields;
    private readonly Dictionary<string, EffectValue> _lookup;

    /// <summary>The effect with no fields.</summary>
    public static EffectFields Empty { get; } = new([]);

    internal EffectFields(ImmutableArray<EffectField> fields)
    {
        _fields = fields;
        _lookup = new Dictionary<string, EffectValue>(fields.Length, StringComparer.Ordinal);
        foreach (var field in fields)
        {
            _lookup.Add(field.Name, field.Value);
        }
    }

    /// <summary>The number of fields.</summary>
    public int Count => _fields.Length;

    /// <summary>The field names in ascending ordinal order.</summary>
    public IReadOnlyList<string> Names => _fields.Select(static pair => pair.Name).ToArray();

    /// <summary>The fields in ascending ordinal name order.</summary>
    public ImmutableArray<EffectField> Items => _fields;

    /// <summary>Gets whether a field with the name exists.</summary>
    /// <param name="name">The field name.</param>
    /// <returns><see langword="true"/> when the field is present.</returns>
    public bool Has(string name) => _lookup.ContainsKey(name);

    /// <summary>Resolves one field value by name.</summary>
    /// <param name="name">The field name.</param>
    /// <param name="value">The value when present.</param>
    /// <returns><see langword="true"/> when the field is present.</returns>
    public bool TryGet(string name, out EffectValue value) => _lookup.TryGetValue(name, out value);

    /// <summary>Reads a required 32-bit integer field.</summary>
    /// <param name="name">The field name.</param>
    /// <returns>The integer value.</returns>
    /// <exception cref="FormatException">The field is missing, not an integer, or outside the 32-bit range.</exception>
    public int GetInt(string name)
    {
        var value = Require(name, EffectFieldKind.Integer);
        if (value.Number is < int.MinValue or > int.MaxValue)
        {
            throw new FormatException(
                FormattableString.Invariant($"The effect field '{name}' is outside the 32-bit integer range."));
        }

        return (int)value.Number;
    }

    /// <summary>Reads a required 64-bit integer field.</summary>
    /// <param name="name">The field name.</param>
    /// <returns>The integer value.</returns>
    /// <exception cref="FormatException">The field is missing or not an integer.</exception>
    public long GetLong(string name) => Require(name, EffectFieldKind.Integer).Number;

    /// <summary>Reads a required boolean field.</summary>
    /// <param name="name">The field name.</param>
    /// <returns>The boolean value.</returns>
    /// <exception cref="FormatException">The field is missing or not a boolean.</exception>
    public bool GetBool(string name) => Require(name, EffectFieldKind.Boolean).Boolean;

    /// <summary>Reads a required text field.</summary>
    /// <param name="name">The field name.</param>
    /// <returns>The text value.</returns>
    /// <exception cref="FormatException">The field is missing or not text.</exception>
    public string GetText(string name) => Require(name, EffectFieldKind.Text).Text!;

    /// <summary>Reads a required identity field from either an identity or canonical text.</summary>
    /// <param name="name">The field name.</param>
    /// <returns>The identity value.</returns>
    /// <exception cref="FormatException">The field is missing, not an identity, or not a canonical UUID.</exception>
    public Guid GetGuid(string name)
    {
        if (!_lookup.TryGetValue(name, out var value))
        {
            throw new FormatException(FormattableString.Invariant($"The effect field '{name}' is required."));
        }

        if (value.Kind == EffectFieldKind.Guid)
        {
            return value.Identity;
        }

        if (value.Kind == EffectFieldKind.Text && Guid.TryParse(value.Text, out var parsed))
        {
            return parsed;
        }

        throw new FormatException(
            FormattableString.Invariant($"The effect field '{name}' must be a UUID string."));
    }

    private EffectValue Require(string name, EffectFieldKind expected)
    {
        if (!_lookup.TryGetValue(name, out var value))
        {
            throw new FormatException(FormattableString.Invariant($"The effect field '{name}' is required."));
        }

        if (value.Kind != expected)
        {
            throw new FormatException(
                FormattableString.Invariant(
                    $"The effect field '{name}' must be {expected.ToString().ToLowerInvariant()}."));
        }

        return value;
    }
}

/// <summary>Builds an immutable <see cref="EffectFields"/> value.</summary>
public sealed class EffectFieldsBuilder
{
    private readonly Dictionary<string, EffectValue> _values = new(StringComparer.Ordinal);

    /// <summary>Adds a 32-bit integer field.</summary>
    /// <param name="name">The field name.</param>
    /// <param name="value">The value.</param>
    /// <returns>This builder.</returns>
    public EffectFieldsBuilder AddInt(string name, int value) => Add(name, EffectValue.FromInteger(value));

    /// <summary>Adds a 64-bit integer field.</summary>
    /// <param name="name">The field name.</param>
    /// <param name="value">The value.</param>
    /// <returns>This builder.</returns>
    public EffectFieldsBuilder AddLong(string name, long value) => Add(name, EffectValue.FromInteger(value));

    /// <summary>Adds a boolean field.</summary>
    /// <param name="name">The field name.</param>
    /// <param name="value">The value.</param>
    /// <returns>This builder.</returns>
    public EffectFieldsBuilder AddBool(string name, bool value) => Add(name, EffectValue.FromBoolean(value));

    /// <summary>Adds an invariant text field.</summary>
    /// <param name="name">The field name.</param>
    /// <param name="value">The value.</param>
    /// <returns>This builder.</returns>
    public EffectFieldsBuilder AddText(string name, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Add(name, EffectValue.FromText(value));
    }

    /// <summary>Adds an identity field.</summary>
    /// <param name="name">The field name.</param>
    /// <param name="value">The value.</param>
    /// <returns>This builder.</returns>
    public EffectFieldsBuilder AddGuid(string name, Guid value) => Add(name, EffectValue.FromGuid(value));

    /// <summary>Creates the immutable field set with names in ascending ordinal order.</summary>
    /// <returns>The built fields.</returns>
    public EffectFields Build()
    {
        var ordered = _values.ToArray();
        Array.Sort(ordered, static (left, right) => string.CompareOrdinal(left.Key, right.Key));
        var fields = ImmutableArray.CreateBuilder<EffectField>(ordered.Length);
        foreach (var pair in ordered)
        {
            fields.Add(new EffectField(pair.Key, pair.Value));
        }

        return new EffectFields(fields.MoveToImmutable());
    }

    /// <summary>Creates fields from an already unique sequence.</summary>
    /// <param name="fields">The fields to include.</param>
    /// <returns>The built fields.</returns>
    /// <exception cref="FormatException">A field name is blank or repeated.</exception>
    internal static EffectFields From(IEnumerable<EffectField> fields)
    {
        var builder = new EffectFieldsBuilder();
        foreach (var field in fields)
        {
            builder.Add(field.Name, field.Value);
        }

        return builder.Build();
    }

    private EffectFieldsBuilder Add(string name, EffectValue value)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new FormatException("An effect field needs a non-empty name.");
        }

        if (!_values.TryAdd(name, value))
        {
            throw new FormatException(FormattableString.Invariant($"The effect field '{name}' is declared twice."));
        }

        return this;
    }
}

/// <summary>
/// Converts one custom effect record to and from its primitive fields.
/// </summary>
/// <remarks>
/// The same codec drives authoring JSON, the binary content bundle, and editor JSON, so one module
/// registration makes a new effect kind work at every boundary. <see cref="ReadFields"/> reports a
/// malformed field with <see cref="FormatException"/>.
/// </remarks>
public interface IEffectCodec
{
    /// <summary>The concrete effect record type the codec handles.</summary>
    Type EffectType { get; }

    /// <summary>Converts an effect record to its canonical primitive fields.</summary>
    /// <param name="effect">The effect to write.</param>
    /// <returns>The primitive fields.</returns>
    EffectFields WriteFields(Effect effect);

    /// <summary>Constructs an effect record from its primitive fields.</summary>
    /// <param name="fields">The primitive fields.</param>
    /// <returns>The reconstructed effect.</returns>
    /// <exception cref="FormatException">A required field is missing or has the wrong type.</exception>
    Effect ReadFields(EffectFields fields);
}

/// <summary>
/// Converts one typed custom effect record to and from its primitive fields.
/// </summary>
/// <typeparam name="TEffect">The effect record type.</typeparam>
public interface IEffectCodec<TEffect>
    where TEffect : Effect
{
    /// <summary>Converts one effect record to its canonical primitive fields.</summary>
    /// <param name="effect">The effect to write.</param>
    /// <returns>The primitive fields.</returns>
    EffectFields WriteFields(TEffect effect);

    /// <summary>Constructs one effect record from its primitive fields.</summary>
    /// <param name="fields">The primitive fields.</param>
    /// <returns>The reconstructed effect.</returns>
    /// <exception cref="FormatException">A required field is missing or has the wrong type.</exception>
    TEffect ReadFields(EffectFields fields);
}
