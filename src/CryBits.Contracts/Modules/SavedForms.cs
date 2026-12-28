using CryBits.Content.Catalogs;
using CryBits.Core.Time;

namespace CryBits.Contracts.Modules;

/// <summary>What a saved form is written or read against.</summary>
/// <param name="Content">The content the character is simulated against.</param>
/// <param name="Now">The current tick. Saved times are ticks left from it.</param>
/// <param name="AwayTicks">When reading, how long the character was away; zero when writing.</param>
/// <param name="Missing">
/// When reading, told the kind and key of each saved value the content no longer defines.
/// </param>
public readonly record struct SaveScope(
    ContentSnapshot Content,
    Tick Now,
    long AwayTicks = 0,
    Action<string, string>? Missing = null
);

/// <summary>
/// How a saved component is written, for one whose memory layout is not what should be stored: a component
/// that holds content by position stores it by key here. A saved component without this is stored field by
/// field.
/// </summary>
/// <typeparam name="TSelf">The component.</typeparam>
/// <remarks>
/// The text is a JSON object. A property of the loaded save that <see cref="Save"/> does not write is kept,
/// so a key the content no longer defines is not lost. Write an empty value rather than leaving a property out.
/// </remarks>
public interface ISavedForm<TSelf>
    where TSelf : unmanaged, ISavedForm<TSelf>
{
    /// <summary>Writes the value.</summary>
    static abstract string Save(in TSelf value, in SaveScope scope);

    /// <summary>
    /// Reads a saved value over <paramref name="current"/>, which is what a new character would have. Throws
    /// <see cref="System.Text.Json.JsonException"/> or <see cref="ArgumentException"/> on text it cannot read.
    /// </summary>
    static abstract TSelf Load(string data, TSelf current, in SaveScope scope);

    /// <summary>Whether writing the same value later gives another text, as for a time that runs out.</summary>
    static virtual bool ChangesWithTime(in TSelf value) => false;
}

/// <summary>Turns a section saved by an older version of a component into the current one.</summary>
/// <typeparam name="TSelf">The component.</typeparam>
public interface ISaveUpgrade<TSelf>
    where TSelf : unmanaged, ISaveUpgrade<TSelf>
{
    /// <summary>Rewrites a section from <paramref name="version"/> to the version after it.</summary>
    static abstract string Upgrade(int version, string data);
}
