using System.Collections.Immutable;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Versioning;

/// <summary>
/// What two programs must agree on to talk: every message with its channel, and every engine component,
/// with their field layouts (ADR-066). Compared in the handshake.
/// </summary>
public static class NetworkContract
{
    /// <summary>The longest part of a peer's entry that is echoed back.</summary>
    private const int MaxEchoedEntry = 80;

    /// <summary>One line for each message and component.</summary>
    public static ImmutableArray<string> Lines { get; } =
    [
        .. MessageRegistry.Messages.Select(m => ContractDescription.Line("message", m.Id, m.Name, m.Type)
            + " on " + MessageChannels.Of(m.Id)),
        .. new GameBuilder().Add<RpgShared>().Build().Contract,
    ];

    /// <summary>Changes when any line changes.</summary>
    public static ContentHash Hash { get; } = ContentHash.FromUtf8(string.Join('\n', Lines));

    /// <summary>One short entry for each line, small enough to send with a hello.</summary>
    public static ImmutableArray<string> Summary { get; } =
    [
        .. Lines.Select(line =>
        {
            var parts = line.Split(' ', 4);
            return $"{parts[0]} {parts[2]} {ContentHash.FromUtf8(line).ToHex()[..8]}";
        }),
    ];

    /// <summary>The summary in development builds, and nothing in release builds.</summary>
    public static ImmutableArray<string> DevelopmentSummary =>
#if DEBUG
        Summary;
#else
        [];
#endif

    /// <summary>Names the first entries two summaries do not share, or null when they match or one is missing.</summary>
    public static string? DescribeDifference(ImmutableArray<string> mine, ImmutableArray<string> theirs)
    {
        if (mine.IsDefaultOrEmpty || theirs.IsDefaultOrEmpty)
        {
            return null;
        }

        var here = mine.Except(theirs, StringComparer.Ordinal).FirstOrDefault();
        var there = theirs.Except(mine, StringComparer.Ordinal).FirstOrDefault();
        if (there is { Length: > MaxEchoedEntry })
        {
            // The peer chose this text.
            there = there[..MaxEchoedEntry] + "...";
        }

        return here is null && there is null
            ? null
            : $"Server has '{here ?? "nothing"}', client has '{there ?? "nothing"}'.";
    }
}
