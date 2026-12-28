using CryBits.Contracts.Modules;

namespace CryBits.Networking.Messages;

/// <summary>A player's module command, addressed by the game's own contract number.</summary>
/// <param name="Actor">The session-scoped alias of the acting player.</param>
/// <param name="Sequence">The frame sequence the command was sent with.</param>
/// <param name="Contract">The command number in the game's <c>GameModel.Commands</c>.</param>
/// <param name="Payload">The command encoded by its generated serializer.</param>
[Message("crybits.module_command")]
public readonly partial record struct ModuleCommand(
    uint Actor,
    uint Sequence,
    ushort Contract,
    ReadOnlyMemory<byte> Payload
);

/// <summary>A module event the server sends to one player or to every observer of the zone.</summary>
/// <param name="Contract">The event number in the game's <c>GameModel.Events</c>.</param>
/// <param name="Target">The session-scoped alias of the player the event names, or zero for a zone event.</param>
/// <param name="Audience">Zero for every observer of the zone, one for the named player only.</param>
/// <param name="Tick">The authoritative tick the fact belongs to.</param>
/// <param name="Payload">The event encoded by its generated serializer.</param>
[Message("crybits.module_event")]
public readonly partial record struct ModuleEvent(
    ushort Contract,
    uint Target,
    byte Audience,
    ulong Tick,
    ReadOnlyMemory<byte> Payload
);
