using CryBits.Core.Hashing;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Handshake;

/// <summary>Configuration of a client handshake.</summary>
/// <param name="Version">Protocol version this build speaks.</param>
/// <param name="SchemaHash">Schema identity this build was generated from.</param>
/// <param name="ClientVersion">Human-readable client build string sent in <c>ClientHello</c>.</param>
/// <param name="ContentRevision">Content revision the client currently has on disk.</param>
/// <param name="Capabilities">Capabilities this client offers.</param>
/// <param name="RequiredCapabilities">Capabilities this client requires the server to offer.</param>
/// <param name="Deadline">
/// Caller-supplied deadline for the current wait, in the caller's monotonic clock
/// units. <see cref="long.MaxValue"/> means no deadline.
/// </param>
public readonly record struct ClientHandshakeOptions(
    ProtocolVersion Version,
    ContentHash SchemaHash,
    string ClientVersion,
    Guid ContentRevision,
    ulong Capabilities,
    ulong RequiredCapabilities = 0,
    long Deadline = long.MaxValue);
