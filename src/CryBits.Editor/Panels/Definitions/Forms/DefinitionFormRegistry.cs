using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>
/// The form descriptions the editor generates, with hooks for modules to replace a field or a whole
/// form.
/// </summary>
/// <remarks>
/// A form comes from the definition's record (<see cref="DefinitionFormSchema.Auto"/>), so a new field or
/// content type needs no editor code. A module can call
/// <see cref="ReplaceField{T}(string, DefinitionFieldSpec)"/> to improve one field or
/// <see cref="RegisterForm{T}(DefinitionFormSchema)"/> to replace the entire form.
/// </remarks>
public sealed class DefinitionFormRegistry
{
    private readonly Dictionary<Type, DefinitionFormSchema> _schemas = [];
    private readonly ContentVocabulary _vocabulary;

    /// <summary>The editor's shared registry with the built-in schemas registered.</summary>
    public static DefinitionFormRegistry Default { get; } = CreateDefault();

    /// <summary>Creates a registry preloaded with the built-in schemas.</summary>
    /// <param name="vocabulary">The effects and conditions shown by forms, or <see langword="null"/> for built-in only.</param>
    public static DefinitionFormRegistry CreateDefault(ContentVocabulary? vocabulary = null)
    {
        var registry = new DefinitionFormRegistry(vocabulary);
        BuiltInForms.Register(registry, registry._vocabulary);
        return registry;
    }

    /// <summary>Creates an empty registry. Unknown types still get an automatic reflected form.</summary>
    /// <param name="vocabulary">The effects and conditions shown by forms, or <see langword="null"/> for built-in only.</param>
    public DefinitionFormRegistry(ContentVocabulary? vocabulary = null)
    {
        _vocabulary = vocabulary ?? ContentVocabulary.BuiltIn;
    }

    /// <summary>Returns the schema of a definition type, generating one reflectively when absent.</summary>
    public DefinitionFormSchema SchemaFor(Type definitionType)
    {
        ArgumentNullException.ThrowIfNull(definitionType);
        return _schemas.TryGetValue(definitionType, out var schema)
            ? schema
            : DefinitionFormSchema.Auto(definitionType, _vocabulary);
    }

    /// <summary>Returns the schema of a definition type.</summary>
    public DefinitionFormSchema SchemaFor<T>()
        where T : Definition<T> => SchemaFor(typeof(T));

    /// <summary>Registers or replaces the whole form of a definition type.</summary>
    public DefinitionFormRegistry RegisterForm<T>(DefinitionFormSchema schema)
        where T : Definition<T>
    {
        ArgumentNullException.ThrowIfNull(schema);
        if (schema.DefinitionType != typeof(T))
        {
            throw new ArgumentException(
                FormattableString.Invariant(
                    $"The schema describes '{schema.DefinitionType.Name}', not '{typeof(T).Name}'."
                ),
                nameof(schema)
            );
        }

        _schemas[typeof(T)] = schema;
        return this;
    }

    /// <summary>Replaces one field of a definition type, keeping the field order.</summary>
    public DefinitionFormRegistry ReplaceField<T>(string existingName, DefinitionFieldSpec replacement)
        where T : Definition<T>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(existingName);
        ArgumentNullException.ThrowIfNull(replacement);
        var schema = SchemaFor<T>();
        var fields = schema.Fields.ToList();
        var index = fields.FindIndex(field => string.Equals(field.Name, existingName, StringComparison.Ordinal));
        if (index < 0)
        {
            fields.Add(replacement);
        }
        else
        {
            fields[index] = replacement;
        }

        _schemas[typeof(T)] = DefinitionFormSchema.Create(typeof(T), fields);
        return this;
    }

    /// <summary>Adds a field that the definition does not have in its reflected form.</summary>
    public DefinitionFormRegistry AddField<T>(DefinitionFieldSpec field)
        where T : Definition<T>
    {
        ArgumentNullException.ThrowIfNull(field);
        _schemas[typeof(T)] = SchemaFor<T>().WithField(field);
        return this;
    }
}
