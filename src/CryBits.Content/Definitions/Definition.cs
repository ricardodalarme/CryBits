using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>
/// Base type for every immutable content definition.
/// </summary>
/// <remarks>
/// <para>
/// A definition is a pure data record: it carries no behavior, no serialization attributes, and no
/// mutable state. Instances are shared freely between snapshots and are safe to read from any thread.
/// </para>
/// <para>
/// The phantom type argument keeps identities of different definition kinds distinct at compile time.
/// </para>
/// </remarks>
/// <typeparam name="T">The concrete definition type, used as the identity marker.</typeparam>
public abstract record Definition<T> : IDefinition
    where T : Definition<T>
{
    Guid IDefinition.Identity => Id.Value;

    /// <summary>The stable identity of this definition.</summary>
    public required ContentId<T> Id { get; init; }

    /// <summary>The localization key of the display name.</summary>
    public required LocalizationKey Name { get; init; }

    /// <summary>The localization key of the optional description, or <see langword="null"/> when absent.</summary>
    public LocalizationKey? Description { get; init; }
}

/// <summary>What every definition has, for the rules that do not care about its type.</summary>
internal interface IDefinition
{
    Guid Identity { get; }

    LocalizationKey Name { get; }
}
