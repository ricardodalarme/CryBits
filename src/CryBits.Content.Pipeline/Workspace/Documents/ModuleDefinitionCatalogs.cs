using CryBits.Content.Catalogs;
using CryBits.Content.Localization;

namespace CryBits.Content.Pipeline.Workspace.Documents;

/// <summary>Reads and builds the catalogs of definition types a module adds.</summary>
internal static class ModuleDefinitionCatalogs
{
    private const System.Reflection.BindingFlags Instance = System.Reflection.BindingFlags.Instance
        | System.Reflection.BindingFlags.Public;

    /// <summary>Creates a catalog of one module definition type from its definitions.</summary>
    internal static IDefinitionCatalog Create(Type definitionType, IReadOnlyList<object> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitionType);
        ArgumentNullException.ThrowIfNull(definitions);
        var catalogType = typeof(DefinitionCatalog<>).MakeGenericType(definitionType);
        var array = Array.CreateInstance(definitionType, definitions.Count);
        for (var index = 0; index < definitions.Count; index++)
        {
            array.SetValue(definitions[index], index);
        }

        object?[] arguments = [array];
        return (IDefinitionCatalog)Activator.CreateInstance(catalogType, arguments)!;
    }

    /// <summary>Creates an empty catalog of one module definition type.</summary>
    internal static IDefinitionCatalog Empty(Type definitionType) => Create(definitionType, []);

    /// <summary>The definition identity of a definition record without knowing its type.</summary>
    internal static Guid IdOf(object definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var identity = definition.GetType().GetProperty("Id", Instance)?.GetValue(definition);
        return identity?.GetType().GetProperty("Value", Instance)?.GetValue(identity) is Guid id
            ? id
            : Guid.Empty;
    }

    /// <summary>The display-name key of a definition record without knowing its type.</summary>
    internal static LocalizationKey NameKeyOf(object definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition.GetType().GetProperty("Name", Instance)?.GetValue(definition) is LocalizationKey key
            ? key
            : LocalizationKey.Empty;
    }
}
