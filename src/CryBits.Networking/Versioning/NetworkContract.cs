using System.Collections.Immutable;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Versioning;

/// <summary>
/// What two programs must agree on to talk: every message with its channel, and every component, command,
/// event and definition of the game they run (ADR-066). Compared in the handshake.
/// </summary>
public static class NetworkContract
{
    /// <summary>The longest part of a peer's entry that is echoed back.</summary>
    private const int MaxEchoedEntry = 80;

    private static readonly ImmutableArray<string> MessageLines =
    [
        .. MessageRegistry.Messages.Select(m =>
            ContractDescription.Line("message", m.Id, m.Name, m.Type) + " on " + MessageChannels.Of(m.Id)
        ),
    ];

    /// <summary>One line for each message and for each registration of the game.</summary>
    /// <param name="game">The frozen game model the program loaded.</param>
    public static ImmutableArray<string> LinesFor(GameModel game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return MessageLines.AddRange(game.Contract);
    }

    /// <summary>The contract hash two peers of one game compare.</summary>
    /// <param name="game">The frozen game model the program loaded.</param>
    /// <remarks>
    /// Module commands and events travel as game-specific numbers in the shared envelopes. A peer that
    /// lacks a module would decode those bytes with another type or not at all, so the handshake must refuse
    /// it instead of only comparing the messages and built-in components.
    /// </remarks>
    public static ContentHash HashFor(GameModel game) => ContentHash.FromUtf8(string.Join('\n', LinesFor(game)));

    /// <summary>One short entry for each line, small enough to send with a hello.</summary>
    /// <param name="game">The frozen game model the program loaded.</param>
    /// <returns>The summary sent in development builds to name a mismatch.</returns>
    public static ImmutableArray<string> SummaryFor(GameModel game) => Summarize(LinesFor(game));

    private static ImmutableArray<string> Summarize(IEnumerable<string> lines) =>
        [
            .. lines.Select(line =>
            {
                var parts = line.Split(' ', 4);
                return $"{parts[0]} {parts[2]} {ContentHash.FromUtf8(line).ToHex()[..8]}";
            }),
        ];

    /// <summary>The summary in development builds, and nothing in release builds.</summary>
    /// <param name="game">The frozen game model the program loaded.</param>
    public static ImmutableArray<string> DevelopmentSummaryFor(GameModel game) =>
#if DEBUG
        SummaryFor(game);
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
