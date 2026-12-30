using CryBits.Editor.Panels.Definitions.Fields;

namespace CryBits.Editor.Panels.Definitions.Screen;

/// <summary>One titled part of a form.</summary>
/// <param name="Title">What the header says.</param>
/// <param name="Fields">Field names in order; <c>Name.*</c> takes every member of an optional record.</param>
internal sealed record SectionLayout(string Title, params string[] Fields);

/// <summary>A row of a form: one section across, or two side by side.</summary>
internal sealed record BlockLayout(SectionLayout Left, SectionLayout? Right = null)
{
    public static implicit operator BlockLayout(SectionLayout section) => new(section);
}

/// <summary>
/// Where the fields of one kind sit. A field the layout does not name is shown after it, in a section
/// named by its category, so no field is ever lost.
/// </summary>
internal sealed record FormLayout(params BlockLayout[] Blocks)
{
    public static FormLayout Automatic { get; } = new();

    /// <summary>The lists drawn as tables, by field name.</summary>
    public IReadOnlyDictionary<string, TableStyle> Tables { get; init; } = new Dictionary<string, TableStyle>();
}
