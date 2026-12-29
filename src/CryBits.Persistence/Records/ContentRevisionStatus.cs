namespace CryBits.Persistence.Records;

/// <summary>
/// The stable status names of a content revision.
/// </summary>
/// <remarks>
/// The provider stores the status as text, so these names are the durable vocabulary: never rename or
/// reuse one. Use <see cref="IsKnown"/> to validate text that arrives from storage or an operator.
/// </remarks>
public static class ContentRevisionStatus
{
    /// <summary>A staged revision that is still being edited.</summary>
    public const string Draft = "Draft";

    /// <summary>A staged revision that passed content validation.</summary>
    public const string Validated = "Validated";

    /// <summary>A revision published to the content store but not yet active.</summary>
    public const string Published = "Published";

    /// <summary>The revision the running server ticks against.</summary>
    public const string Live = "Live";

    /// <summary>A superseded revision kept for rollback.</summary>
    public const string Archived = "Archived";

    private static readonly string[] Statuses = [Draft, Validated, Published, Live, Archived];

    /// <summary>Returns <see langword="true"/> when the text is one of the stable status names.</summary>
    /// <param name="status">The status text to check.</param>
    /// <returns><see langword="true"/> for a defined status.</returns>
    public static bool IsKnown(string status) => Array.IndexOf(Statuses, status) >= 0;
}
