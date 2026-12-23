using System.Collections;
using System.Reflection;
using System.Text.Json;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Content.Catalogs;

/// <summary>An id inside a definition that no catalog holds.</summary>
/// <param name="Field">The field that holds it, in the casing of the JSON file.</param>
/// <param name="Target">The definition type the id names.</param>
/// <param name="Id">The missing identity.</param>
public readonly record struct MissingReference(string Field, Type Target, Guid Id);

/// <summary>
/// Checks a definition of a module type: its own rules and the ids it names.
/// </summary>
/// <remarks>
/// The editor and the server use the same walk, so content the editor calls valid also starts. Ids of
/// a module type the set holds no catalog for are not checked: that module is not loaded.
/// </remarks>
public static class ModuleReferences
{
    /// <summary>Follows every record, list and dictionary of a definition to the ids inside it.</summary>
    /// <param name="definition">A definition of a module type.</param>
    /// <param name="content">The catalogs the ids must resolve in.</param>
    /// <returns>Each id that does not exist, in field order.</returns>
    public static IReadOnlyList<MissingReference> FindMissing(object definition, DefinitionSet content)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(content);
        var missing = new List<MissingReference>();
        Walk(content, missing, "", definition, 0);
        return missing;
    }

    /// <summary>What a definition that validates itself says is wrong with it.</summary>
    /// <param name="definition">A definition of a module type.</param>
    /// <returns>Each problem its <c>Validate</c> method reports; empty when it has none.</returns>
    public static IReadOnlyList<string> Problems(object definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var validate = definition.GetType().GetMethod("Validate", BindingFlags.Instance | BindingFlags.Public, Type.EmptyTypes);
        if (validate is null || !typeof(IEnumerable<string>).IsAssignableFrom(validate.ReturnType))
        {
            return [];
        }

        try
        {
            return validate.Invoke(definition, null) is IEnumerable<string> problems ? [.. problems] : [];
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            return [exception.InnerException.Message];
        }
    }

    private static void Walk(DefinitionSet content, List<MissingReference> missing, string path, object? value, int depth)
    {
        if (value is null or string || depth > 32)
        {
            return;
        }

        var type = value.GetType();
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ContentId<>))
        {
            var target = type.GetGenericArguments()[0];
            var id = (Guid)type.GetProperty(nameof(ContentId<ItemDefinition>.Value))!.GetValue(value)!;
            if (content.Knows(target, id) == false)
            {
                missing.Add(new MissingReference(path, target, id));
            }

            return;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
        {
            Walk(content, missing, $"{path} (key)", type.GetProperty("Key")!.GetValue(value), depth + 1);
            Walk(content, missing, path, type.GetProperty("Value")!.GetValue(value), depth + 1);
            return;
        }

        if (value is IEnumerable list)
        {
            // A default ImmutableArray has no entries and throws when enumerated.
            if (type.IsValueType && value.Equals(Activator.CreateInstance(type)))
            {
                return;
            }

            var index = 0;
            foreach (var item in list)
            {
                Walk(content, missing, $"{path}[{index++}]", item, depth + 1);
            }

            return;
        }

        if (type.IsPrimitive || type.IsEnum || type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true)
        {
            return;
        }

        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.GetIndexParameters().Length > 0 || (depth == 0 && property.Name == "Id"))
            {
                continue;
            }

            var name = JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            Walk(content, missing, depth == 0 ? name : $"{path}.{name}", property.GetValue(value), depth + 1);
        }
    }
}
