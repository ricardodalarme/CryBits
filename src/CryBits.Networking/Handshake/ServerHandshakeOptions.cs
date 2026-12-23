using System.Collections.Immutable;
using CryBits.Core.Hashing;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Handshake;

/// <summary>Configuration of a server handshake.</summary>
/// <param name="Version">Protocol version this build speaks.</param>
/// <param name="ContractHash">Hash of this build's messages and components.</param>
/// <param name="SessionToken">Opaque session identity sent in <c>ServerHello</c>. Must not be empty.</param>
/// <param name="TickRate">Simulation ticks per second announced to the client.</param>
/// <param name="SnapshotRate">Snapshots per second announced to the client.</param>
/// <param name="ContentRevision">Live content revision the client must load.</param>
/// <param name="ContentManifestHash">Identity of the live content manifest.</param>
/// <param name="AssetCount">Number of assets in the live manifest.</param>
/// <param name="ServerTick">Simulation tick the server is at when the handshake starts.</param>
/// <param name="Capabilities">Capabilities this server offers.</param>
/// <param name="RequiredCapabilities">Capabilities this server requires the client to offer.</param>
/// <param name="Deadline">
/// Caller-supplied deadline for the current wait, in the caller's monotonic clock
/// units. <see cref="long.MaxValue"/> means no deadline.
/// </param>
/// <param name="Contract">This build's contract summary, to name a mismatch.</param>
/// <param name="ClockOffset">World ticks that had passed when this server's ticks started.</param>
/// <param name="TokenAuthenticated">Whether the verified connect token already established the account.</param>
public readonly record struct ServerHandshakeOptions(
    ProtocolVersion Version,
    ContentHash ContractHash,
    Guid SessionToken,
    ushort TickRate,
    ushort SnapshotRate,
    Guid ContentRevision,
    ContentHash ContentManifestHash,
    uint AssetCount,
    ulong ServerTick,
    ulong Capabilities,
    ulong RequiredCapabilities = 0,
    long Deadline = long.MaxValue,
    ImmutableArray<string> Contract = default,
    bool TokenAuthenticated = false,
    ulong ClockOffset = 0);
