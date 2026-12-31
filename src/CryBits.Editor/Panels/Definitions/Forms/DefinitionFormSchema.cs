using System.ComponentModel.DataAnnotations;
using System.Globalization;
using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Definitions.Forms;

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
