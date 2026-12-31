using System.ComponentModel.DataAnnotations;
using System.Globalization;
using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>The kind of cell a generated definition form shows for a field.</summary>
public enum DefinitionFieldKind
{
    /// <summary>A plain single-line text value.</summary>
    Text = 0,

    /// <summary>Translated text stored through a localization key.</summary>
    LocalizationText = 1,

    /// <summary>A whole number.</summary>
    Integer = 2,

    /// <summary>A large whole number.</summary>
    LongInteger = 3,

    /// <summary>A true or false check box.</summary>
    Boolean = 4,

    /// <summary>An enum choice.</summary>
    Enum = 5,

    /// <summary>An optional enum, or any other choice with a clear "none" entry.</summary>
    Choice = 6,

    /// <summary>A typed reference to an asset, map, or definition.</summary>
    Reference = 7,

    /// <summary>An immutable list of rows.</summary>
    List = 8,

    /// <summary>An enum whose flags combine into one value, shown as one check box per flag.</summary>
    Flags = 9,

    /// <summary>A value a list row keeps without showing it.</summary>
    Carried = 100,
}

/// <summary>What catalog a reference field points at.</summary>
public enum DefinitionReferenceKind
{
    /// <summary>Not a reference.</summary>
    None = 0,

    /// <summary>A binary asset.</summary>
    Asset = 1,

    /// <summary>A class definition.</summary>
    Class = 2,

    /// <summary>An item definition.</summary>
    Item = 3,

    /// <summary>An NPC definition.</summary>
    Npc = 4,

    /// <summary>A shop definition.</summary>
    Shop = 5,

    /// <summary>A tileset definition.</summary>
    Tileset = 6,

    /// <summary>A dialogue definition.</summary>
    Dialogue = 7,

    /// <summary>A quest definition.</summary>
    Quest = 8,

    /// <summary>A map definition.</summary>
    Map = 9,

    /// <summary>A definition type a module added.</summary>
    Definition = 10,
}

/// <summary>One column of an editable list field.</summary>
public sealed record DefinitionListColumn
{
    /// <summary>The member name on the row value.</summary>
    public required string Name { get; init; }

    /// <summary>The column header a game maker reads.</summary>
    public required string DisplayName { get; init; }

    /// <summary>The target type of the column value.</summary>
    public Type ValueType { get; init; } = typeof(string);

    /// <summary>The editor kind.</summary>
    public DefinitionFieldKind Kind { get; init; } = DefinitionFieldKind.Text;

    /// <summary>The catalog a reference column points at.</summary>
    public DefinitionReferenceKind ReferenceKind { get; init; }

    /// <summary>The CLR definition type of a reference column.</summary>
    public Type? ReferenceType { get; init; }

    /// <summary>The one kind of file an asset column offers, or <see langword="null"/> for any.</summary>
    public Content.Assets.AssetKind? AssetKind { get; init; }

    /// <summary>The files an asset takes when <see cref="AssetKind"/> names no single kind.</summary>
    public AssetFamily Assets { get; init; }

    /// <summary>Set for a colour: whether the game draws its transparency.</summary>
    public bool? ColorAlpha { get; init; }

    /// <summary>Whether the value may be empty.</summary>
    public bool Optional { get; init; } = true;

    /// <summary>The lowest accepted number, or <see langword="null"/>.</summary>
    public int? Minimum { get; init; }

    /// <summary>The highest accepted number, or <see langword="null"/>.</summary>
    public int? Maximum { get; init; }

    /// <summary>What a number counts.</summary>
    public FormUnit Unit { get; init; }

    /// <summary>The value a new row starts with.</summary>
    public object? DefaultValue { get; init; }

    /// <summary>The choices of a list column that is not an enum, or <see langword="null"/>.</summary>
    public IReadOnlyList<object>? Options { get; init; }

    /// <summary>Whether the column shows for a row, judged by the value of the row's first column.</summary>
    public Func<object?, bool>? VisibleFor { get; init; }

    /// <summary>The nested row type of a nested list column.</summary>
    public Type? ListRowType { get; init; }

    /// <summary>The columns of a nested list column, or empty when the column is not a nested list.</summary>
    public IReadOnlyList<DefinitionListColumn> NestedColumns { get; init; } = [];

    /// <summary>Whether the nested list holds rows of the same kind as this one, shown under its row.</summary>
    public bool IsGroup { get; init; }

    /// <summary>Reads the column value from a row.</summary>
    public Func<object, object?>? Getter { get; init; }

    /// <summary>Writes the column value onto a row and returns the replacement row.</summary>
    public Func<object, object?, object>? Setter { get; init; }

    internal object? Read(object row) => Getter is not null ? Getter(row) : RecordAccess.GetMember(row, Name);

    internal object Write(object row, object? value) =>
        Setter is not null ? Setter(row, value) : RecordAccess.SetMember(row, Name, value);
}

/// <summary>
/// One editable field of a definition, described independently of the view that renders it.
/// </summary>
public sealed record DefinitionFieldSpec
{
    /// <summary>The stable name used by the property grid and for field lookup.</summary>
    public required string Name { get; init; }

    /// <summary>The row label a game maker reads.</summary>
    public required string DisplayName { get; init; }

    /// <summary>The category that groups the row.</summary>
    public string Category { get; init; } = "General";

    /// <summary>The tooltip that explains the row.</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>The target CLR value type of the field.</summary>
    public required Type ValueType { get; init; }

    /// <summary>The editor kind.</summary>
    public required DefinitionFieldKind Kind { get; init; }

    /// <summary>Reads the raw field value from a definition.</summary>
    public required Func<object, object?> Getter { get; init; }

    /// <summary>Replaces the field on a definition and returns the replacement.</summary>
    public required Func<object, object?, object> Setter { get; init; }

    /// <summary>What a number counts.</summary>
    public FormUnit Unit { get; init; }

    /// <summary>Validation and editor metadata attributes.</summary>
    public IReadOnlyList<Attribute> Attributes { get; init; } = [];

    /// <summary>Set for a colour: whether the game draws its transparency.</summary>
    public bool? ColorAlpha { get; init; }

    /// <summary>The catalog a reference field points at.</summary>
    public DefinitionReferenceKind ReferenceKind { get; init; }

    /// <summary>The CLR definition type of a reference field.</summary>
    public Type? ReferenceType { get; init; }

    /// <summary>The one kind of file an asset field offers, or <see langword="null"/> for any.</summary>
    public Content.Assets.AssetKind? AssetKind { get; init; }

    /// <summary>The files an asset takes when <see cref="AssetKind"/> names no single kind.</summary>
    public AssetFamily Assets { get; init; }

    /// <summary>Whether a reference field may be cleared.</summary>
    public bool OptionalReference { get; init; } = true;

    /// <summary>Whether the field must carry a value before the form is valid.</summary>
    public bool IsRequired { get; init; }

    /// <summary>The localization key prefix this text field writes under.</summary>
    public string? LocalizationPrefix { get; init; }

    /// <summary>The localization key suffix this text field writes under.</summary>
    public string? LocalizationSuffix { get; init; }

    /// <summary>The columns of a list field, or empty when the field is not a list.</summary>
    public IReadOnlyList<DefinitionListColumn> ListColumns { get; init; } = [];

    /// <summary>The row CLR type of a list field.</summary>
    public Type? ListRowType { get; init; }
}

/// <summary>
/// The descriptor of one definition type's form: an ordered list of fields with labels, help, ranges,
/// references and lists.
/// </summary>
public sealed class DefinitionFormSchema
{
    private DefinitionFormSchema(Type definitionType, IReadOnlyList<DefinitionFieldSpec> fields)
    {
        DefinitionType = definitionType;
        Fields = fields;
    }

    /// <summary>The definition type the schema describes.</summary>
    public Type DefinitionType { get; }

    /// <summary>The fields in display order.</summary>
    public IReadOnlyList<DefinitionFieldSpec> Fields { get; }

    /// <summary>Creates a schema from explicit fields.</summary>
    public static DefinitionFormSchema Create(Type definitionType, IEnumerable<DefinitionFieldSpec> fields)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<DefinitionFieldSpec>();
        foreach (var field in fields)
        {
            if (!seen.Add(field.Name))
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"The field '{field.Name}' is described twice."),
                    nameof(fields)
                );
            }

            list.Add(field);
        }

        return new DefinitionFormSchema(definitionType, list);
    }

    /// <summary>Replaces one field in the schema.</summary>
    public DefinitionFormSchema WithField(DefinitionFieldSpec field)
    {
        var list = Fields.ToList();
        var index = list.FindIndex(existing => string.Equals(existing.Name, field.Name, StringComparison.Ordinal));
        if (index >= 0)
        {
            list[index] = field;
        }
        else
        {
            list.Add(field);
        }

        return new DefinitionFormSchema(DefinitionType, list);
    }

    /// <summary>Removes one field from the schema.</summary>
    public DefinitionFormSchema WithoutField(string name) =>
        new(DefinitionType, [.. Fields.Where(field => !string.Equals(field.Name, name, StringComparison.Ordinal))]);

    /// <summary>
    /// Describes a definition type from its record: every member that can be set, labelled by
    /// <see cref="FormAttribute"/> or by its own name.
    /// </summary>
    /// <param name="definitionType">The definition record type to describe.</param>
    /// <param name="vocabulary">The vocabulary supplying rule kinds; defaults to built-in kinds.</param>
    public static DefinitionFormSchema Auto(Type definitionType, ContentVocabulary? vocabulary = null)
    {
        return new DefinitionFormSchema(definitionType, RecordFields.Of(definitionType, vocabulary));
    }

    /// <summary>Formats a member name as words a game maker reads.</summary>
    public static string Humanize(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return name;
        }

        var builder = new System.Text.StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var letter = name[i];
            if (
                i > 0
                && char.IsUpper(letter)
                && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1])))
            )
            {
                builder.Append(' ');
            }

            builder.Append(i == 0 ? char.ToUpperInvariant(letter) : letter);
        }

        return builder.ToString();
    }

    /// <summary>Builds a range attribute that accepts whole numbers up to <paramref name="max"/>.</summary>
    public static RangeAttribute Range(long min, long max) =>
        new(typeof(long), min.ToString(CultureInfo.InvariantCulture), max.ToString(CultureInfo.InvariantCulture));
}
