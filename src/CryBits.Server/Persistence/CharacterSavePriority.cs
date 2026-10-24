using CryBits.Persistence.Models;

namespace CryBits.Server.Persistence;

/// <summary>
/// The urgency of a character save as the tick sees it.
/// </summary>
/// <remarks>
/// The order is the write order: a host shutdown and a disconnect must be written before a routine dirty
/// tick, and a periodic checkpoint yields to everything. Lower values win, and the values are stable
/// within the process only; this is not wire data.
/// </remarks>
public enum CharacterSavePriority
{
    /// <summary>The host is shutting down.</summary>
    Shutdown = 0,

    /// <summary>The player disconnected.</summary>
    Disconnect = 1,

    /// <summary>The character changed during the tick.</summary>
    Dirty = 2,

    /// <summary>A periodic checkpoint of an unchanged character.</summary>
    Periodic = 3,
}

/// <summary>
/// One immutable snapshot waiting for its debounce deadline.
/// </summary>
/// <param name="Record">The durable record to write. It is never read back by the simulation.</param>
/// <param name="Priority">The urgency of the write.</param>
public readonly record struct CharacterSaveRequest(CharacterRecord Record, CharacterSavePriority Priority);
