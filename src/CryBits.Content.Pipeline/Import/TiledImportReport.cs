using CryBits.Content.Maps;
using System.Text;

namespace CryBits.Content.Pipeline.Import;

/// <summary>One Tiled item that could not be imported.</summary>
/// <param name="Kind">The kind of item, such as <c>layer</c>, <c>tileset</c>, or <c>object</c>.</param>
/// <param name="Item">The name or identifier of the item.</param>
/// <param name="Reason">The readable reason the item was skipped.</param>
public sealed record TiledImportIssue(string Kind, string Item, string Reason)
{
    /// <inheritdoc />
    public override string ToString() =>
        FormattableString.Invariant($"{Kind} '{Item}': {Reason}");
}

/// <summary>
/// A readable report of what a Tiled map import kept, changed, or skipped.
/// </summary>
/// <remarks>
/// The report is deterministic: entries are appended in document order, so the same Tiled file always
/// produces the same summary. Import never fails because of an unsupported layer or object; it records
/// the item under <see cref="Skipped"/> and continues.
/// </remarks>
public sealed class TiledImportReport
{
    private readonly List<string> _imported = [];
    private readonly List<TiledImportIssue> _skipped = [];
    private readonly List<string> _notes = [];

    /// <summary>The readable lines describing what was imported.</summary>
    public IReadOnlyList<string> Imported => _imported;

    /// <summary>The items that could not be imported.</summary>
    public IReadOnlyList<TiledImportIssue> Skipped => _skipped;

    /// <summary>Non-blocking notes, such as an approximated tile flag.</summary>
    public IReadOnlyList<string> Notes => _notes;

    /// <summary>Whether at least one item was skipped.</summary>
    public bool HasSkipped => _skipped.Count > 0;

    /// <summary>The number of skipped items.</summary>
    public int SkippedCount => _skipped.Count;

    /// <summary>A readable multi-line report.</summary>
    public string Summary
    {
        get
        {
            var text = new StringBuilder();
            text.AppendLine("Imported:");
            foreach (var line in _imported)
            {
                text.Append("  - ").AppendLine(line);
            }

            if (_imported.Count == 0)
            {
                text.AppendLine("  - nothing");
            }

            if (_skipped.Count == 0)
            {
                text.AppendLine("Skipped: none");
            }
            else
            {
                text.AppendLine(FormattableString.Invariant($"Skipped ({_skipped.Count}):"));
                foreach (var issue in _skipped)
                {
                    text.Append("  - ").AppendLine(issue.ToString());
                }
            }

            if (_notes.Count > 0)
            {
                text.AppendLine("Notes:");
                foreach (var note in _notes)
                {
                    text.Append("  - ").AppendLine(note);
                }
            }

            return text.ToString().TrimEnd();
        }
    }

    /// <inheritdoc />
    public override string ToString() => Summary;

    /// <summary>Records one imported item.</summary>
    /// <param name="line">The readable line.</param>
    internal void AddImported(string line) => _imported.Add(line);

    /// <summary>Records one skipped item.</summary>
    /// <param name="kind">The kind of item.</param>
    /// <param name="item">The name or identifier of the item.</param>
    /// <param name="reason">The readable reason.</param>
    internal void Skip(string kind, string item, string reason) =>
        _skipped.Add(new TiledImportIssue(kind, item, reason));

    /// <summary>Records one non-blocking note.</summary>
    /// <param name="note">The readable note.</param>
    internal void AddNote(string note) => _notes.Add(note);
}

/// <summary>The map content and report produced by one Tiled import.</summary>
/// <param name="Map">The imported map with canonical chunk payloads and mirrored attributes.</param>
/// <param name="Report">The readable import report.</param>
public sealed record TiledImportResult(MapContent Map, TiledImportReport Report);
