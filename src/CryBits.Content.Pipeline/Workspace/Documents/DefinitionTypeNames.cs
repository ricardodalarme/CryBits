using System.Collections.Concurrent;
using System.Reflection;

namespace CryBits.Content.Pipeline.Workspace.Documents;

/// <summary>The content names of definition types, including types modules add.</summary>
internal static class DefinitionTypeNames
{
    private static readonly ConcurrentDictionary<Type, string> Cache = new();

    /// <summary>The content name of a definition type, such as <c>mygame.ore</c>.</summary>
    internal static string Of(Type definitionType)
    {
        ArgumentNullException.ThrowIfNull(definitionType);
        return Cache.GetOrAdd(definitionType, static type =>
        {
            foreach (var attribute in type.GetCustomAttributesData())
            {
                if (string.Equals(
                        attribute.AttributeType.FullName,
                        "CryBits.Contracts.Modules.DefinitionAttribute",
                        StringComparison.Ordinal) &&
                    attribute.ConstructorArguments.Count == 1 &&
                    attribute.ConstructorArguments[0].Value is string name &&
                    !string.IsNullOrWhiteSpace(name))
                {
                    return name;
                }
            }

            return type.Name;
        });
    }
}
