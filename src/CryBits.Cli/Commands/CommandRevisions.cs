using CryBits.Core.Ids;

namespace CryBits.Cli.Commands;

/// <summary>Parses optional revisions for commands.</summary>
public static class CommandRevisions
{
    /// <summary>Parses a revision option.</summary>
    /// <param name="value">The option value, or <see langword="null"/>.</param>
    /// <returns>The revision, or empty when the option is absent.</returns>
    /// <exception cref="ArgumentException">The value is not a revision UUID.</exception>
    public static ContentRevision Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return ContentRevision.Empty;
        }

        return Guid.TryParse(value, out var id) && id != Guid.Empty
            ? new ContentRevision(id)
            : throw new ArgumentException($"'{value}' is not a content revision UUID.");
    }
}
