# Protocol & Transport

## 1. Purpose & Scope

`CryBits.Protocol` defines the wire contract between server, client, and editors: the packet marker interfaces, the concrete packet records, the serializer facade, the handler attribute, and the numeric tag registries that map bytes to types. `CryBits.Transport` moves opaque `byte[]` payloads between peers and knows nothing about packets.

This document covers `src/CryBits.Protocol` (23 source files, 492 lines) and `src/CryBits.Transport` (6 source files, 239 lines). It does **not** cover packet dispatch implementation inside the host (`CryBits.Host/Network/PacketDispatcher.cs`, `CryBits.Host/Ingress/IntentIngress.cs`), the client-side dispatcher (`CryBits.Client.Framework/Network/PacketDispatcher.cs`), the replication encoder/applier (`CryBits.Host/Replication/DeltaEncoder.cs`, `CryBits.Client/Replication/SnapshotApplier.cs`), or the intents themselves (`CryBits.Simulation/Intents/**`) — those are cited here only to establish how protocol types are produced and consumed.

## 2. Position in the Architecture

```
CryBits.Definitions
        ▲
        │ (packet fields embed definition records)
CryBits.Protocol ────────────┐
        ▲                    │
        │                    │
CryBits.Simulation ──► CryBits.Host ──► CryBits.Server
        ▲                    │
        │                    ▼
CryBits.Client.Framework ──► CryBits.Client / CryBits.Client.Launcher / CryBits.Editors
                             │
                    CryBits.Transport (LiteNetLib only)
```

| Relationship | Evidence |
|---|---|
| `Protocol` references `Definitions` only (plus MemoryPack) | `src/CryBits.Protocol/CryBits.Protocol.csproj:13-19` |
| `Transport` references `LiteNetLib` only — it has no reference to `Protocol` or `Definitions` | `src/CryBits.Transport/CryBits.Transport.csproj:13-15` |
| `Simulation` references `Protocol` (for `ComponentTypeRegistry`) | `src/CryBits.Simulation/CryBits.Simulation.csproj:19`, `src/CryBits.Simulation/ComponentTypes.cs:1` |
| `Host` references `Protocol` + `Transport` | `src/CryBits.Host/CryBits.Host.csproj:24-26` |
| `Client.Framework`, `Client`, `Client.Launcher`, `Editors`, `Server` all reference both | respective `.csproj` files |

Process placement:

| Process | Protocol role | Transport used |
|---|---|---|
| `CryBits.Server` (`src/CryBits.Server/Server.cs`) | Deserializes `IClientPacket`, serializes `IServerPacket` | `UdpTransport` (`src/CryBits.Server/Program.cs:92`) |
| `CryBits.Client` (game) | Both directions | `UdpClientTransport` (declared in `CryBits.Client.Framework`, not in `CryBits.Transport`) |
| `CryBits.Client.Launcher` offline mode | Both directions in one process | `LoopbackPair` (`src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:46`) |
| `CryBits.Client.Launcher` online mode | Client side | `UdpClientTransport` (`src/CryBits.Client.Launcher/LauncherApp.cs:45`) |
| `CryBits.Editors` | Client side + content write packets | `UdpClientTransport` (`src/CryBits.Editors/Program.cs:29`) |

## 3. Key Concepts & Vocabulary

| Term | Definition | Where defined |
|---|---|---|
| Packet | A `[MemoryPackable]` record/class implementing `IClientPacket` or `IServerPacket`. | `src/CryBits.Protocol/Packets/IPacket.cs:3`, `Packets/Client/IClientPacket.cs:25`, `Packets/Server/IServerPacket.cs:31` |
| Union tag | The numeric id MemoryPack writes before a packet body to identify its concrete type; assigned per interface via `[MemoryPackUnion(tag, type)]`. | `Packets/Client/IClientPacket.cs:6-24`, `Packets/Server/IServerPacket.cs:6-30` |
| Handler | A method marked `[PacketHandler]` whose parameter type selects the packet it receives. | `PacketHandlerAttribute.cs:3-6` |
| Intent | A player command (move, attack, trade…), carried as `IntentPacket` = one byte tag + raw MemoryPack body. | `Packets/Client/IntentPacket.cs:6-9` |
| Component tag | One byte identifying a Simulation component type inside replication payloads. | `Serialization/ComponentTypeRegistry.cs:8-15` |
| Component blob | `ComponentData.Data` — a complete MemoryPack-serialized component instance, tagged by `ComponentData.Tag`. | `Packets/ComponentData.cs:6-9` |
| Keyframe | Full snapshot of every entity on a map (used at join). | `Packets/Server/KeyframePacket.cs:6-19` |
| Delta | Per-tick set of changed components, removals, and removed entities relative to the client's last acknowledged tick. | `Packets/Server/DeltaPacket.cs:6-29` |
| Baseline tick | `DeltaPacket.BaselineTick` = the observer's last acknowledged tick; client requests a keyframe if it is ahead of locally applied state. | `Packets/Server/DeltaPacket.cs:9`; `src/CryBits.Client/Replication/SnapshotApplier.cs:47-51` |
| Chunk payload | Tiles for one `ChunkCoord` plus overrides, with tiles as a nested serialized blob. | `Packets/Server/ChunkPackets.cs:7-17` |
| Session id | Server-side `Guid` that the transport assigns to a peer; unrelated to entity ids or account ids. | `src/CryBits.Transport/Udp/UdpTransport.cs:33` |
| Delivery channel | Four-value enum forwarded to LiteNetLib as a `DeliveryMethod`. | `src/CryBits.Transport/DeliveryChannel.cs:3-9` |
| Loopback | In-process pair of transports over `System.Threading.Channels` used by the embedded host. | `src/CryBits.Transport/Transports/LoopbackPair.cs:5-19` |

## 4. Directory & File Map

### `src/CryBits.Protocol`

| File | Lines | Responsibility |
|---|---|---|
| `PacketSerializer.cs` | 12 | Thin static facade over `MemoryPackSerializer.Serialize/Deserialize`. |
| `PacketHandlerAttribute.cs` | 6 | Method-only marker attribute, `Inherited = false`. |
| `Packets/IPacket.cs` | 3 | Empty marker interface. |
| `Packets/ComponentData.cs` | 10 | `(byte Tag, byte[] Data)` component blob. |
| `Packets/Client/IClientPacket.cs` | 25 | Client→server union interface, tags 0–18. |
| `Packets/Client/AckPacket.cs` | 9 | `LastReceivedTick`. |
| `Packets/Client/AuthClientPackets.cs` | 18 | `ConnectPacket`, `RegisterPacket`. |
| `Packets/Client/CharacterClientPackets.cs` | 28 | `CreateCharacterPacket`, `CharacterUsePacket`, `CharacterCreatePacket`, `CharacterDeletePacket`. |
| `Packets/Client/ContentClientPackets.cs` | 60 | Five `Write*Packet` (editor → server content upload) and six `Request*Packet`. |
| `Packets/Client/IntentPacket.cs` | 10 | `IntentTag` + raw intent bytes. |
| `Packets/Server/IServerPacket.cs` | 31 | Server→client union interface, tags 0–24. |
| `Packets/Server/AccountServerPackets.cs` | 32 | `CreateCharacterPacket`, `CharactersPacket` (+`PacketsTempCharacter`), `JoinPacket`, `JoinGamePacket`. |
| `Packets/Server/AuthServerPackets.cs` | 12 | `ConnectPacket`, `AlertPacket`. |
| `Packets/Server/ChatServerPackets.cs` | 10 | `MessagePacket`. |
| `Packets/Server/ContentServerPackets.cs` | 50 | `MapPacket`, `MapsPacket`, `MapRevisionPacket`, `ClassesPacket`, `NpcsPacket`, `ItemsPacket`, `ShopsPacket`. |
| `Packets/Server/ChunkPackets.cs` | 26 | `ChunkPayload`, `ChunkRevisionPacket`. |
| `Packets/Server/DeltaPacket.cs` | 29 | `DeltaPacket`, `EntityDelta`, `DeltaAction`. |
| `Packets/Server/KeyframePacket.cs` | 26 | `KeyframePacket`, `KeyframeEntity`, `EntityKind`. |
| `Packets/Server/PartyServerPackets.cs` | 15 | `PartyPacket`, `PartyInvitationPacket`. |
| `Packets/Server/ShopServerPackets.cs` | 9 | `ShopOpenPacket`. |
| `Packets/Server/TradeServerPackets.cs` | 35 | `TradePacket`, `TradeInvitationPacket`, `TradeStatePacket`, `TradeOfferPacket` (+`PacketsTradeOfferItem`). |
| `Serialization/ComponentTypeRegistry.cs` | 16 | Bidirectional `Type ↔ byte` registration for replication components. |
| `Serialization/IntentRegistry.cs` | 20 | Bidirectional `Type ↔ byte` registration for intents. |

### `src/CryBits.Transport`

| File | Lines | Responsibility |
|---|---|---|
| `DeliveryChannel.cs` | 9 | `ReliableOrdered`, `ReliableUnordered`, `Sequenced`, `ReliableSequenced`. |
| `Abstractions/ITransport.cs` | 14 | Server-side: start/stop/poll, send/disconnect by session `Guid`, three events. |
| `Abstractions/IClientTransport.cs` | 17 | Client-side: connect/disconnect/poll, send, `IsConnected`, `Latency`, three events. |
| `Udp/UdpTransport.cs` | 80 | LiteNetLib server: key-gated admission, peer↔`Guid` map, receive recycling. |
| `Transports/LoopbackTransport.cs` | 99 | `LoopbackServerTransport` + `LoopbackClientTransport` over channels. |
| `Transports/LoopbackPair.cs` | 20 | Wires two unbounded channels into a connected server/client pair. |

## 5. Core Types

### 5.1 Packet hierarchy

```csharp
public interface IPacket;                       // marker only, no members

[MemoryPackable]
[MemoryPackUnion(0, typeof(IntentPacket))]
… [MemoryPackUnion(18, typeof(AckPacket))]
public partial interface IClientPacket : IPacket;

[MemoryPackable]
[MemoryPackUnion(0, typeof(CreateCharacterPacket))]
… [MemoryPackUnion(24, typeof(DeltaPacket))]
public partial interface IServerPacket : IPacket;
```

- Both union interfaces are `partial interface` and `[MemoryPackable]`; this is what makes polymorphic serialization possible (§5.3).
- Union tag numbers are independent namespaces: tag `0` is `IntentPacket` on the client interface and `CreateCharacterPacket` on the server interface.
- Concrete packets are `partial class`/`partial struct` with **public fields**, not properties: e.g. `AckPacket.LastReceivedTick`, `IntentPacket.IntentTag` (`AckPacket.cs:8`, `IntentPacket.cs:8`). Field declaration order is the body layout.
- Two packet names exist in both namespaces with different shapes: `Client.ConnectPacket` vs `Server.ConnectPacket`, and `Client.CreateCharacterPacket` vs `Server.CreateCharacterPacket` (`AuthClientPackets.cs:6`, `AuthServerPackets.cs:6`, `CharacterClientPackets.cs:7`, `AccountServerPackets.cs:6`).

### 5.2 `PacketHandlerAttribute`

```csharp
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class PacketHandlerAttribute : Attribute { }
```

Carries no data. The packet type is inferred from the method parameter; the direction is inferred from which dispatcher scans the method (`IClientPacket` on the host, `IServerPacket` on clients/editors).

### 5.3 `PacketSerializer` and the exact polymorphic mechanism

```csharp
public static class PacketSerializer
{
    public static byte[] Serialize<T>(T value) => MemoryPackSerializer.Serialize(value);

    public static T Deserialize<T>(byte[] data) where T : class =>
        MemoryPackSerializer.Deserialize<T>(data) ??
        throw new InvalidOperationException("Deserialization returned null");
}
```

The facade itself adds nothing: **the tagging is done by MemoryPack's generated union formatter for `IClientPacket`/`IServerPacket`**, driven by the `[MemoryPackUnion]` attributes.

Serialization path:

1. `T` is inferred from the call site's static type. Every in-repo call site passes an interface-typed value or an explicit type argument:
   - `Connection.SendPacket<T>` calls `PacketSerializer.Serialize<IClientPacket>(packet)` (`src/CryBits.Client.Framework/Network/Connection.cs:36`).
   - `PackageSender.ToPlayer/ToAll/ToMap(IServerPacket packet, …)` calls `Serialize(packet)`, so `T = IServerPacket` (`src/CryBits.Host/Network/PackageSender.cs:13-45`).
   - Replication bypasses the facade but keeps the interface type: `MemoryPackSerializer.Serialize<IServerPacket>(delta)` (`src/CryBits.Host/Replication/DeltaReplicator.cs:69,90,98`), `Serialize<Protocol.Packets.Server.IServerPacket>(payload)` (`src/CryBits.Host/Services/CharacterService.cs:255`).
2. Because `T` is the union interface, the generated formatter writes a **union header containing the tag**, then delegates to the concrete type's formatter for the body.
3. `Deserialize<IClientPacket>` / `Deserialize<IServerPacket>` reads that header, resolves the concrete type from the compile-time union map, and constructs it.

Wire layout, as observed with the pinned MemoryPack 1.21.4 (`Directory.Packages.props:22`):

```
packet := union-tag (1 byte, tags 0..249)  ||  concrete body
concrete body := memorypack object header (member count) || fields in declaration order
                  (base Definition members first for definition records)

tags >= 250 are encoded as byte 250 followed by a little-endian ushort
```

For an interface with `[MemoryPackUnion(0, typeof(A))]` and a 3-field `A`, serializing as the interface produced `00 03 …` (14 bytes) while serializing the concrete `A` produced `03 …` (13 bytes).

Limitations that follow from this mechanism (all verified against the source in scope):

| Limitation | Consequence |
|---|---|
| The tag is a function of the **static** type `T`. Passing a concrete packet instance to `PacketSerializer.Serialize<T>` with `T` inferred as the concrete class omits the tag. | A peer deserializing as the interface then reads the body's member-count byte as a tag and throws `MemoryPackSerializationException` ("Data read tag: N but not found in … MemoryPackUnion annotations"). No in-repo call site makes this mistake; the API permits it. |
| Union tags are compile-time constants baked into both assemblies. | Inserting, removing, or renumbering a `[MemoryPackUnion]` changes the ABI with no negotiation and no version field. |
| There is no envelope beyond the tag: no length, no checksum, no compression, no protocol version. | Framing is entirely LiteNetLib's; a corrupted length is undetectable at this layer. |
| `Deserialize<T>` only guards `null`. | Unknown tags/truncated data surface as MemoryPack exceptions from inside `Dispatch`, not as a dropped packet. |
| `Partial interface` unions require every member to be `[MemoryPackable]`. | Adding a packet without the attribute breaks the generated formatter; adding one without a union attribute makes it unserializable as the interface. |
| `PacketSerializer.Serialize` is non-allocating only in the sense of returning `byte[]`; every send allocates a fresh array. | `PackageSender.ToAll`/`ToMap` serialize once then share the array across sessions (`PackageSender.cs:29,37`); `ToPlayer` serializes per recipient. |

### 5.4 `ComponentData` and `ComponentTypeRegistry`

```csharp
[MemoryPackable]
public partial class ComponentData
{
    public byte Tag;
    public byte[] Data = [];
}
```

`Data` is the MemoryPack serialization of the component *concrete* type (no union tag). The registry maps the tag back to the type:

```csharp
public static class ComponentTypeRegistry
{
    public static void Register<T>(byte tag) where T : class;
    public static byte? Tag(Type type);   // null if unregistered
    public static Type Type(byte tag);    // throws KeyNotFoundException if unregistered
}
```

Registration is performed by `CryBits.Simulation.ComponentTypes.RegisterDefault()` (`src/CryBits.Simulation/ComponentTypes.cs:8-29`) plus one client-only registration in the launcher (`src/CryBits.Client.Launcher/LauncherApp.cs:99`, `src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:143`).

| Tag | Component | Registered by |
|---|---|---|
| 1 | `Position` | `ComponentTypes.RegisterDefault()` |
| 2 | `PlayerTag` | same |
| 3 | `NpcTag` | same |
| 4 | `Vitals` | same |
| 5 | `LevelComponent` | same |
| 6 | `AttributesComponent` | same |
| 7 | `PlayerAppearance` | same |
| 8 | `InventoryState` | same |
| 9 | `EquipmentState` | same |
| 10 | `HotbarState` | same |
| 11 | `AttackCooldown` | same |
| 12 | `NpcState` | same |
| 13 | `GroundItem` | same |
| 14 | `GroundItemTag` | same |
| 15 | `ShopState` | same |
| 16 | `XpShareComponent` | same |
| **17** | **unassigned** | — |
| 18 | `Components.NetworkId` (client-side component, `src/CryBits.Client/Components/NetworkId.cs:3`) | launcher only (`LauncherApp.cs:99`, `EmbeddedHostRunner.cs:143`); **not** in `RegisterDefault()` |
| 19 | `MapLoadingTag` | `RegisterDefault()` |
| 20 | `AttackHit` | `RegisterDefault()` |
| 21 | `CollidableTag` | `RegisterDefault()` |

Registry semantics: two plain `Dictionary` instances with no locking; `Register` overwrites both directions without removing a previous reverse entry, so re-registering a tag leaves the old type still mapping to that tag via `Tag(type)`. `Type(byte)` throws on an unknown tag, while `Tag(Type)` returns `null` and the host encoder skips untagged components (`src/CryBits.Host/Replication/DeltaEncoder.cs:39-40,53-54,85-86`).

### 5.5 `IntentRegistry`

Same two-dictionary shape, different method names:

```csharp
public static class IntentRegistry
{
    public static void Register<T>(byte tag);
    public static Type? GetTypeForTag(byte tag);   // null if unknown
    public static byte? GetTag(Type type);         // null if unknown
}
```

Populated identically in two places at process start: `src/CryBits.Server/Program.cs:32-56` and `src/CryBits.Client/Game.cs:120-144` (same 25 registrations in the same order).

| Tag | Intent | Tag | Intent |
|---|---|---|---|
| 1 | `MoveIntent` | 14 | `PartyAcceptIntent` |
| 2 | `AttackIntent` | 15 | `PartyDeclineIntent` |
| 3 | `AddPointIntent` | 16 | `PartyLeaveIntent` |
| 4 | `CollectItemIntent` | 17 | `TradeInviteIntent` |
| 5 | `DropItemIntent` | 18 | `TradeAcceptIntent` |
| 6 | `InventorySwapIntent` | 19 | `TradeDeclineIntent` |
| 7 | `InventoryUseIntent` | 20 | `TradeLeaveIntent` |
| 8 | `EquipmentRemoveIntent` | 21 | `TradeOfferIntent` |
| 9 | `HotbarAddIntent` | 22 | `TradeOfferStateIntent` |
| 10 | `HotbarSwapIntent` | 23 | `ShopBuyIntent` |
| 11 | `HotbarUseIntent` | 24 | `ShopSellIntent` |
| 12 | `ChatMessageIntent` | 25 | `ShopCloseIntent` |
| 13 | `PartyInviteIntent` | | |

No gaps. Intents themselves are `abstract record Intent(EntityId SourceEntityId)` with `[MemoryPackable]` concrete records (`src/CryBits.Simulation/Intents/Intent.cs:5`), and `Intent.SourceEntityId` uses a Simulation type — but the *protocol* only sees `byte[]`.

### 5.6 `DeliveryChannel`

```csharp
public enum DeliveryChannel : byte
{
    ReliableOrdered,     // 0
    ReliableUnordered,   // 1
    Sequenced,           // 2
    ReliableSequenced    // 3
}
```

Both UDP transports convert it with a raw cast: `peer.Send(data, (DeliveryMethod)delivery)` (`src/CryBits.Transport/Udp/UdpTransport.cs:69`, `src/CryBits.Client.Framework/Network/Transport/UdpClientTransport.cs:64`). LiteNetLib 2.1.4's `DeliveryMethod` ordinals differ:

| `DeliveryChannel` | Value | `(DeliveryMethod)` | Actual LiteNetLib mode |
|---|---|---|---|
| `ReliableOrdered` | 0 | `ReliableUnordered` | reliable, unordered |
| `ReliableUnordered` | 1 | `Sequenced` | unreliable, sequenced |
| `Sequenced` | 2 | `ReliableOrdered` | reliable, ordered |
| `ReliableSequenced` | 3 | `ReliableSequenced` | reliable, sequenced |

(Enum values verified against the pinned `LiteNetLib 2.1.4` package: `ReliableUnordered=0, Sequenced=1, ReliableOrdered=2, ReliableSequenced=3, Unreliable=4`.)

Observed usage:

| Channel requested | Call sites |
|---|---|
| `ReliableOrdered` (default) | all host content/chat/party/trade sends via `PackageSender` defaults (`PackageSender.cs:14,21,27,35`); keyframes and chunk payloads (`CharacterService.cs:256,265`; `DeltaReplicator.cs:91,99`; `EventFanout.cs:58`); client `Connection.SendPacket` default (`Connection.cs:33`) |
| `ReliableUnordered` | editor `Request*` packets (`src/CryBits.Editors/Network/PackageSender.cs:18,21,23,24,25`); client `RequestMapPacket` (`src/CryBits.Client/Network/Senders/ContentSender.cs:10`) |
| `Sequenced` | client `IntentPacket` (`src/CryBits.Client/Network/Senders/IntentSender.cs:19`); server `DeltaPacket` (`DeltaReplicator.cs:70`) |
| `ReliableSequenced` | no call site |

Note the resulting double inversion: intents are labelled `Sequenced` but travel as LiteNetLib `ReliableOrdered`; deltas are labelled `Sequenced` and travel as `ReliableOrdered`; content labelled `ReliableOrdered` travels `ReliableUnordered`; `ReliableUnordered` requests travel as `Sequenced`. The loopback transports ignore the channel entirely.

### 5.7 `ITransport` / `IClientTransport`

```csharp
public interface ITransport
{
    void Start(int port, string gameName, byte maxPlayers);
    void Stop();
    void Poll();
    void Send(Guid sessionId, byte[] data, DeliveryChannel delivery);
    void Disconnect(Guid sessionId);

    event Action<Guid>? OnConnected;
    event Action<Guid>? OnDisconnected;
    event Action<Guid, byte[]>? OnDataReceived;
}

public interface IClientTransport
{
    void Connect(string address, int port, string key);
    void Disconnect();
    void Poll();
    void Send(byte[] data, DeliveryChannel delivery);
    bool IsConnected { get; }
    int Latency { get; }          // milliseconds

    event Action? OnConnected;
    event Action? OnDisconnected;
    event Action<byte[]>? OnDataReceived;
}
```

Both are poll-driven (no async, no background receive thread inside the abstraction) and both deliver whole payloads. Neither interface mentions packets: transport is protocol-agnostic and deals only in `byte[]`.

### 5.8 `UdpTransport` (server, LiteNetLib)

```csharp
public sealed class UdpTransport : ITransport
{
    private EventBasedNetListener? _listener;
    private NetManager? _device;
    private readonly Dictionary<Guid, NetPeer> _peers = [];
    public bool IsRunning => _device is { IsRunning: true };
}
```

`Start(port, gameName, maxPlayers)` (`UdpTransport.cs:18-56`) creates a **new** `EventBasedNetListener` and `NetManager` each call (no guard against double-start), then wires:

| LiteNetLib event | Wiring |
|---|---|
| `ConnectionRequestEvent` | Accept if `_device.ConnectedPeersCount < maxPlayers`, using `request.AcceptIfKey(gameName)`; otherwise `request.Reject()` (`:23-29`) |
| `PeerConnectedEvent` | Generate `Guid.NewGuid()` as session id, store `_peers[sessionId] = peer`, raise `OnConnected(sessionId)` (`:31-36`) |
| `PeerDisconnectedEvent` | Linear search `_peers` for the peer, remove, raise `OnDisconnected(key)` (`:38-44`) |
| `NetworkReceiveEvent` | Linear search for the peer, `reader.GetRemainingBytes()`, raise `OnDataReceived(key, bytes)`, `reader.Recycle()` (`:46-53`) |

`Poll()` is `_device.PollEvents()` (`:64`). `Send` looks up the session and casts the channel (§5.6); unknown session ids are silently dropped. `Disconnect(sessionId)` calls `peer.Disconnect()` **and immediately removes the mapping** (`:72-79`), so the subsequent `PeerDisconnectedEvent` cannot find the peer and `OnDisconnected` is not raised for explicit disconnects. `Stop()` calls `NetManager.Stop()`, clears `_peers`, and raises no events (`:58-62`).

Framing: none at this layer. One `Send(byte[])` equals one LiteNetLib message equals one `NetworkReceiveEvent`; the received buffer is copied out with `GetRemainingBytes()`.

Peer lifecycle as observed: connect request → key check + capacity check → `PeerConnectedEvent` → new session `Guid` → traffic → either `PeerDisconnectedEvent` (remote drop, event raised) or `Disconnect()` (mapping removed first, no event).

The client counterpart `UdpClientTransport` lives in `CryBits.Client.Framework/Network/Transport/UdpClientTransport.cs:7-66`, outside the `Transport` assembly. It owns its own `EventBasedNetListener`/`NetManager`, records `Latency` from `NetworkLatencyUpdateEvent` (`:40`), and performs a **blocking** connect: `Start()`, `Connect(address, port, key)`, then busy-polls `PollEvents()` for up to 1000 ms waiting for `IsConnected` (`:45-52`).

### 5.9 `LoopbackServerTransport` / `LoopbackClientTransport` / `LoopbackPair`

`LoopbackPair` creates two unbounded `Channel<byte[]>` instances (`SingleReader = true, SingleWriter = false`) and hands the opposite ends to the two transports (`LoopbackPair.cs:10-19`). No copy, no delay, no framing.

`LoopbackServerTransport` (`LoopbackTransport.cs:6-53`):

| Member | Behaviour |
|---|---|
| session id | Fixed constant `11111111-1111-1111-1111-111111111111` (`:10`) |
| `Start` | Sets `IsRunning` and **immediately raises `OnConnected(LocalSessionId)`** (`:24-29`); `port`, `gameName`, `maxPlayers` ignored |
| `Poll` | Drains the client→server channel while `IsRunning`, raising `OnDataReceived` per item (`:38-42`) |
| `Send` | Writes to the server→client channel; `sessionId` and `delivery` ignored (`:44-47`) |
| `Disconnect` | Delegates to `Stop()`, which raises `OnDisconnected` (`:31-36,49-52`) |

`LoopbackClientTransport` (`:55-99`): `Latency => 0`; `Connect` sets `IsConnected` and raises `OnConnected` synchronously (`:74-79`); `Send` writes only when `IsConnected` is true, otherwise it **silently drops** (`:94-98`); `Poll` drains server→client (`:88-92`).

## 6. Execution Model / Control Flow

### 6.1 Server inbound

`WorldHost.Tick()` calls `Transport.Poll()` once per tick, before the simulation systems run (`src/CryBits.Host/Core/WorldHost.cs:45-53`). Tick rate is 20/s (`src/CryBits.Simulation/SimulationConstants.cs:5`), so inbound traffic is drained every 50 ms. The tick body is wrapped in a try/catch that logs and continues (`src/CryBits.Host/Scheduling/TickDriver.cs:13-21`); an exception thrown during `Poll()` therefore aborts the remainder of that tick.

```
LiteNetLib thread (during PollEvents)
  NetworkReceiveEvent
    → GetRemainingBytes(), Recycle()
    → OnDataReceived(sessionId, bytes)
        → Server.OnSessionDataReceived              (src/CryBits.Server/Server.cs:121-126)
            → SessionManager.Find(id)
            → PacketDispatcher.Dispatch(session, data)   (src/CryBits.Host/Network/PacketDispatcher.cs:43-52)
                → PacketSerializer.Deserialize<IClientPacket>(data)
                → _handlers[packet.GetType()](session, packet)
```

Registration happens once at startup: `Server.StartAsync` resolves `IEnumerable<object> packetHandlers` (the services registered as `object` in `src/CryBits.Server/Program.cs:124-128`) and calls `dispatcher.Register(handler)` for each (`Server.cs:58-60`). `Register` reflects over instance methods (`Public|NonPublic`) carrying `[PacketHandler]`, requires a parameter assignable to `IClientPacket`, rejects duplicates with an exception, and compiles two shapes of delegate (`src/CryBits.Host/Network/PacketDispatcher.cs:18-93`):

| First handler parameter | Generated behaviour |
|---|---|
| `Session` | Call `handler(session, (T)packet)`. |
| `EntityId` | If `session.Character.HasValue`, call `handler(session.Character.Value, (T)packet)`; otherwise do nothing. |

Any other first parameter type throws at registration (`:90-92`). Dispatch is a dictionary lookup by the packet's **exact runtime type**; a handler registered for a base class is never invoked. Unknown types are logged as warnings and dropped (`:50-51`).

### 6.2 Server outbound

Senders call `PackageSender`, which serializes as `IServerPacket` and hands the bytes to the transport:

```
PackageSender.ToPlayer(session, packet)  → Serialize(packet) → transport.Send(session.Id, bytes, delivery)
PackageSender.ToAll(packet)              → serialize once → send to every session with IsPlaying
PackageSender.ToMap(mapId, packet)       → serialize once → send to sessions whose Position.MapId matches
```

(`src/CryBits.Host/Network/PackageSender.cs:13-46`.)

Two subsystems bypass `PackageSender` and write to `ITransport` directly: `DeltaReplicator` (delta/chunk/revision) and `CharacterService.Join` (initial chunks + keyframe) — both call `MemoryPackSerializer.Serialize<IServerPacket>` themselves (`DeltaReplicator.cs:69,90,98`, `CharacterService.cs:255,264`).

### 6.3 Client inbound

```
client loop: connection.Poll()                    (src/CryBits.Client.Launcher/LauncherApp.cs:62; src/CryBits.Editors/Logic/Loop.cs:42)
  → transport.Poll()  (UdpClientTransport.PollEvents / LoopbackClientTransport channel drain)
  → OnDataReceived(bytes)
  → PacketDispatcher.Dispatch(bytes)              (src/CryBits.Client.Framework/Network/PacketDispatcher.cs:62-75)
      → PacketSerializer.Deserialize<IServerPacket>(bytes)
      → _handlers.TryGetValue(packet.GetType()) → handler(packet)
```

The client dispatcher is `static`, process-global, with a `Dictionary<Type, Action<IServerPacket>>` and a public `Unregister(object)` (`PacketDispatcher.cs:14,48-60`). It differs from the host dispatcher:

| Aspect | Host dispatcher | Client dispatcher |
|---|---|---|
| Lifetime | instance, DI singleton | `static`, shared across sessions in the process |
| Duplicate handler | throws at registration | `Console.WriteLine` warning, last registration wins (`:37-39`) |
| Extra handler parameters | rejected (only `Session`/`EntityId` + packet) | filled with `Expression.Default(paramType)` (`:86-90`) |
| Handler exception | propagates | caught and printed to `Console` (`:67-74`) |
| Unknown packet type | logged warning | silently ignored (no `else`) |
| Deserialization failure | propagates (caught per-tick by `TickDriver`) | propagates out of `Dispatch` to the caller's `Poll` |

Subscription is done by `Connection.Start`, which attaches `OnDisconnected` and `OnDataReceived` (`src/CryBits.Client.Framework/Network/Connection.cs:20-25`); the `OnConnected` subscription is an empty lambda (`:22`).

### 6.4 Offline / embedded host

`EmbeddedHostRunner.Start()` impersonates the server inside the launcher process (`src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:44-138`):

1. `new LoopbackPair()`; `new PackageSender(pair.Server, sessions, entities)`.
2. Builds `DeltaReplicator`/`EventFanout` against `pair.Server`, then `WorldHost`.
3. `pair.Server.Start(0, Config.GameName, 1)` (`:86`) — this synchronously raises `OnConnected` for the fixed loopback session.
4. Builds an **instance** host `PacketDispatcher` and registers `AuthService`, `CharacterService`, `AckHandler`, `IntentIngress` (`:98-116`).
5. Starts the tick loop on a thread-pool thread (`:121`).
6. Subscribes `OnConnected`/`OnDisconnected`/`OnDataReceived` (`:124-134`).
7. Exposes `ClientConnection = new Connection(pair.Client)` (`:137`).

The client application then drives `Connection.Poll()` from its render loop, so both halves of the pipe are pumped by two different loops in one process.

### 6.5 Acknowledgement cadence

The client sends `AckPacket` from `AckSystem` every 0.2 s, carrying `ReplicationState.LastAppliedServerTick` (`src/CryBits.Client/Systems/Network/AckSystem.cs:8-17`, `src/CryBits.Client/Network/Senders/AckSender.cs:9-13`). The host stores it only if it is newer than the stored value (`src/CryBits.Host/Network/Handlers/AckHandler.cs:12`), and `DeltaEncoder` uses that value as both the component-version cutoff and `BaselineTick`.

## 7. Data Model

### 7.1 Client → server packets (`IClientPacket`, tags 0–18)

Union declaration: `src/CryBits.Protocol/Packets/Client/IClientPacket.cs:5-25`.

| Tag | Packet | Fields | When sent | Handled by |
|---|---|---|---|---|
| 0 | `IntentPacket` | `byte IntentTag`, `byte[] Data` | every player action; `Sequenced` channel (`IntentSender.cs:12-20`) | `IntentIngress.Handle` — `src/CryBits.Host/Ingress/IntentIngress.cs:20` |
| 1 | `ConnectPacket` | `string Username`, `string Password`, `bool IsClientAccess` | login/registration submit (`src/CryBits.Client/Network/Senders/AuthSender.cs:8-13`); editor login sets `IsClientAccess=true` (`src/CryBits.Editors/Network/PackageSender.cs:14-15`) | `AuthService.Connect` — `src/CryBits.Host/Services/AuthService.cs:26` |
| 2 | `RegisterPacket` | `string Username`, `string Password` | registration form (`AuthSender.cs:15-19`) | `AuthService.Register` — `AuthService.cs:100` |
| 3 | `CreateCharacterPacket` | `string Name`, `string ClassId`, `Gender Gender`, `short TextureNum` | character creation form; `ClassId` is `Guid.ToString()` (`src/CryBits.Client/Network/Senders/AccountSender.cs:9-16`) | `CharacterService.CreateCharacter` — `src/CryBits.Host/Services/CharacterService.cs:41` |
| 4 | `CharacterUsePacket` | `int CharacterIndex` | selecting a character (`AccountSender.cs:18-19`) | `CharacterService.CharacterUse` — `CharacterService.cs:110` |
| 5 | `CharacterCreatePacket` | none | "new character" button (`AccountSender.cs:21`) | `CharacterService.CharacterCreate` — `CharacterService.cs:122` |
| 6 | `CharacterDeletePacket` | `int CharacterIndex` | delete button (`AccountSender.cs:23-24`) | `CharacterService.CharacterDelete` — `CharacterService.cs:135` |
| 7 | `WriteClassesPacket` | `Dictionary<Guid, Class> Classes` | editor saves class content (`src/CryBits.Editors/Network/PackageSender.cs:26-27`) | `ContentService.WriteClasses` — `src/CryBits.Host/Services/ContentService.cs:22` |
| 8 | `WriteMapsPacket` | `Dictionary<Guid, Map> Maps` | editor saves maps | `ContentService.WriteMaps` — `ContentService.cs:38` |
| 9 | `WriteNpcsPacket` | `Dictionary<Guid, Npc> Npcs` | editor saves NPCs | `ContentService.WriteNpcs` — `ContentService.cs:65` |
| 10 | `WriteItemsPacket` | `Dictionary<Guid, Item> Items` | editor saves items | `ContentService.WriteItems` — `ContentService.cs:81` |
| 11 | `WriteShopsPacket` | `Dictionary<Guid, Shop> Shops` | editor saves shops | `ContentService.WriteShops` — `ContentService.cs:97` |
| 12 | `RequestClassesPacket` | none | editor requests classes (`PackageSender.cs:17-18`) | `ContentService.RequestClasses` — `ContentService.cs:113` |
| 13 | `RequestMapPacket` | `Guid Id`, `bool SendMap` | editor requests one map (`PackageSender.cs:20-21`); client re-requests after a map revision with `SendMap=true` (`src/CryBits.Client/Network/Senders/ContentSender.cs:9-10`) | `ContentService.RequestMap` — `ContentService.cs:119` |
| 14 | `RequestMapsPacket` | none | **no sender found in `src`** | `ContentService.RequestMaps` — `ContentService.cs:139` |
| 15 | `RequestNpcsPacket` | none | editor (`PackageSender.cs:23`) | `ContentService.RequestNpcs` — `ContentService.cs:145` |
| 16 | `RequestItemsPacket` | none | editor (`PackageSender.cs:24`) | `ContentService.RequestItems` — `ContentService.cs:151` |
| 17 | `RequestShopsPacket` | none | editor (`PackageSender.cs:25`) | `ContentService.RequestShops` — `ContentService.cs:157` |
| 18 | `AckPacket` | `long LastReceivedTick` | every 0.2 s (`AckSystem.cs:8-17`) | `AckHandler.Handle` — `src/CryBits.Host/Network/Handlers/AckHandler.cs:9` |

### 7.2 Server → client packets (`IServerPacket`, tags 0–24)

Union declaration: `src/CryBits.Protocol/Packets/Server/IServerPacket.cs:5-31`.

| Tag | Packet | Fields | When sent | Handled by |
|---|---|---|---|---|
| 0 | `CreateCharacterPacket` | none | no characters on account at login (`AuthService.cs:90-93`); registration (`:139`); "new character" request (`CharacterService.cs:131-132`) | client `AccountHandler.CreateCharacter` — `src/CryBits.Client/Network/Handlers/AccountHandler.cs:16` |
| 1 | `CharactersPacket` | `PacketsTempCharacter[] Characters` where `PacketsTempCharacter { string Name; short TextureNum; }` | login with existing characters (`AuthService.cs:88`), after deletion (`CharacterService.cs:146`) | client `AccountHandler.Characters` — `AccountHandler.cs:22` |
| 2 | `ConnectPacket` | none | successful client login (`AuthService.cs:96`) or successful editor login (`:79`) | client `AuthHandler.Connect` — `src/CryBits.Client/Network/Handlers/AuthHandler.cs:17`; editor `AuthHandler.Connect` — `src/CryBits.Editors/Network/Handlers/AuthHandler.cs:18` |
| 3 | `AlertPacket` | `string Message` | auth failures, name/password limits, character limit, deletion notice (`src/CryBits.Host/Network/Senders/AuthSender.cs:9-14`) | client `AuthHandler.Alert` — `AuthHandler.cs:11`; editor `AuthHandler.Alert` — editor `AuthHandler.cs:12` |
| 4 | `MessagePacket` | `string Text`, `int ColorArgb` | welcome message on join (`CharacterService.cs:272`); chat fan-out (`src/CryBits.Host/Network/Senders/ChatSender.cs:11-49`; `src/CryBits.Host/Replication/EventFanout.cs:27-32`) | client `ChatHandler.Message` — `src/CryBits.Client/Network/Handlers/ChatHandler.cs:10` |
| 5 | `MapsPacket` | `Dictionary<Guid, Map> List` | editor login (`AuthService.cs:74`) and `RequestMaps` (`ContentService.cs:142`) | editor `ContentHandler.Maps` — `src/CryBits.Editors/Network/Handlers/ContentHandler.cs:21`; **no game-client handler** |
| 6 | `MapPacket` | `Map Map` | join (`CharacterService.cs:245`); map request (`ContentService.cs:125,133`); warp (`EventFanout.cs:44`); editor map broadcast (`ContentService.cs:55,61`) | client `MapHandler.Map` — `src/CryBits.Client/Network/Handlers/MapHandler.cs:48`; editor `ContentHandler.Map` — editor `ContentHandler.cs:29` |
| 7 | `MapRevisionPacket` | `Guid MapId` | immediately after `MapPacket` on `PlayerWarpedEvent` (`EventFanout.cs:44-45`) | client `MapHandler.MapRevision` — `MapHandler.cs:23` |
| 8 | `PartyPacket` | `long[] MemberIds` | party leave/decline/update (`src/CryBits.Host/Services/Party/PartyService.cs:113,122,161`) | client `PartyHandler.Party` — `src/CryBits.Client/Network/Handlers/PartyHandler.cs:13` |
| 9 | `PartyInvitationPacket` | `string PlayerInvitation` | party invite (`PartyService.cs:59`) | client `PartyHandler.PartyInvitation` — `PartyHandler.cs:28` |
| 10 | `JoinGamePacket` | none | end of `CharacterService.Join`, after keyframe (`CharacterService.cs:271`) | client `AccountHandler.JoinGame` — `AccountHandler.cs:37` |
| 11 | `ClassesPacket` | `Dictionary<Guid, Class> List` | client login (`AuthService.cs:87`), registration (`:138`), character-create (`CharacterService.cs:131`), `RequestClasses` (`ContentService.cs:116`), editor write broadcast (`ContentService.cs:35`) | client `ContentHandler.Classes` — `src/CryBits.Client/Network/Handlers/ContentHandler.cs:10`; editor `ContentHandler.Classes` — editor `ContentHandler.cs:9` |
| 12 | `NpcsPacket` | `Dictionary<Guid, Npc> List` | join (`CharacterService.cs:243`), `RequestNpcs` (`ContentService.cs:148`), editor write broadcast (`ContentService.cs:78`) | client `ContentHandler.Npcs` — client `ContentHandler.cs:23`; editor `ContentHandler.cs:36` |
| 13 | `ItemsPacket` | `Dictionary<Guid, Item> List` | editor login (`AuthService.cs:75`), join (`CharacterService.cs:242`), `RequestItems` (`ContentService.cs:154`), editor write broadcast (`ContentService.cs:94`) | client `ContentHandler.Items` — client `ContentHandler.cs:17`; editor `ContentHandler.cs:15` |
| 14 | `JoinPacket` | `long PlayerId` | `CharacterService.Join` before content (`CharacterService.cs:241`) | client `AccountHandler.Join` — `AccountHandler.cs:10` |
| 15 | `ShopsPacket` | `Dictionary<Guid, Shop> List` | editor login (`AuthService.cs:76`), join (`CharacterService.cs:244`), `RequestShops` (`ContentService.cs:160`), editor write broadcast (`ContentService.cs:110`) | client `ContentHandler.Shops` — client `ContentHandler.cs:29`; editor `ContentHandler.cs:42` |
| 16 | `ShopOpenPacket` | `Guid Id` | **no sender found in `src`** | client `ShopHandler.ShopOpen` — `src/CryBits.Client/Network/Handlers/ShopHandler.cs:11` |
| 17 | `TradePacket` | `bool State` | trade open/close (`src/CryBits.Host/Services/Trade/TradeService.cs:48-49,64-65,147-148`) | client `TradeHandler.Trade` — `src/CryBits.Client/Network/Handlers/TradeHandler.cs:14` |
| 18 | `TradeInvitationPacket` | `string PlayerInvitation` | trade invite (`TradeService.cs:37`) | client `TradeHandler.TradeInvitation` — `TradeHandler.cs:20` |
| 19 | `TradeStatePacket` | `byte State` (cast to/from `TradeStatus`) | decline/confirm state changes (`TradeService.cs:54,119`) | client `TradeHandler.TradeState` — `TradeHandler.cs:32` |
| 20 | `TradeOfferPacket` | `bool Own`, `PacketsTradeOfferItem[] Items` where `{ Guid ItemId; short Amount; }` | offer update, sent once with `Own=true` to the offerer and `Own=false` to the partner (`TradeService.cs:105-106`) | client `TradeHandler.TradeOffer` — `TradeHandler.cs:38` |
| 21 | `KeyframePacket` | `long TickNumber`, `Guid MapId`, `List<KeyframeEntity>` where `{ long EntityId; EntityKind Kind; List<ComponentData> Components; }` | `CharacterService.Join` after the initial chunk payloads (`CharacterService.cs:262-265`) | client `ReplicationHandler.Handle` → `SnapshotApplier.Apply` — `src/CryBits.Client/Network/Handlers/ReplicationHandler.cs:9` |
| 22 | `ChunkPayload` | `Guid MapId`, `short ChunkX`, `short ChunkY`, `long Version`, `byte[] TileData`, `WeatherType? WeatherOverride`, `FogConfig? FogOverride`, `byte? LightingOverride` | join neighbourhood (`CharacterService.cs:247-258`); interest-set entry (`src/CryBits.Host/Replication/DeltaReplicator.cs:50-52,85-93`); after warp (`EventFanout.cs:47-60`) | client `MapHandler.ChunkPayload` — `MapHandler.cs:79` |
| 23 | `ChunkRevisionPacket` | `Guid MapId`, `short ChunkX`, `short ChunkY`, `long Version` | interest-set exit with `Version = -1` (`DeltaReplicator.cs:95-99`) | client `MapHandler.HandleChunkRevision` — `MapHandler.cs:72` (only acts when `Version < 0`) |
| 24 | `DeltaPacket` | `long TickNumber`, `long BaselineTick`, `Guid MapId`, `List<EntityDelta> Entities`, `List<long> RemovedEntities` | every tick with dirty entities/events, per session (`DeltaReplicator.cs:21-33,63-71`) | client `ReplicationHandler.Handle` → `SnapshotApplier.Apply` — `ReplicationHandler.cs:12` |

Direction note: `ChunkPayload`/`ChunkRevisionPacket` are declared `IServerPacket` and only ever travel server→client. `EntityKind` (`Player`, `Npc`, `GroundItem`) and `DeltaAction` (`Added`, `Changed`) are declared in the same files as the packets (`KeyframePacket.cs:21-26`, `DeltaPacket.cs:25-29`), so they ship as part of the protocol assembly rather than with Simulation entities.

### 7.3 Replication payload shapes

`KeyframePacket` — full state, one entry per entity on the map:

```
KeyframePacket
├─ TickNumber : long
├─ MapId      : Guid
└─ Entities   : List<KeyframeEntity>
   ├─ EntityId   : long          (= server EntityId.Value)
   ├─ Kind       : EntityKind    (byte enum)
   └─ Components : List<ComponentData>
      ├─ Tag  : byte             (ComponentTypeRegistry id)
      └─ Data : byte[]           (MemoryPack of the component's concrete type, no tag)
```

Built by `DeltaEncoder.EncodeKeyframe` (`src/CryBits.Host/Replication/DeltaEncoder.cs:72-96`): every registered component of every entity is serialized individually via `MemoryPackSerializer.Serialize(type, obj)` (`:87`). Unregistered components are skipped (`:85-86`).

`DeltaPacket` — changed state since the client's ack:

```
DeltaPacket
├─ TickNumber  : long
├─ BaselineTick: long            (= ObserverState.LastAckedTick)
├─ MapId       : Guid
├─ Entities    : List<EntityDelta>
│  ├─ EntityId   : long
│  ├─ Kind       : EntityKind
│  ├─ Action     : DeltaAction   (Added=0 for first sighting, Changed=1)
│  ├─ Components : List<ComponentData>   (full component blobs, not field diffs)
│  └─ RemovedTags: List<byte>
└─ RemovedEntities : List<long>
```

Selection rules (`DeltaEncoder.cs:12-70`):

- `Action = Added` is decided by `observer.KnownEntities.Add(serverId)` returning true (`:29,34`); on add, **all** components are sent.
- For `Changed`, a component is included only if `world.Entities.GetVersion(entityId, type) > observer.LastAckedTick` (`:42-43`); removals are included only if their removal version is newer than the ack (`:49-56`).
- Entities known to the observer but no longer visible become `RemovedEntities` and are dropped from `KnownEntities` (`:62-67`).
- The packet is suppressed entirely when it would contain nothing (`:69`).

Client application (`src/CryBits.Client/Replication/SnapshotApplier.cs:45-100`):

- If `BaselineTick > LastAppliedServerTick`, the client discards the delta and requests a keyframe (`:47-51`).
- `LastAppliedServerTick = max(last, TickNumber)` (`:53`).
- `Added` for an unknown `EntityId` spawns the entity by `Kind` (`:60-64`); `Changed` for an unknown entity is ignored.
- `RemovedTags` are mapped back through `ComponentTypeRegistry.Type` and removed from the local world (`:69-74`).

Chunk payload shape (`ChunkPayloadBuilder.Build`, `src/CryBits.Host/Replication/ChunkPayloadBuilder.cs:10-29`):

```
ChunkPayload
├─ MapId, ChunkX, ChunkY, Version : from MapChunk
├─ TileData : byte[]  = MemoryPackSerializer.Serialize(mapChunk.Tiles)   // TileData[,]
│                        (empty array when Tiles == null)
└─ WeatherOverride / FogOverride / LightingOverride : copied from MapChunk
```

The client reverses the nested encoding with `MemoryPackSerializer.Deserialize<TileData[,]>(packet.TileData)` and merges into the existing chunk with `with` when the coordinate already exists (`MapHandler.cs:85-101`). Negative `Version` on `ChunkRevisionPacket` removes the chunk (`MapHandler.cs:75-76`); non-negative revisions are not acted upon.

Intent payload shape (`IntentSender.Send`, `src/CryBits.Client/Network/Senders/IntentSender.cs:12-20`):

```
IntentPacket
├─ IntentTag : byte                       (IntentRegistry id)
└─ Data      : byte[]  = MemoryPackSerializer.Serialize(intent.GetType(), intent)
```

Because the concrete type is passed as `T`, the intent bytes carry **no union header** — the registry tag replaces it. The server looks the type up by tag and deserializes with `MemoryPackSerializer.Deserialize(intentType, packet.Data)` (`IntentIngress.cs:23-30`). Trade and party intents are routed directly to `TradeService`/`PartyService`; everything else is stamped with the sender's entity id via `intent with { SourceEntityId = entityId }` and submitted to `IntentFunnel` (`IntentIngress.cs:32-53`).

### 7.4 Type identity in the protocol assembly

| Concern | Fact |
|---|---|
| Packet identity | MemoryPack union tag per interface (tag, not type name, is on the wire) |
| Packet fields | `public` fields on `partial class`/`partial struct`; no properties, no `init`, no constructors |
| Generic containers | `Dictionary<Guid, T>` for all content lists (`ContentServerPackets.cs:19,31,37,43,49`) |
| Nullable fields | Only `WeatherType?`, `FogConfig?`, `byte?` in `ChunkPayload` (`ChunkPackets.cs:14-16`) |
| Definition payloads | Embedded directly (`MapPacket.Map`, `Dictionary<Guid, Item>` etc.), so every packet carries full definition records including `Guid Id`/`string Name` |
| Raw blobs | `ComponentData.Data`, `IntentPacket.Data`, `ChunkPayload.TileData` — all nested MemoryPack `byte[]` |
| Enums on the wire | `EntityKind`, `DeltaAction`, `DeliveryChannel` are `: byte`; `TradeStatePacket.State` is a raw `byte` cast to `TradeStatus` on the client; `IntentPacket.IntentTag`/`ComponentData.Tag` are raw `byte`s |

## 8. Contracts & Boundaries

### ABI rules that the rest of the engine depends on

1. `IServerPacket`/`IClientPacket` tag numbers are the network ABI. Both endpoints compile against the same `CryBits.Protocol` assembly, so there is no negotiation and no compatibility window.
2. All serialization goes through MemoryPack; no JSON, no protobuf, no manual writers in this scope.
3. Serialization is only correct when the static type is the union interface (see §5.3). `PackageSender`, `Connection`, `DeltaReplicator`, and `CharacterService` all respect this.
4. The transport is a pure `byte[]` pipe. `CryBits.Transport` has no `using CryBits.Protocol` or `using CryBits.Definitions` anywhere (verified by grep over all six files).

### Leakage audit

| Claim | Result |
|---|---|
| Protocol types expose Simulation types | **No.** The only `using` directives in `CryBits.Protocol` are `MemoryPack` and `CryBits.Definitions.*` (grep over all 23 files). Simulation *depends on* Protocol (`ComponentTypeRegistry`), not the reverse. |
| Protocol types expose SFML types | **No.** No `SFML` reference in the assembly; the `.csproj` has only MemoryPack (`CryBits.Protocol.csproj:13-19`). |
| Protocol types expose Avalonia types | **No.** |
| Protocol types expose `System.Drawing` | **No** — colours are `int ColorArgb` (`ChatServerPackets.cs:9`); `System.Drawing.Color` is converted at the sender (`ChatSender.cs:13`). |
| Semantically-Simulation data in packets | `IntentPacket` is an opaque byte blob for a `Simulation.Intents.Intent`; `ComponentData` is an opaque blob for a `Simulation.Components` record; `ChunkPayload` embeds `FogConfig`/`WeatherType` from Definitions. |
| Transport leaks LiteNetLib | `UdpTransport` privately holds `NetManager`/`NetPeer`; the public surface is `ITransport` + `byte[]`. `DeliveryChannel` is an engine enum, but its numeric values are *interpreted* as `LiteNetLib.DeliveryMethod` by a cast (`UdpTransport.cs:69`), so LiteNetLib's enum ordering is an implicit contract. |
| Client transport outside Transport assembly | `UdpClientTransport` (`IClientTransport` implementation) lives in `CryBits.Client.Framework/Network/Transport/UdpClientTransport.cs:7`, so the `Transport` project contains no client-side UDP implementation. |

### Handler registration contracts

| Process | Registration entry point | Handler set |
|---|---|---|
| `CryBits.Server` | `IEnumerable<object>` from DI (`Program.cs:124-128`) → `dispatcher.Register` (`Server.cs:58-60`) | `AuthService`, `CharacterService`, `ContentService`, `AckHandler`, `IntentIngress` |
| Embedded offline host | explicit `hostDispatcher.Register(...)` (`EmbeddedHostRunner.cs:98-116`) | `AuthService`, `CharacterService`, `AckHandler`, `IntentIngress` — **no `ContentService`** |
| Client game (menu phase) | `PacketDispatcher.Register` in `Game` constructor (`src/CryBits.Client/Game.cs:49-51`) | `AuthHandler`, `AccountHandler`, `ContentHandler` |
| Client game (session phase) | `PacketDispatcher.Register` in `GameSession` (`src/CryBits.Client/Core/GameSession.cs:135-140`), removed by `Unregister` in `Dispose` (`:150-155`) | `MapHandler`, `ReplicationHandler`, `ChatHandler`, `PartyHandler`, `TradeHandler`, `ShopHandler` |
| Editors | `PacketDispatcher.Register` in `Program.Main` (`src/CryBits.Editors/Program.cs:36-37`) | `AuthHandler`, `ContentHandler` only |

### Same-type-name collisions

`ConnectPacket` and `CreateCharacterPacket` exist in both `CryBits.Protocol.Packets.Client` and `CryBits.Protocol.Packets.Server`, with different fields and different union tags (client 1 / server 2 for `ConnectPacket`; client 3 / server 0 for `CreateCharacterPacket`). Consumers must disambiguate by namespace; the dispatchers do so by the marker interface (`IClientPacket` vs `IServerPacket`) when scanning handler parameters.

## 9. Configuration & Tunables

| Setting | Location | Value | Effect |
|---|---|---|---|
| Default port | `src/CryBits.Definitions/ServerConfig.cs:11` | `7001` | Server bind port and client connect port (`Server.cs:53-54`, `Connection.cs:42`). |
| Connection key | `ServerConfig.GameName` (`ServerConfig.cs:9`) | `"CryBits"` | LiteNetLib `AcceptIfKey(gameName)`; a mismatched key is rejected (`UdpTransport.cs:26`). |
| Max peers | `ServerConfig.MaxPlayers` (`ServerConfig.cs:12`) | `15` | Checked against `ConnectedPeersCount` on each connection request (`UdpTransport.cs:25`). |
| Client connect wait | `UdpClientTransport.Connect` (`UdpClientTransport.cs:49-51`) | `1000` ms | Blocking busy-poll on `PollEvents()` until connected. |
| Poll cadence (server) | `WorldHost.Tick` (`WorldHost.cs:51`) + `SimulationConstants.TicksPerSecond` | 20 Hz | Inbound packets drained once per 50 ms. |
| Ack interval | `AckSystem.AckInterval` (`AckSystem.cs:8`) | `0.2f` s | Ack/backpressure granularity. |
| Union tags (client) | `IClientPacket.cs:6-24` | 0–18 | Must stay stable; 19 values, no gaps. |
| Union tags (server) | `IServerPacket.cs:6-30` | 0–24 | 25 values, no gaps. |
| Component tags | `ComponentTypes.RegisterDefault` + launcher | 1–21, gaps at **17**, 18 only via launcher | Unknown tag → encoder skips (host) / `KeyNotFoundException` (client apply). |
| Intent tags | `Program.cs:32-56`, `Game.cs:120-144` | 1–25, no gaps | Unknown tag → server logs and drops; client drops before sending (`IntentSender.cs:15`). |
| Union header size | MemoryPack format | 1 byte for tags ≤ 249; `250` + 2-byte LE otherwise | All current tags fit in one byte. |
| Channels | `DeliveryChannel.cs:3-9` | 4 values | Cast to LiteNetLib ordinals; see §5.6 for the mismatch. |

## 10. Extension Points

### Add a new packet

1. Declare `[MemoryPackable] public partial class <Name>Packet : IClientPacket` (or `IServerPacket`) in the matching folder, with `public` fields only.
2. Add `[MemoryPackUnion(<next-unused-tag>, typeof(<Name>Packet))]` to the interface. Tags are append-only; never renumber.
3. If it is server→client, serialize through `PackageSender` (which types the value as `IServerPacket`) or explicitly `MemoryPackSerializer.Serialize<IServerPacket>(packet)`. If client→server, send via `Connection.SendPacket` (types as `IClientPacket`).
4. Add a handler method `[PacketHandler] void Handle(<Session|EntityId> …, <Name>Packet packet)` in a registered handler class and register that class with the appropriate dispatcher (host: `Program.cs:124-128` or `EmbeddedHostRunner.cs:98-116`; client/editor: `PacketDispatcher.Register`).
5. If the packet needs a delivery guarantee, pass `DeliveryChannel` explicitly; the default is `ReliableOrdered`.

Constraints: one `IClientPacket`-assignable parameter per handler (host), unique packet type per dispatcher (host throws, client overwrites), handler methods are discovered on instance methods including non-public.

### Add a new replication component

1. Declare the component in `CryBits.Simulation.Components` as `[MemoryPackable]`.
2. Register it with an unused numeric tag in `ComponentTypes.RegisterDefault()` (`src/CryBits.Simulation/ComponentTypes.cs:8-29`). Tags 17 and 18 are the only free slots in 1..21.
3. Registration must happen in every process that serializes or applies that component: server (`Server.StartAsync` calls `RegisterDefault`), offline host (`EmbeddedHostRunner.RegisterComponentTypes`), and launcher client (`LauncherApp.cs:99`). `NetworkId` is the existing example of a client-only registration.
4. Host encoding and client decoding need no changes; both iterate whatever the registry returns (`DeltaEncoder.cs:37-47`, `SnapshotApplier.cs:89-100`).

### Add a new intent

1. Declare a `[MemoryPackable] public sealed partial record <Name>Intent(EntityId SourceEntityId, …) : Intent(SourceEntityId)` in `src/CryBits.Simulation/Intents/`.
2. Register the type with a new tag in **both** `src/CryBits.Server/Program.cs:32-56` and `src/CryBits.Client/Game.cs:120-144` (the two lists are duplicated by hand).
3. Send from the client with `IntentSender.Send(intent)`; handle in `IntentIngress.Handle` if it needs service routing, otherwise let it fall through to `IntentFunnel.Submit` and a Simulation system.
4. Offline mode registers no intents beyond the client list; `EmbeddedHostRunner` relies on the client's `Game` registration when both run in-process.

### Add a transport

Implement `ITransport` (server) and/or `IClientTransport` (client). Contracts: synchronous `Poll`, whole-payload delivery, session-id lifetime independent of peer identity, and events raised from inside `Poll`/`Connect`/`Start`. The two existing implementations bracket the design space: LiteNetLib UDP (real network) and channel loopback (in-process).

## 11. Cross-Cutting Observations

- **Delivery-channel ordinals do not match LiteNetLib.** `DeliveryChannel` is declared independently (`DeliveryChannel.cs:3-9`) and cast with `(DeliveryMethod)delivery` (`UdpTransport.cs:69`, `UdpClientTransport.cs:64`). Only `ReliableSequenced` (3) maps to the same-named LiteNetLib mode. The practical effect is that traffic labelled `ReliableOrdered` is sent reliable/unordered, traffic labelled `ReliableUnordered` is sent unreliable/sequenced, and traffic labelled `Sequenced` is sent reliable/ordered.
- **Transport is not protocol-aware, but is enum-aware.** `CryBits.Transport` references only LiteNetLib, yet the numeric values of its own `DeliveryChannel` are semantically coupled to LiteNetLib's `DeliveryMethod` ordering.
- **`ChunkRevisionPacket` handling is one-sided.** The server emits `Version = -1` for eviction (`DeltaReplicator.cs:97`); the client only handles negative versions and ignores positive revision numbers (`MapHandler.cs:73-77`).
- **`RequestMapsPacket` has no producer.** `ContentService.RequestMaps` exists (`ContentService.cs:139`), the packet exists, but no `new RequestMapsPacket` occurs in `src` (grep). Editor map loading uses `RequestMapPacket` per map.
- **`ShopOpenPacket` has no producer.** The client handler exists (`ShopHandler.cs:11`), the union tag exists (16), but nothing constructs the packet; shops are opened through `ShopState`/intent flows instead.
- **Two packet names exist twice.** `ConnectPacket` and `CreateCharacterPacket` are defined in both client and server namespaces with different fields and different tags (`AuthClientPackets.cs:6`, `AuthServerPackets.cs:6`, `CharacterClientPackets.cs:7`, `AccountServerPackets.cs:6`).
- **`CreateCharacterPacket.ClassId` is a `string`, not a `Guid`.** The client sends `classId.ToString()` (`AccountSender.cs:13`) and the server parses it with `new Guid(...)` inside a catalog lookup (`CharacterService.cs:61`) — a parse failure would throw rather than produce an alert.
- **Component tag 17 is unused; tag 18 is client-only.** `RegisterDefault` jumps 16 → 19 (`ComponentTypes.cs:25-26`); `NetworkId` is registered only in `CryBits.Client.Launcher` (`LauncherApp.cs:99`, `EmbeddedHostRunner.cs:143`). A server therefore has no `Type`/`Tag` mapping for `NetworkId`, and `DeltaEncoder` skips any component the registry does not know.
- **`ComponentTypeRegistry.Type` throws but two call sites check for null.** `Type(byte)` returns non-nullable `Type` (`ComponentTypeRegistry.cs:15`), while `SnapshotApplier` tests `removedType != null` and `type == null` (`SnapshotApplier.cs:72,96`); an unregistered tag would throw `KeyNotFoundException` before the check executes.
- **Registry re-registration leaves stale reverse entries.** `Register` writes both dictionaries without removing the previous entry for the tag (`ComponentTypeRegistry.cs:8-12`, `IntentRegistry.cs:8-13`); re-using a tag makes `Tag(oldType)` still return that tag while `Type(tag)` returns the new type.
- **Intent and component registries are populated by hand in multiple places.** Intent tags: `Server/Program.cs:32-56` and `Client/Game.cs:120-144` duplicate the same 25 lines. Component tags: `Simulation/ComponentTypes.cs`, `Client.Launcher/LauncherApp.cs:99`, `Client.Launcher/Offline/EmbeddedHostRunner.cs:143`.
- **Offline host registers no content handlers.** `EmbeddedHostRunner` registers `AuthService`, `CharacterService`, `AckHandler`, `IntentIngress` only (`:98-116`); `ContentService` (all `Write*`/`Request*` handlers) is absent, and so is `ContentSender`'s editor path.
- **Offline host subscribes after the loopback server has already fired `OnConnected`.** `pair.Server.Start(...)` is called at `EmbeddedHostRunner.cs:86`, which synchronously raises `OnConnected` with the fixed session id (`LoopbackTransport.cs:24-29`); the subscription that creates a `Session` is attached later at `EmbeddedHostRunner.cs:124`. `Server.OnSessionDataReceived` drops packets whose session is not found (`EmbeddedHostRunner.cs:132-133`), and nothing else constructs a `Session` in that path.
- **Loopback ignores session identity and delivery.** `LoopbackServerTransport.Send` writes regardless of `sessionId` and ignores `DeliveryChannel` (`LoopbackTransport.cs:44-47`); `LoopbackClientTransport.Send` silently drops data while `!IsConnected` (`:94-98`).
- **Explicit UDP disconnect suppresses `OnDisconnected`.** `UdpTransport.Disconnect` calls `peer.Disconnect()` and removes the mapping (`UdpTransport.cs:72-79`); when LiteNetLib later raises `PeerDisconnectedEvent`, the linear lookup fails and no event fires (`:38-44`). Server shutdown compensates by iterating sessions directly (`Server.StopAsync`, `Server.cs:72-86`).
- **Peer lookup is O(n) per packet.** Both receive and disconnect paths scan `_peers` with `FirstOrDefault` (`UdpTransport.cs:40,48`) because the dictionary is keyed by generated `Guid`, not by `NetPeer`.
- **Server has no guard against double `Start`.** A second `Start` replaces `_listener`/`_device` without stopping the previous `NetManager` (`UdpTransport.cs:18-22`).
- **Client `OnConnected` is unsubscribed-by-design.** `Connection.Start` attaches an empty lambda (`Connection.cs:22`); nothing in the client reacts to the transport's connect event. `UdpClientTransport.Connect` may raise `OnConnected` during its blocking wait (`UdpClientTransport.cs:42,50-51`), before `Connection.Start` has been called in the editors' startup order (`Editors/Program.cs:30` then `:40`).
- **Serialization asymmetries.** `IntentPacket.Data`/`ComponentData.Data` contain **untagged** concrete-type blobs (so the registry tag is the only type discriminator), whereas packet byte arrays contain **tagged** interface blobs (the union header is the discriminator). Mixing the two conventions fails at deserialization (verified: a concrete-serialized union member deserialized as the interface throws `MemoryPackSerializationException`).
- **Unknown packets are dropped silently on one side and logged on the other.** Host dispatcher logs a warning (`Host/PacketDispatcher.cs:50-51`); client dispatcher has no `else` branch (`Client.Framework/PacketDispatcher.cs:66`); `IntentSender` silently returns when the intent type is unregistered (`IntentSender.cs:15`).
- **Handler discovery includes non-public methods**, so `internal`/`private` `[PacketHandler]` methods are registered (both dispatchers use `Public|NonPublic`, `Host/PacketDispatcher.cs:21`, `Client.Framework/PacketDispatcher.cs:24`).
- **Duplicate-handler policy differs.** Host throws and aborts startup (`Host/PacketDispatcher.cs:34-37`); client overwrites and prints to `Console` (`Client.Framework/PacketDispatcher.cs:37-39`). The client table is `static`, so the last `Register` in the process wins across all sessions.
- **Client handler signatures are looser than host handlers.** Any non-packet parameter is silently supplied with `default` (`Client.Framework/PacketDispatcher.cs:86-90`); on the host, only `Session` or `EntityId` first parameters are accepted (`Host/PacketDispatcher.cs:90-92`).
- **No frame boundary is added by either UDP transport.** Message boundaries are LiteNetLib's; the loopback preserves one channel item per `Send`. There is no explicit length prefix, so an alternative transport must preserve payload boundaries itself.
- **`DeliveryChannel.ReliableSequenced` is never requested**, even though it is the one value that passes through the cast unchanged.

## 12. Open Questions

| Question | File that would answer it |
|---|---|
| Is the channel-ordinal mismatch intentional, or was `DeliveryChannel` expected to mirror `LiteNetLib.DeliveryMethod`? | `src/CryBits.Transport/DeliveryChannel.cs`, `UdpTransport.cs:69`. |
| Are `RequestMapsPacket` and `ShopOpenPacket` reserved for future flows, or abandoned? Nothing constructs them. | `src/CryBits.Protocol/Packets/Client/ContentClientPackets.cs`, `Packets/Server/ShopServerPackets.cs`, and the absence of `new …` in `src`. |
| How is a `Session` created for the loopback peer, given that `Start` raises `OnConnected` before `EmbeddedHostRunner` subscribes? | `src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:86,124`. |
| Is tag 17 in `ComponentTypeRegistry` reserved, or was the numbering advanced past a removed component? | `src/CryBits.Simulation/ComponentTypes.cs:25-28`. |
| Why is `NetworkId` a client-only component yet given a network tag? It is never replicated by the server. | `src/CryBits.Client/Components/NetworkId.cs`, `EmbeddedHostRunner.cs:143`. |
| Does any deploy path ship client and server from different builds? The union tags carry no version and no compatibility check. | `src/CryBits.Protocol/Packets/*/I*Packet.cs`, build scripts outside `src`. |
| Which subsystem is responsible for requesting a keyframe after `SnapshotApplier` detects an ahead `BaselineTick`? | `src/CryBits.Client/Replication/ReplicationState.RequestKeyframe`. |
