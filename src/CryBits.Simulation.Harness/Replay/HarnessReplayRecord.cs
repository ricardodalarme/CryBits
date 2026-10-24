using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Harness.Hashing;
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace CryBits.Simulation.Harness.Replay;

/// <summary>
/// The replayable record of one harness run.
/// </summary>
/// <remarks>
/// <para>
/// A record pins everything needed to decide whether two runs describe the same simulation: the content
/// revision, the world seed, the zone, the tick rate, the start tick, the tick count, both schema hashes, the
/// canonical command log, and the expected state hash of every tick. The final hash is the last expected hash.
/// </para>
/// <para>
/// <see cref="Fingerprint"/> is the SHA-256 identity of the canonical text form. It is the cross-process and
/// cross-operating-system corpus hook: two machines that agree on a record agree on the exact hex fingerprint,
/// and a mismatch is a hard determinism failure rather than a formatting difference.
/// </para>
/// </remarks>
public sealed class HarnessReplayRecord
{
    /// <summary>Initializes a replay record.</summary>
    /// <param name="contentRevision">The content revision the run was simulated against.</param>
    /// <param name="worldSeed">The world seed of the run.</param>
    /// <param name="zone">The simulated zone.</param>
    /// <param name="rate">The fixed tick rate.</param>
    /// <param name="startTick">The first simulated tick.</param>
    /// <param name="tickCount">The number of simulated ticks.</param>
    /// <param name="schemaHashes">The content and component schema identities.</param>
    /// <param name="commandLog">The canonical scenario action log.</param>
    /// <param name="tickHashes">The expected state hash of every tick, in simulated order.</param>
    /// <exception cref="ArgumentException">An array is the default value or the tick count disagrees with the hash count.</exception>
    public HarnessReplayRecord(
        ContentRevision contentRevision,
        ulong worldSeed,
        ZoneId zone,
        TickRate rate,
        Tick startTick,
        int tickCount,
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

        ContentRevision = contentRevision;
        WorldSeed = worldSeed;
        Zone = zone;
        Rate = rate;
        StartTick = startTick;
        TickCount = tickCount;
        SchemaHashes = schemaHashes;
        CommandLog = commandLog;
        TickHashes = tickHashes;
        Fingerprint = ComputeFingerprint();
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

    /// <summary>Gets the content and component schema identities of the run.</summary>
    public HarnessSchemaHashes SchemaHashes { get; }

    /// <summary>Gets the canonical scenario action log.</summary>
    public ImmutableArray<string> CommandLog { get; }

    /// <summary>Gets the expected state hash of every tick, in simulated order.</summary>
    public ImmutableArray<ulong> TickHashes { get; }

    /// <summary>Gets the SHA-256 identity of the canonical text form of the record.</summary>
    public ContentHash Fingerprint { get; }

    /// <summary>Gets the expected fingerprint of the final simulated state, or zero for an empty run.</summary>
    public ulong FinalHash => TickHashes.Length == 0 ? 0 : TickHashes[TickHashes.Length - 1];

    /// <summary>Writes the record as canonical, line-oriented text.</summary>
    /// <returns>A stable text form suitable for a determinism corpus file or a diff.</returns>
    /// <remarks>
    /// Only invariant formatting is used, so the text is byte-identical in every process and culture. The
    /// fingerprint is the last line so a corpus checker can compare one line instead of the whole file.
    /// </remarks>
    public string ToCanonicalText()
    {
        var text = new StringBuilder();
        text.Append("harness-replay/1\n");
        AppendLine(text, "content-revision", ContentRevision.Value.ToString());
        AppendLine(text, "world-seed", WorldSeed.ToString(CultureInfo.InvariantCulture));
        AppendLine(text, "zone", Zone.Value.ToString());
        AppendLine(text, "tick-rate", Rate.Hertz.ToString(CultureInfo.InvariantCulture));
        AppendLine(text, "start-tick", StartTick.Value.ToString(CultureInfo.InvariantCulture));
        AppendLine(text, "tick-count", TickCount.ToString(CultureInfo.InvariantCulture));
        AppendLine(text, "content-schema", SchemaHashes.ContentSchema.ToHex());
        AppendLine(text, "component-schema", SchemaHashes.ComponentSchema.ToHex());

        for (var index = 0; index < CommandLog.Length; index++)
        {
            AppendLine(text, "action", CommandLog[index]);
        }

        for (var index = 0; index < TickHashes.Length; index++)
        {
            AppendLine(text, "tick-hash", TickHashes[index].ToString(CultureInfo.InvariantCulture));
        }

        AppendLine(text, "fingerprint", Fingerprint.ToHex());
        return text.ToString();
    }

    /// <summary>Computes the fingerprint over the canonical text form.</summary>
    private ContentHash ComputeFingerprint()
    {
        var bytes = new List<byte>(512);

        AppendGuid(bytes, ContentRevision.Value);
        AppendUInt64(bytes, WorldSeed);
        AppendGuid(bytes, Zone.Value);
        AppendInt32(bytes, Rate.Hertz);
        AppendInt64(bytes, StartTick.Value);
        AppendInt32(bytes, TickCount);

        Span<byte> schema = stackalloc byte[ContentHash.Size];
        SchemaHashes.Combined.WriteTo(schema);
        bytes.AddRange(schema.ToArray());

        for (var index = 0; index < CommandLog.Length; index++)
        {
            var line = Encoding.UTF8.GetBytes(CommandLog[index]);
            AppendInt32(bytes, line.Length);
            bytes.AddRange(line);
        }

        for (var index = 0; index < TickHashes.Length; index++)
        {
            AppendUInt64(bytes, TickHashes[index]);
        }

        return ContentHash.From(bytes.ToArray());
    }

    /// <summary>Appends one canonical key/value line.</summary>
    private static void AppendLine(StringBuilder text, string key, string value)
    {
        text.Append(key);
        text.Append(':');
        text.Append(value);
        text.Append('\n');
    }

    /// <summary>Appends a GUID in its canonical byte layout.</summary>
    private static void AppendGuid(List<byte> bytes, Guid value)
    {
        Span<byte> buffer = stackalloc byte[16];
        _ = value.TryWriteBytes(buffer);
        bytes.AddRange(buffer.ToArray());
    }

    /// <summary>Appends a little-endian 32-bit value.</summary>
    private static void AppendInt32(List<byte> bytes, int value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        bytes.AddRange(buffer.ToArray());
    }

    /// <summary>Appends a little-endian 64-bit value.</summary>
    private static void AppendInt64(List<byte> bytes, long value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(buffer, value);
        bytes.AddRange(buffer.ToArray());
    }

    /// <summary>Appends a little-endian unsigned 64-bit value.</summary>
    private static void AppendUInt64(List<byte> bytes, ulong value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64LittleEndian(buffer, value);
        bytes.AddRange(buffer.ToArray());
    }
}
