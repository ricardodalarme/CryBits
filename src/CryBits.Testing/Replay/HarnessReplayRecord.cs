using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Harness.Hashing;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace CryBits.Simulation.Harness.Replay;

/// <summary>
/// The replayable record of one harness run.
/// </summary>
/// <remarks>
/// <para>
/// A record pins everything that can change what a tick means: the content revision, the world seed, the zone,
/// the tick rate, the start tick, the tick count, the ground-item lifetime, the party and trade identity seeds,
/// both schema hashes, the canonical command log, and the expected state hash of every tick. The final hash is
/// the last expected hash.
/// </para>
/// <para>
/// The record has exactly one canonical text form, produced by <see cref="ToCanonicalText"/>, and
/// <see cref="Fingerprint"/> is the SHA-256 digest of that text without its fingerprint line. The canonical
/// text is therefore the identity of a run: two machines that agree on a record agree on the exact hex
/// fingerprint, and a mismatch is a hard determinism failure rather than a formatting difference.
/// </para>
/// <para>
/// <see cref="FromCanonicalText"/> and <see cref="Load"/> read that text back. Parsing is strict: an unknown,
/// missing, duplicate, or out-of-order field, a text whose declared fingerprint disagrees with its own digest,
/// and a text that is not byte-identical to its canonical form are all structured
/// <see cref="HarnessReplayParseException"/>s that name the line and field.
/// </para>
/// </remarks>
public sealed class HarnessReplayRecord
{
    /// <summary>The canonical text format version this assembly writes and accepts.</summary>
    public const int FormatVersion = 2;

    /// <summary>The first line of every canonical record.</summary>
    public const string FormatHeader = "harness-replay/2";

    /// <summary>The key of the last line, which carries the record fingerprint.</summary>
    public const string FingerprintKey = "fingerprint";

    /// <summary>The leading configuration fields, in canonical order.</summary>
    private static readonly string[] LeadingKeys =
    [
        "content-revision",
        "world-seed",
        "zone",
        "tick-rate",
        "start-tick",
        "tick-count",
        "ground-item-despawn-ticks",
        "party-id-seed",
        "trade-id-seed",
        "content-schema",
        "component-schema",
    ];

    private const string ActionPrefix = "action:";
    private const string TickHashPrefix = "tick-hash:";

    /// <summary>The canonical text of every line except the fingerprint line, each terminated by <c>\n</c>.</summary>
    private readonly string _canonicalBody;

    /// <summary>Initializes a replay record.</summary>
    /// <param name="contentRevision">The content revision the run was simulated against.</param>
    /// <param name="worldSeed">The world seed of the run.</param>
    /// <param name="zone">The simulated zone.</param>
    /// <param name="rate">The fixed tick rate.</param>
    /// <param name="startTick">The first simulated tick.</param>
    /// <param name="tickCount">The number of simulated ticks.</param>
    /// <param name="groundItemDespawnTicks">The ground-stack lifetime in ticks, or zero for no expiry.</param>
    /// <param name="partyIdSeed">The first party identity value of the run; zero means <see cref="PartyRegistry.DefaultIdSeed"/>.</param>
    /// <param name="tradeIdSeed">The first trade identity value of the run; zero means <see cref="TradeRegistry.DefaultIdSeed"/>.</param>
    /// <param name="schemaHashes">The content and component schema identities.</param>
    /// <param name="commandLog">The canonical scenario action log.</param>
    /// <param name="tickHashes">The expected state hash of every tick, in simulated order.</param>
    /// <exception cref="ArgumentException">
    /// An array is the default value, a command log entry is <see langword="null"/>, empty, or contains a line
    /// break, or the tick count disagrees with the hash count.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="groundItemDespawnTicks"/> is negative.</exception>
    public HarnessReplayRecord(
        ContentRevision contentRevision,
        ulong worldSeed,
        ZoneId zone,
        TickRate rate,
        Tick startTick,
        int tickCount,
        int groundItemDespawnTicks,
        ulong partyIdSeed,
        ulong tradeIdSeed,
        HarnessSchemaHashes schemaHashes,
        ImmutableArray<string> commandLog,
        ImmutableArray<ulong> tickHashes)
    {
        if (commandLog.IsDefault)
        {
            throw new ArgumentException("The command log array must be initialized.", nameof(commandLog));
        }

        if (tickHashes.IsDefault)
        {
            throw new ArgumentException("The tick hash array must be initialized.", nameof(tickHashes));
        }

        if (tickHashes.Length != tickCount)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The record declares {tickCount} tick(s) but holds {tickHashes.Length} state hash(es)."),
                nameof(tickHashes));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(groundItemDespawnTicks);

        for (var index = 0; index < commandLog.Length; index++)
        {
            var entry = commandLog[index];

            if (entry is null)
            {
                throw new ArgumentException(
                    string.Create(CultureInfo.InvariantCulture, $"The command log entry {index} is null."),
                    nameof(commandLog));
            }

            if (entry.Length == 0)
            {
                throw new ArgumentException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The command log entry {index} is empty, which the canonical line format cannot represent."),
                    nameof(commandLog));
            }

            if (entry.AsSpan().IndexOfAny('\r', '\n') >= 0)
            {
                throw new ArgumentException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The command log entry {index} contains a line break, which the canonical line format cannot represent."),
                    nameof(commandLog));
            }
        }

        ContentRevision = contentRevision;
        WorldSeed = worldSeed;
        Zone = zone;
        Rate = rate;
        StartTick = startTick;
        TickCount = tickCount;
        GroundItemDespawnTicks = groundItemDespawnTicks;
        PartyIdSeed = partyIdSeed == 0 ? PartyRegistry.DefaultIdSeed : partyIdSeed;
        TradeIdSeed = tradeIdSeed == 0 ? TradeRegistry.DefaultIdSeed : tradeIdSeed;
        SchemaHashes = schemaHashes;
        CommandLog = commandLog;
        TickHashes = tickHashes;
        _canonicalBody = BuildCanonicalBody();
        Fingerprint = ContentHash.FromUtf8(_canonicalBody);
    }

    /// <summary>Gets the content revision the run was simulated against.</summary>
    public ContentRevision ContentRevision { get; }

    /// <summary>Gets the world seed of the run.</summary>
    public ulong WorldSeed { get; }

    /// <summary>Gets the simulated zone.</summary>
    public ZoneId Zone { get; }

    /// <summary>Gets the fixed tick rate.</summary>
    public TickRate Rate { get; }

    /// <summary>Gets the first simulated tick.</summary>
    public Tick StartTick { get; }

    /// <summary>Gets the number of simulated ticks.</summary>
    public int TickCount { get; }

    /// <summary>Gets the ground-stack lifetime in ticks, or zero when stacks never expire.</summary>
    public int GroundItemDespawnTicks { get; }

    /// <summary>Gets the first party identity value of the run.</summary>
    /// <remarks>
    /// The registries treat zero as <see cref="PartyRegistry.DefaultIdSeed"/>, so the record stores the effective
    /// seed: a record can never spell a seed the simulation did not use, and the two spellings of one run have one
    /// canonical text.
    /// </remarks>
    public ulong PartyIdSeed { get; }

    /// <summary>Gets the first trade identity value of the run.</summary>
    /// <remarks>
    /// The registries treat zero as <see cref="TradeRegistry.DefaultIdSeed"/>, so the record stores the effective
    /// seed, for the same reason as the party seed.
    /// </remarks>
    public ulong TradeIdSeed { get; }

    /// <summary>Gets the content and component schema identities of the run.</summary>
    public HarnessSchemaHashes SchemaHashes { get; }

    /// <summary>Gets the canonical scenario action log.</summary>
    public ImmutableArray<string> CommandLog { get; }

    /// <summary>Gets the expected state hash of every tick, in simulated order.</summary>
    public ImmutableArray<ulong> TickHashes { get; }

    /// <summary>Gets the SHA-256 identity of the canonical text form of the record.</summary>
    /// <remarks>
    /// The fingerprint is <c>SHA-256(UTF-8(canonical text without the fingerprint line))</c>. The hashed bytes
    /// start at the format-version line and end after the newline that terminates the last <c>tick-hash</c>
    /// line, so the digest covers every configuration field, every action line, and every tick hash.
    /// </remarks>
    public ContentHash Fingerprint { get; }

    /// <summary>Gets the expected fingerprint of the final simulated state, or zero for an empty run.</summary>
    public ulong FinalHash => TickHashes.Length == 0 ? 0 : TickHashes[TickHashes.Length - 1];

    /// <summary>Reads a record from its canonical text form.</summary>
    /// <param name="text">The canonical text, or <see langword="null"/>.</param>
    /// <returns>The record the text describes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    /// <exception cref="HarnessReplayParseException">
    /// The text is not a well-formed, canonically formatted record of the current
    /// <see cref="FormatVersion"/>, or its declared fingerprint does not match its own digest.
    /// </exception>
    /// <remarks>
    /// <c>CRLF</c> and lone <c>CR</c> line endings are normalized to <c>LF</c> before parsing, so a corpus file
    /// checked out with Windows line endings produces the same record and the same fingerprint. Every other
    /// byte is significant: the parsed record must regenerate the exact same body text.
    /// </remarks>
    public static HarnessReplayRecord FromCanonicalText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var lines = SplitLines(text);
        var header = lines[0];

        if (!string.Equals(header, FormatHeader, StringComparison.Ordinal))
        {
            var reason = header.StartsWith("harness-replay/", StringComparison.Ordinal)
                ? $"The record declares format '{header}' but this build reads '{FormatHeader}'."
                : $"The first line of a record must be '{FormatHeader}'.";

            throw new HarnessReplayParseException(1, null, reason, header);
        }

        var index = 1;
        var values = new string[LeadingKeys.Length];

        for (var keyIndex = 0; keyIndex < LeadingKeys.Length; keyIndex++)
        {
            var key = LeadingKeys[keyIndex];

            if (index >= lines.Length)
            {
                throw new HarnessReplayParseException(lines.Length + 1, key, $"The record ends before the '{key}' field.");
            }

            var line = lines[index];
            var separator = line.IndexOf(':', StringComparison.Ordinal);

            if (separator < 0)
            {
                throw new HarnessReplayParseException(
                    index + 1,
                    key,
                    $"The '{key}' field line must be '{key}:<value>'.",
                    line);
            }

            var actualKey = line[..separator];

            if (!string.Equals(actualKey, key, StringComparison.Ordinal))
            {
                throw new HarnessReplayParseException(
                    index + 1,
                    actualKey,
                    $"The record is missing the '{key}' field at this position.",
                    line);
            }

            values[keyIndex] = line[(separator + 1)..];
            index++;
        }

        var actions = ImmutableArray.CreateBuilder<string>();

        while (index < lines.Length && lines[index].StartsWith(ActionPrefix, StringComparison.Ordinal))
        {
            var action = lines[index][ActionPrefix.Length..];
            if (action.Length == 0)
            {
                throw new HarnessReplayParseException(index + 1, "action", "An action line must not be empty.", lines[index]);
            }

            actions.Add(action);
            index++;
        }

        var hashes = ImmutableArray.CreateBuilder<ulong>();

        while (index < lines.Length && lines[index].StartsWith(TickHashPrefix, StringComparison.Ordinal))
        {
            hashes.Add(ParseTickHash(lines[index], index + 1));
            index++;
        }

        if (index >= lines.Length)
        {
            throw new HarnessReplayParseException(
                lines.Length + 1,
                FingerprintKey,
                "The record is missing its fingerprint line.");
        }

        var fingerprintLine = lines[index];
        if (!fingerprintLine.StartsWith(FingerprintKey + ":", StringComparison.Ordinal))
        {
            throw new HarnessReplayParseException(
                index + 1,
                KeyOf(fingerprintLine),
                $"Expected the '{FingerprintKey}' line as the last line of the record.",
                fingerprintLine);
        }

        if (index != lines.Length - 1)
        {
            throw new HarnessReplayParseException(
                index + 2,
                KeyOf(lines[index + 1]),
                "The fingerprint must be the last line of the record.",
                lines[index + 1]);
        }

        var declared = ParseHash(fingerprintLine[(FingerprintKey.Length + 1)..], index + 1, FingerprintKey);
        var body = JoinBody(lines, index);
        var computed = ContentHash.FromUtf8(body);

        if (computed != declared)
        {
            throw new HarnessReplayParseException(
                index + 1,
                FingerprintKey,
                $"The record declares fingerprint {declared.ToHex()} but its own text hashes to {computed.ToHex()}.",
                fingerprintLine);
        }

        var record = BuildRecord(values, actions.ToImmutable(), hashes.ToImmutable(), index + 1);

        if (!string.Equals(record._canonicalBody, body, StringComparison.Ordinal))
        {
            throw new HarnessReplayParseException(
                1,
                null,
                "The record text is not in canonical form; rewrite it with ToCanonicalText().",
                header);
        }

        return record;
    }

    /// <summary>Reads a record from a canonical corpus file.</summary>
    /// <param name="path">The path of the corpus file.</param>
    /// <returns>The record the file describes.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty.</exception>
    /// <exception cref="HarnessReplayParseException">The file is not a well-formed canonical record.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static HarnessReplayRecord Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return FromCanonicalText(File.ReadAllText(path, Encoding.UTF8));
    }

    /// <summary>Writes the record as canonical, line-oriented text.</summary>
    /// <returns>A stable text form suitable for a determinism corpus file or a diff.</returns>
    /// <remarks>
    /// <para>
    /// Only invariant formatting is used, so the text is byte-identical in every process and culture. Lines are
    /// terminated by <c>LF</c> and no line carries padding or locale-dependent text.
    /// </para>
    /// <para>
    /// The fingerprint is the last line, and <see cref="Fingerprint"/> is the SHA-256 of every byte before it,
    /// so a corpus checker can verify the whole file by rehashing the text it read.
    /// </para>
    /// </remarks>
    public string ToCanonicalText() =>
        string.Concat(_canonicalBody, FingerprintKey, ":", Fingerprint.ToHex(), "\n");

    /// <summary>Writes every line except the fingerprint line.</summary>
    private string BuildCanonicalBody()
    {
        var text = new StringBuilder(256 + (CommandLog.Length * 32) + (TickHashes.Length * 24));
        text.Append(FormatHeader).Append('\n');

        AppendLine(text, LeadingKeys[0], ContentRevision.Value.ToString("D", CultureInfo.InvariantCulture));
        AppendLine(text, LeadingKeys[1], WorldSeed.ToString(CultureInfo.InvariantCulture));
        AppendLine(text, LeadingKeys[2], Zone.Value.ToString("D", CultureInfo.InvariantCulture));
        AppendLine(text, LeadingKeys[3], Rate.Hertz.ToString(CultureInfo.InvariantCulture));
        AppendLine(text, LeadingKeys[4], StartTick.Value.ToString(CultureInfo.InvariantCulture));
        AppendLine(text, LeadingKeys[5], TickCount.ToString(CultureInfo.InvariantCulture));
        AppendLine(text, LeadingKeys[6], GroundItemDespawnTicks.ToString(CultureInfo.InvariantCulture));
        AppendLine(text, LeadingKeys[7], PartyIdSeed.ToString(CultureInfo.InvariantCulture));
        AppendLine(text, LeadingKeys[8], TradeIdSeed.ToString(CultureInfo.InvariantCulture));
        AppendLine(text, LeadingKeys[9], SchemaHashes.ContentSchema.ToHex());
        AppendLine(text, LeadingKeys[10], SchemaHashes.ComponentSchema.ToHex());

        for (var index = 0; index < CommandLog.Length; index++)
        {
            AppendLine(text, "action", CommandLog[index]);
        }

        for (var index = 0; index < TickHashes.Length; index++)
        {
            AppendLine(text, "tick-hash", TickHashes[index].ToString(CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    /// <summary>Appends one canonical key/value line.</summary>
    private static void AppendLine(StringBuilder text, string key, string value) =>
        text.Append(key).Append(':').Append(value).Append('\n');

    /// <summary>Splits text into lines, normalizing line endings and dropping the final terminator.</summary>
    private static string[] SplitLines(string text)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        if (normalized.Length > 0 && normalized[^1] == '\n')
        {
            normalized = normalized[..^1];
        }

        return normalized.Split('\n');
    }

    /// <summary>Constructs the parsed record, reporting a cross-field inconsistency as a parse error.</summary>
    private static HarnessReplayRecord BuildRecord(
        string[] values,
        ImmutableArray<string> actions,
        ImmutableArray<ulong> hashes,
        int lineNumber)
    {
        try
        {
            return new HarnessReplayRecord(
                new ContentRevision(ParseGuid(values[0], 1, LeadingKeys[0])),
                ParseUInt64(values[1], 2, LeadingKeys[1]),
                new ZoneId(ParseGuid(values[2], 3, LeadingKeys[2])),
                new TickRate(ParseInt32(values[3], 4, LeadingKeys[3])),
                new Tick(ParseInt64(values[4], 5, LeadingKeys[4])),
                ParseInt32(values[5], 6, LeadingKeys[5]),
                ParseInt32(values[6], 7, LeadingKeys[6]),
                ParseUInt64(values[7], 8, LeadingKeys[7]),
                ParseUInt64(values[8], 9, LeadingKeys[8]),
                new HarnessSchemaHashes(
                    ParseHash(values[9], 10, LeadingKeys[9]),
                    ParseHash(values[10], 11, LeadingKeys[10])),
                actions,
                hashes);
        }
        catch (ArgumentException exception)
        {
            throw new HarnessReplayParseException(
                lineNumber,
                "tick-count",
                exception.Message);
        }
    }

    /// <summary>Rebuilds the hashed body from the lines before the fingerprint line.</summary>
    private static string JoinBody(string[] lines, int fingerprintIndex)
    {
        var body = new StringBuilder(lines.Length * 24);

        for (var index = 0; index < fingerprintIndex; index++)
        {
            body.Append(lines[index]).Append('\n');
        }

        return body.ToString();
    }

    /// <summary>Gets the key part of a line, for an error message.</summary>
    private static string KeyOf(string line)
    {
        var separator = line.IndexOf(':', StringComparison.Ordinal);
        return separator < 0 ? line : line[..separator];
    }

    /// <summary>Parses a tick hash line.</summary>
    private static ulong ParseTickHash(string line, int lineNumber)
    {
        var value = line[TickHashPrefix.Length..];

        if (!ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var hash))
        {
            throw new HarnessReplayParseException(
                lineNumber,
                "tick-hash",
                $"'{value}' is not an unsigned 64-bit state hash.",
                line);
        }

        return hash;
    }

    /// <summary>Parses a canonical GUID field.</summary>
    private static Guid ParseGuid(string value, int lineNumber, string key)
    {
        if (!Guid.TryParseExact(value, "D", out var guid))
        {
            throw new HarnessReplayParseException(
                lineNumber,
                key,
                $"'{value}' is not a canonical hyphenated GUID.",
                $"{key}:{value}");
        }

        return guid;
    }

    /// <summary>Parses a canonical hexadecimal hash field.</summary>
    private static ContentHash ParseHash(string value, int lineNumber, string key)
    {
        try
        {
            return ContentHash.Parse(value);
        }
        catch (FormatException exception)
        {
            throw new HarnessReplayParseException(lineNumber, key, exception.Message, $"{key}:{value}");
        }
    }

    /// <summary>Parses a non-negative decimal 32-bit field.</summary>
    private static int ParseInt32(string value, int lineNumber, string key)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result))
        {
            throw new HarnessReplayParseException(
                lineNumber,
                key,
                $"'{value}' is not a non-negative decimal 32-bit integer.",
                $"{key}:{value}");
        }

        return result;
    }

    /// <summary>Parses a non-negative decimal 64-bit field.</summary>
    private static long ParseInt64(string value, int lineNumber, string key)
    {
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result))
        {
            throw new HarnessReplayParseException(
                lineNumber,
                key,
                $"'{value}' is not a non-negative decimal 64-bit integer.",
                $"{key}:{value}");
        }

        return result;
    }

    /// <summary>Parses a non-negative decimal unsigned 64-bit field.</summary>
    private static ulong ParseUInt64(string value, int lineNumber, string key)
    {
        if (!ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result))
        {
            throw new HarnessReplayParseException(
                lineNumber,
                key,
                $"'{value}' is not a non-negative decimal unsigned 64-bit integer.",
                $"{key}:{value}");
        }

        return result;
    }
}
