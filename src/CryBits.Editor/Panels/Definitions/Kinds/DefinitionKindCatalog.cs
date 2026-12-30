using CryBits.Content.Catalogs;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>The registered definition kinds, in the order the kind tree shows them.</summary>
public sealed class DefinitionKindCatalog
{
    private const string OtherGroup = "Other";

    internal DefinitionKindCatalog(IEnumerable<DefinitionKind> kinds)
    {
        Kinds = [.. kinds];
    }

    /// <summary>The built-in kinds.</summary>
    public static DefinitionKindCatalog BuiltIn { get; } = new(BuiltInDefinitionKinds.All);

    internal IReadOnlyList<DefinitionKind> Kinds { get; }

    internal DefinitionKind For(ContentType type) =>
        Kinds.LastOrDefault(kind => kind.Type == type.RecordType) ?? new DefinitionKind(type.RecordType, OtherGroup);

    /// <summary>Registers the built-in kinds; a kind registered later for the same type replaces one.</summary>
    internal static IServiceCollection Register(IServiceCollection services)
    {
        foreach (var kind in BuiltInDefinitionKinds.All)
        {
            services.AddSingleton(kind);
        }

        return services.AddSingleton(static provider => new DefinitionKindCatalog(
            provider.GetServices<DefinitionKind>()
        ));
    }
}
