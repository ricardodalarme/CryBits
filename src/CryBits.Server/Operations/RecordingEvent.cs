using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CryBits.Server.Operations;

/// <summary>
/// One line of a recording: an input the simulation received, or the state hash it reached. A recording is the
/// content revision and seed of a run, followed by these in tick order.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(RecordedJoin), "join")]
[JsonDerivedType(typeof(RecordedCommand), "command")]
[JsonDerivedType(typeof(RecordedLeave), "leave")]
[JsonDerivedType(typeof(RecordedHash), "hash")]
[JsonDerivedType(typeof(RecordedDay), "day")]
[JsonDerivedType(typeof(RecordedState), "state")]
public abstract record RecordingEvent(long Tick)
{
    /// <summary>How events are written and read.</summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web);
}

/// <summary>A character entered the world.</summary>
/// <param name="Tick">The tick that spawned it.</param>
/// <param name="Session">The session, which also orders commands of the same tick.</param>
/// <param name="Account">The owning account.</param>
/// <param name="Character">The character identity, which is also its entity key.</param>
/// <param name="Name">The character name.</param>
/// <param name="State">The saved state document it entered with.</param>
public sealed record RecordedJoin(long Tick, Guid Session, Guid Account, Guid Character, string Name, string State)
    : RecordingEvent(Tick);

/// <summary>A command frame the simulation took from a session.</summary>
/// <param name="Tick">The tick that took it.</param>
/// <param name="Session">The sending session.</param>
/// <param name="Channel">The transport channel.</param>
/// <param name="Sequence">The transport sequence.</param>
/// <param name="Payload">The frame.</param>
[SuppressMessage(
    "Performance",
    "CA1819:Properties should not return arrays",
    Justification = "The recording JSON stores the raw frame as one base64 value."
)]
public sealed record RecordedCommand(long Tick, Guid Session, int Channel, uint Sequence, byte[] Payload)
    : RecordingEvent(Tick);

/// <summary>A character left the world.</summary>
/// <param name="Tick">The tick that removed it.</param>
/// <param name="Session">The session that ended.</param>
public sealed record RecordedLeave(long Tick, Guid Session) : RecordingEvent(Tick);

/// <summary>The day changed, as daily quests count days.</summary>
/// <param name="Tick">The first tick that saw the day.</param>
/// <param name="Day">Days since the Unix epoch.</param>
public sealed record RecordedDay(long Tick, int Day) : RecordingEvent(Tick);

/// <summary>The state of every zone after a tick.</summary>
/// <param name="Tick">The tick.</param>
/// <param name="Value">The state hash.</param>
public sealed record RecordedHash(long Tick, ulong Value) : RecordingEvent(Tick);

/// <summary>State that belongs to no entity, as the run started with it.</summary>
/// <param name="Tick">The first tick of the recording.</param>
/// <param name="Key">The name the state is saved under.</param>
/// <param name="Data">The saved text.</param>
public sealed record RecordedState(long Tick, string Key, string Data) : RecordingEvent(Tick);
