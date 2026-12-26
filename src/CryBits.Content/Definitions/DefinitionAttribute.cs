namespace CryBits.Content.Definitions;

/// <summary>
/// Describes a content type: the one place that names it. Built-in types and the types modules add use it
/// alike.
/// </summary>
/// <param name="name">
/// The name tools and messages use, such as <c>item</c>. A module type uses <c>module.thing</c>, which is also
/// its folder under <c>definitions/</c>.
/// </param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class DefinitionAttribute(string name) : Attribute
{
    /// <summary>The name.</summary>
    public string Name => name;

    /// <summary>The name of its list in definition files, such as <c>items</c>. Built-in types only.</summary>
    public string? List { get; set; }

    /// <summary>The words the editor shows for the type, such as <c>Items</c>.</summary>
    public string? Title { get; set; }

    /// <summary>Whether the type has its own editor screen instead of a tab among the definitions.</summary>
    public bool OwnScreen { get; set; }
}
