namespace CryBits.Content.Definitions;

/// <summary>
/// How the editor shows one member of a definition. A member without it is still edited, under its own
/// name in words.
/// </summary>
/// <param name="label">The words a game maker reads.</param>
/// <param name="help">One or two sentences that say what the value does.</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class FormAttribute(string label = "", string help = "") : Attribute
{
    /// <summary>The words a game maker reads.</summary>
    public string Label { get; } = label;

    /// <summary>What the value does.</summary>
    public string Help { get; } = help;

    /// <summary>The group the row is under; the members of a nested record share the group of their owner.</summary>
    public string? Group { get; set; }

    /// <summary>The lowest number accepted.</summary>
    public long Min { get; set; } = long.MinValue;

    /// <summary>The highest number accepted.</summary>
    public long Max { get; set; } = long.MaxValue;

    /// <summary>What a number counts, so the editor can show it in the unit a person thinks in.</summary>
    public FormUnit Unit { get; set; }

    /// <summary>The value a new list row starts with, when the record has no default of its own.</summary>
    public object? Start { get; set; }

    /// <summary>The column header of a list whose rows are single values.</summary>
    public string? Each { get; set; }

    /// <summary>Whether an asset or map must be chosen although the record accepts none.</summary>
    public bool Required { get; set; }

    /// <summary>Which files an asset member takes.</summary>
    public AssetFamily Asset { get; set; }

    /// <summary>Whether spaces around typed text are removed.</summary>
    public bool Trim { get; set; }

    /// <summary>Whether the generated form leaves the member out.</summary>
    public bool Hidden { get; set; }
}

/// <summary>How the editor shows one kind of definition, or one kind of list row.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
public sealed class FormTypeAttribute : Attribute
{
    /// <summary>The prefix of the text keys the editor creates, such as <c>item</c>.</summary>
    public string? TextKey { get; set; }

    /// <summary>What the name is for.</summary>
    public string? NameHelp { get; set; }

    /// <summary>What the description is for; a definition without it has no description row.</summary>
    public string? DescriptionHelp { get; set; }

    /// <summary>The groups in the order they are shown.</summary>
    public string[] Groups { get; set; } = [];

    /// <summary>Whether a list row has so many columns that each row is shown as a card.</summary>
    public bool Cards { get; set; }
}
