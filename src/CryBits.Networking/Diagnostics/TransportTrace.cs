using System.Globalization;
using System.Text;

namespace CryBits.Networking.Diagnostics;

/// <summary>
/// An ordered, deterministic record of what a transport did with every packet.
/// </summary>
/// <remarks>
/// The trace is the replay surface for fault injection: two runs that configure the same latency,
/// jitter, loss, duplication, reorder, MTU, and fault seed must produce entry-for-entry identical
/// traces. <see cref="Format"/> renders the entries with the invariant culture so a trace can be
/// compared as text.
/// </remarks>
public sealed class TransportTrace
{
    private readonly List<TransportTraceEntry> _entries = [];

    /// <summary>The entries recorded so far, in the order the transport produced them.</summary>
    public IReadOnlyList<TransportTraceEntry> Entries => _entries;

    /// <summary>The number of recorded entries.</summary>
    public int Count => _entries.Count;

    /// <summary>Removes every recorded entry.</summary>
    public void Clear() => _entries.Clear();

    /// <summary>Appends one entry.</summary>
    /// <param name="entry">The entry to append.</param>
    public void Record(in TransportTraceEntry entry) => _entries.Add(entry);

    /// <summary>Renders the trace as one line per entry, using the invariant culture.</summary>
    /// <returns>The formatted trace, or an empty string when nothing was recorded.</returns>
    public string Format()
    {
        var builder = new StringBuilder();

        foreach (var entry in _entries)
        {
            builder
                .Append(entry.Time.Ticks.ToString(CultureInfo.InvariantCulture))
                .Append(' ')
                .Append(entry.Session.ToString())
                .Append(' ')
                .Append(entry.Channel.ToString())
                .Append(" seq=")
                .Append(entry.Sequence.ToString(CultureInfo.InvariantCulture))
                .Append(" frag=")
                .Append(entry.FragmentIndex.ToString(CultureInfo.InvariantCulture))
                .Append('/')
                .Append(entry.FragmentCount.ToString(CultureInfo.InvariantCulture))
                .Append(" bytes=")
                .Append(entry.Bytes.ToString(CultureInfo.InvariantCulture))
                .Append(' ')
                .Append(entry.Event.ToString())
                .Append('\n');
        }

        return builder.ToString();
    }
}
