# Client Runtime

## 1. Purpose & Scope

This subsystem is the standalone game client: the SFML window, the per-frame loop, the client-side ECS world that mirrors a subset of the server's world, the network handlers/senders that exchange packets with the host, the replication applier that materialises snapshots as entities, the local movement/attack prediction, and the renderer that draws the map and entities.

It is **not** authoritative. It does not run the simulation pipeline (`CryBits.Simulation/Systems/**`), does not compute combat/loot/leveling outcomes, and does not own player state. It renders server truth plus locally predicted movement, and it forwards player intent to the server.

It is also **not** the UI: `src/CryBits.Client/UI/**` (Iguina screens, view-models, views) is a separate lane and is only referenced here where the runtime calls into it.

Projects/folders covered: `src/CryBits.Client/` except `src/CryBits.Client/UI/**`, plus the launcher (`src/CryBits.Client.Launcher/`) and the client-side framework types it depends on (`src/CryBits.Client.Framework/Network`, `/UI/LayoutBuilder.cs`, `/Assets/Textures.cs`, `/Audio`).

## 2. Position in the Architecture

**Dependency direction (project references, `src/CryBits.Client/CryBits.Client.csproj:27-34`):**

```
CryBits.Client
  -> CryBits.Definitions      (enums, globals, Map/MapChunk/TileData, catalog)
  -> CryBits.Protocol         (packets, ComponentTypeRegistry, IntentRegistry, PacketSerializer)
  -> CryBits.Transport        (DeliveryChannel, LoopbackPair)
  -> CryBits.Client.Framework (Connection, PacketDispatcher, AudioManager, Textures, Iguina helpers)
  -> CryBits.Persistence      (MapRepository: reads/writes the local map cache)
  -> CryBits.Simulation       (World, EntityRegistry, ChunkGrid, components, intents, CommandBuffer)
```

`CryBits.Simulation` is referenced **as a data model and spatial library only**. The client constructs `new World(catalog, enableDirtyTracking: false)` (`src/CryBits.Client/Core/GameSession.cs:63`) and uses `World`/`EntityRegistry`/`ChunkGrid`/`CommandBuffer`/`SpawnBuilder`, but never instantiates any `ISimulationSystem` and never builds a `TickPipeline` (contrast `src/CryBits.Host/HostPipelineBuilder.cs:17-37`).

**Runtime processes:**

| Process | Entry | Role |
| --- | --- | --- |
| `CryBits.Client.Launcher` | `src/CryBits.Client.Launcher/Program.cs:3` | Owns the window, network transport, main loop, and the `Game` instance |
| `CryBits.Server` (or embedded host) | `src/CryBits.Server/Server.cs` / `src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:44` | Authoritative 20 Hz simulation that the client talks to |
| `CryBits.Editors` | separate | Also consumes `CryBits.Client.Framework.Network.Connection` and `Textures`; not covered here |

In `--offline` mode the launcher starts a full `WorldHost` in-process and connects the client to it over `LoopbackPair` (two `Channel<byte[]>` queues) instead of UDP (`src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:44-79`, `src/CryBits.Transport/Transports/LoopbackPair.cs:5-20`). The client code path is identical in both modes; only `IClientTransport` differs.

**Who constructs `Game`:** `LauncherApp` (`src/CryBits.Client.Launcher/LauncherApp.cs:50`), after creating `SpriteBatch` (which owns the `RenderWindow`) and `Connection`.

## 3. Key Concepts & Vocabulary

| Term | Definition | Where defined |
| --- | --- | --- |
| Client world | The client's own `CryBits.Simulation.Core.World` instance. Separate entity-id space from the server's. | `src/CryBits.Client/Core/GameSession.cs:63` |
| `EntityId` | Client-local handle, `readonly record struct EntityId(long Value)`; ids are allocated sequentially from 1 by the client's own `EntityRegistry` (`_nextId = 1`). | `src/CryBits.Simulation/Core/EntityId.cs:5`, `.../EntityRegistry.cs:10-17` |
| `NetworkId` | Client-only component holding the **server** entity id (`EntityId.Value` reused as `long`). The only bridge between server and client identity. | `src/CryBits.Client/Components/NetworkId.cs:3` |
| `ReplicationState` | `Dictionary<long, EntityId>` server-id → client-entity map, plus `LocalPlayerId` and `LastAppliedServerTick`. | `src/CryBits.Client/Replication/ReplicationState.cs:5-24` |
| Keyframe | Full component dump of every entity on the map; sent once at join. | `src/CryBits.Protocol/Packets/Server/KeyframePacket.cs:5-19` |
| Delta | Per-tick change set relative to `BaselineTick` (the observer's last acked tick). | `src/CryBits.Protocol/Packets/Server/DeltaPacket.cs:5-23` |
| `ComponentData` | `(byte Tag, byte[] Data)`; `Data` is a MemoryPack blob of a `CryBits.Simulation.Components` type. | `src/CryBits.Protocol/Packets/ComponentData.cs:5-9` |
| Chunk | 32×32 tile block; `ChunkGrid.ChunkSize = 32`. Client map stores `Dictionary<ChunkCoord, MapChunk>`. | `src/CryBits.Simulation/Spatial/ChunkGrid.cs:12`, `src/CryBits.Definitions/Maps/Map.cs:19` |
| TileSight | Inclusive tile-index rectangle of what the camera sees; drives tilemap culling. | `src/CryBits.Client/Rendering/Camera/CameraManager.cs:23` |
| Tile unit | 32 px (`Grid`). Entity positions are `tile * 32 + subTileOffset`. | `src/CryBits.Definitions/Globals.cs:9` |
| `TransformComponent` | Client-only **pixel** position used for rendering; recomputed from `MovementComponent` every frame. | `src/CryBits.Client/Components/TransformComponent.cs:3` |
| `MovementComponent` | Client-only per-entity tile + sub-tile offset + speed + state; the animation clock for both local and remote entities. | `src/CryBits.Client/Components/MovementComponent.cs:5-15` |
| Local prediction | The client immediately applies a move to its own `MovementComponent` and sends `MoveIntent`; the server's `Position` for the local player is never converted back into `MovementComponent`. | `src/CryBits.Client/Systems/Movement/MovementInputSystem.cs:50-96`, `.../MovementSystem.cs:20` |
| Intent | Serialized player command (`MoveIntent`, `AttackIntent`, …) sent as `IntentPacket`; server stamps `SourceEntityId`. | `src/CryBits.Simulation/Intents/Intent.cs:5`, `src/CryBits.Host/Ingress/IntentIngress.cs:53` |
| Fixed tick | Server 20 Hz (`SimulationConstants.TicksPerSecond = 20`). The client has **no** fixed tick. | `src/CryBits.Simulation/SimulationConstants.cs:5` |
| `ScreenType` | `Menu` / `Game` / editor screens; `RenderPipeline` only draws the world when `CurrentScreen == ScreenType.Game`. | `src/CryBits.Client/UI/UiContext.cs:25`, `src/CryBits.Client/Rendering/RenderPipeline.cs:31` |

## 4. Directory & File Map

### `src/CryBits.Client/`

| File | Lines | Responsibility |
| --- | --- | --- |
| `Game.cs` | 146 | Root client object: window-level `UiContext`/`InputManager`, menu screen, global packet handlers, `Update`/`Render`, session start/end, intent tag registration. |

### `src/CryBits.Client/Core/`

| File | Lines | Responsibility |
| --- | --- | --- |
| `GameSession.cs` | 161 | Builds the client `World`, `ReplicationState`, view-models, `GameScreen`, `CameraManager`, `RenderPipeline`, and the 14-system `SystemScheduler`; registers the in-game packet handlers. |
| `WorldExtensions.cs` | 21 | `World.CurrentMap` extension property: the client keeps exactly one map in `MapDefs` (get = first value, set = clear + insert). |

### `src/CryBits.Client/Components/` (client-only components)

| File | Lines | Responsibility |
| --- | --- | --- |
| `AnimationState.cs` | 10 | `CharacterAnimation {Idle,Walk,Attack}` enum + `AnimationState(FrameX, FrameY, Timer, Current)` record. |
| `AttackComponent.cs` | 6 | Local attack cooldown in seconds; `IsAttacking => AttackCountdown > 0`. |
| `CameraTargetTag.cs` | 3 | Marker: camera follows this entity instead of the local player. |
| `FadeComponent.cs` | 3 | Alpha-fade timer for blood splats (`Timer`, `IntervalSeconds = 0.1`, `AmountPerTick = 1`). |
| `FogComponent.cs` | 3 | Fog scroll speeds and current texture offsets. |
| `HurtComponent.cs` | 6 | Damage flash countdown; `Duration = 0.325f`. |
| `LightningComponent.cs` | 3 | Screen-flash intensity (0–255) + decay accumulator. Spawned as a singleton entity per map. |
| `LocalPlayerTag.cs` | 3 | Marker on the entity representing this client's own player. |
| `MovementComponent.cs` | 15 | `(TileX, TileY, OffsetX, OffsetY, SpeedPixelsPerSecond, MovementState, Direction)`; `IsMoving => Offset != 0`. |
| `NameColorComponent.cs` | 5 | Name colour override for the name label. |
| `NetworkId.cs` | 3 | Server entity id (`long`) mirrored on the client entity. |
| `SpriteComponent.cs` | 5 | `(Texture, SourceRect?, Tint)`; the only sprite handle the renderers use. |
| `TransformComponent.cs` | 3 | Integer pixel position for drawing. |
| `WeatherParticleComponent.cs` | 5 | `(Speed, Start, Back, WeatherType)` state for one rain/snow particle. |

### `src/CryBits.Client/Systems/`

| File | Lines | Responsibility |
| --- | --- | --- |
| `IClientSystem.cs` | 8 | `void Update(World world, float deltaTime)`. |
| `SystemScheduler.cs` | 19 | Ordered `List<IClientSystem>`; `Update` invokes all systems in insertion order. |
| `Core/FadeSystem.cs` | 36 | Decrements `FadeComponent.Timer`; on tick reduces `SpriteComponent.Tint.A`; destroys at alpha 0. |
| `Core/CameraSystem.cs` | 44 | Chooses camera target, computes world-space centre and `TileSight`, calls `CameraManager.ApplyFrame`. |
| `Character/CharacterAnimationSystem.cs` | 87 | Advances the pendulum walk cycle, attack pose, and decrements `AttackComponent`. |
| `Combat/AttackHitSystem.cs` | 47 | Consumes replicated `AttackHit`: sets attacker cooldown, spawns blood, applies `HurtComponent`. |
| `Combat/AttackSystem.cs` | 43 | Ctrl-key attack input → local cooldown + `AttackIntent`. |
| `Combat/DamageDecaySystem.cs` | 26 | Counts down and removes `HurtComponent`. |
| `Map/FogSystem.cs` | 23 | Integrates fog offset by `Speed * dt`. |
| `Map/LightningSystem.cs` | 79 | Decays lightning intensity; random thunder sound; flashes on 3 of 4 thunder sounds. |
| `Map/WeatherSimulationSystem.cs` | 95 | Moves rain/snow particles; destroys off-screen particles. |
| `Map/WeatherSpawnSystem.cs` | 85 | Spawns at most one particle per frame up to the per-weather cap. |
| `Movement/MovementInputSystem.cs` | 105 | Reads arrow keys, sends `MoveIntent`, applies local prediction and local collision checks. |
| `Movement/MovementSystem.cs` | 102 | Integrates sub-tile offsets to 0, writes `TransformComponent`, and slides remote entities toward their replicated `Position`. |
| `Network/AckSystem.cs` | 18 | Sends `AckPacket` every 0.2 s. |
| `Player/ItemPickupSystem.cs` | 55 | Space-released → `CollectItemIntent` if a ground item is under the player and an inventory slot is free. |

### `src/CryBits.Client/Replication/`

| File | Lines | Responsibility |
| --- | --- | --- |
| `ReplicationState.cs` | 25 | Server-id ↔ client-entity map, local player id, `LastAppliedServerTick`, `RequestKeyframe()`. |
| `SnapshotApplier.cs` | 218 | Decodes keyframes and deltas into world mutations; spawns player/NPC/ground-item entities; prunes stale entities. |

### `src/CryBits.Client/Network/`

| File | Lines | Responsibility |
| --- | --- | --- |
| `Handlers/AuthHandler.cs` | 23 | `AlertPacket` → Iguina info box; `ConnectPacket` → clear classes, show character list. |
| `Handlers/AccountHandler.cs` | 42 | `JoinPacket` → `Game.StartSession`; `CreateCharacterPacket`/`CharactersPacket`/`JoinGamePacket` → menu/character screens. |
| `Handlers/ContentHandler.cs` | 34 | Fills `DefinitionCatalog` from `Classes`/`Items`/`Npcs`/`Shops` packets. |
| `Handlers/MapHandler.cs` | 103 | Map revision, map manifest, chunk eviction, chunk payload; music; spawns weather/fog. |
| `Handlers/ReplicationHandler.cs` | 14 | `KeyframePacket`/`DeltaPacket` → `SnapshotApplier`. |
| `Handlers/ChatHandler.cs` | 18 | `MessagePacket` → chat log line. |
| `Handlers/PartyHandler.cs` | 39 | `PartyPacket` → party view-model; `PartyInvitationPacket` → dialog or auto-decline. |
| `Handlers/TradeHandler.cs` | 46 | `TradePacket`/`TradeStatePacket`/`TradeOfferPacket` → trade view; invitation dialog or auto-decline. |
| `Handlers/ShopHandler.cs` | 18 | `ShopOpenPacket` → `ShopView.Open` (or close if unknown id). |
| `Senders/AuthSender.cs` | 20 | `ConnectPacket`, `RegisterPacket`. |
| `Senders/AccountSender.cs` | 25 | `CreateCharacterPacket`, `CharacterUsePacket`, `CharacterCreatePacket`, `CharacterDeletePacket`. |
| `Senders/ContentSender.cs` | 11 | `RequestMapPacket` (reliable unordered). |
| `Senders/IntentSender.cs` | 21 | MemoryPack-serializes an `Intent` and sends `IntentPacket` (sequenced). |
| `Senders/AckSender.cs` | 14 | `AckPacket { LastReceivedTick = LastAppliedServerTick }`. |

### `src/CryBits.Client/Input/`

| File | Lines | Responsibility |
| --- | --- | --- |
| `InputManager.cs` | 88 | Subscribes to SFML window events, exposes pressed/released queries, gates all input on window focus and Iguina focus. |
| `GameInput.cs` | 49 | Event-driven gameplay keys: Enter toggles chat, Num0–9 use hotbar slots. |

### `src/CryBits.Client/Rendering/`

| File | Lines | Responsibility |
| --- | --- | --- |
| `RenderPipeline.cs` | 60 | Frame composition: clear → world (panorama, ground, ground renderers, fringe, fringe renderers) → UI target → display. |
| `SpriteBatch.cs` | 116 | Owns the SFML `RenderWindow`; cached single `Sprite` + `Text` drawing helpers. Not a batching abstraction. |
| `IRenderer.cs` | 6 | `void Render()`. |
| `Camera/CameraManager.cs` | 46 | Owns the single world `View`; applies centre/TileSight; switches between world view and `DefaultView`. |
| `Map/TilemapRenderer.cs` | 102 | Per-texture `VertexArray` tile batching by layer, TileSight culling, panorama. |
| `Entities/EntitySpriteRenderer.cs` | 103 | Sorts character entities by `Transform.Y`, draws shadow + frame + name. |
| `Entities/HealthBarRenderer.cs` | 38 | HP bar above entities at 0 < hp < maxHp. |
| `Entities/SpriteSheet.cs` | 20 | 3×4 sheet layout, direction→row mapping, frame size math. |
| `Items/GroundSpriteRenderer.cs` | 25 | Draws non-animated sprites (ground items, blood splats). |
| `Effects/FogRenderer.cs` | 28 | Draws the fog texture as a screen-sized quad from a scrolling source rect. |
| `Effects/WeatherParticleRenderer.cs` | 62 | Batches weather quads; draws the lightning full-screen overlay. |
| `Rendering/UI/ItemIconRenderer.cs` | 19 | Item icon + stack count at a screen position. |
| `Rendering/UI/EquipmentSlotRenderer.cs` | 20 | Equipment slot background or item icon. |
| `Rendering/UI/PortraitRenderer.cs` | 42 | Face texture, character frame (with shadow), used by menu and HUD. |

### `src/CryBits.Client/Spawners/`

| File | Lines | Responsibility |
| --- | --- | --- |
| `PlayerSpawner.cs` | 77 | `Spawn` (remote player) and `SpawnLocal` (adds local tag/colour, level, attributes, equipment, empty inventory/hotbar). |
| `NpcSpawner.cs` | 43 | NPC entity from `Npc` definition + `Vitals`; name colour from `Behaviour`. |
| `GroundItemSpawner.cs` | 24 | Ground item entity: transform, item texture, `GroundItem`, `Position`, `NetworkId`. |
| `WeatherSpawner.cs` | 32 | Resets weather state on map load; rain loop sound; lightning singleton for Thunder. |
| `FogSpawner.cs` | 22 | Destroys old fog; spawns one fog sprite entity from `FogConfig`. |
| `BloodSplatSpawner.cs` | 24 | Random blood frame + `FadeComponent`. |

### `src/CryBits.Client/Commands/`

| File | Lines | Responsibility |
| --- | --- | --- |
| `ChatCommandDispatcher.cs` | 55 | Slash-command router with built-in `/help`. |
| `IChatCommand.cs` | 13 | `Verb`, `HelpText`, `Execute(string[] args)`. |
| `PartyInviteCommand.cs` | 24 | `/party <name>` → `PartyInviteIntent`. |
| `PartyLeaveCommand.cs` | 13 | `/partyleave` → `PartyLeaveIntent`. |
| `TradeInviteCommand.cs` | 24 | `/trade <name>` → `TradeInviteIntent`. |

### Context files (not owned by this lane, read for contracts)

| File | Lines | Relevance |
| --- | --- | --- |
| `src/CryBits.Client.Framework/Network/Connection.cs` | 45 | Facade over `IClientTransport`; `Poll`, `SendPacket`, `Start`. |
| `src/CryBits.Client.Framework/Network/PacketDispatcher.cs` | 94 | Static reflection-based server-packet dispatch. |
| `src/CryBits.Client.Framework/Network/Transport/UdpClientTransport.cs` | 66 | LiteNetLib `NetManager` + `EventBasedNetListener`. |
| `src/CryBits.Client.Framework/Assets/Textures.cs` | 45 | Eagerly loads all texture lists from `Graphics/**`. |
| `src/CryBits.Client.Framework/UI/LayoutBuilder.cs` | 241 | JSON→Iguina element builder used by `UiContext.LoadScreen`. |
| `src/CryBits.Client.Framework/Audio/AudioManager.cs` | 75 | SFML `Sound`/`Music` playback gated on `Options`. |
| `src/CryBits.Client.Launcher/LauncherApp.cs` | 101 | The actual loop and bootstrap. |

## 5. Core Types

### `CryBits.Client.Game` (sealed class, `IDisposable`)

```csharp
public Game(SpriteBatch spriteBatch, Connection connection)   // Game.cs:32
public void Update(float deltaTime)                           // Game.cs:57
public void Render(RenderWindow window)                       // Game.cs:64
public void StartSession(long localPlayerId)                  // Game.cs:89
public void OpenSessionScreen()                               // Game.cs:98
public void EndSession()                                      // Game.cs:105
public short Fps { get; set; }                                // Game.cs:30
```

Constructor work, in order (`Game.cs:32-55`):

1. Stores `SpriteBatch` and `Connection`; takes `spriteBatch.RenderWindow`.
2. Creates `UiContext(window.Size.X, window.Size.Y, window)` (Iguina `UISystem` + `RenderTexture` target) and `InputManager(_uiContext.UISystem, window)`.
3. Subscribes `window.LostFocus`/`GainedFocus` → `_inputManager.IsFocused`.
4. `RegisterIntentTypes()` — maps 25 `Intent` types to tag bytes 1–25 (`Game.cs:118-145`); this is required before any `IntentSender.Send`.
5. Creates `MenuScreen` with `AuthSender`, `AccountSender`, `PortraitRenderer`, `_catalog`, `connection`.
6. Registers three global handlers: `AuthHandler`, `AccountHandler`, `ContentHandler`.
7. `_audioManager.LoadSounds()` (loads every file in `Audio/Sounds`).
8. `_menuScreen.Open()`.

`Update` is strictly three calls: `_inputManager.BeginFrame()`, `_uiContext.Update(deltaTime)`, then `_activeSession?.Scheduler.Update(_activeSession.World, deltaTime)` (`Game.cs:59-61`). UI updates before simulation.

`Render` branches: if a session exists → `_activeSession.RenderPipeline.Present()`; otherwise clear black, `SetView(DefaultView)`, `_uiContext.Draw()`, blit `_uiContext.Target.Texture` as an SFML `Sprite`, `PostDraw`, `Display` (`Game.cs:66-86`).

`StartSession` is idempotent (`if (_activeSession != null) return;`) and creates exactly one `GameSession` per connection; `EndSession` disposes it and reopens the menu (`Game.cs:89-111`).

### `CryBits.Client.Core.GameSession` (internal sealed, `IDisposable`)

```csharp
public World World { get; }
public GameScreen Screen { get; }
public SystemScheduler Scheduler { get; }
public RenderPipeline RenderPipeline { get; }
public CameraManager CameraManager { get; }
public IntentSender IntentSender { get; }
```

Construction order (`GameSession.cs:60-141`) is architecturally significant:

1. `new ReplicationState(localPlayerId)` and `World = new(catalog, enableDirtyTracking: false)`.
2. `IntentSender`.
3. UI view-models (trade/party/inventory/hotbar/shop/character/stats), `Chat`, `GameInput` — all receive the **same** `World` and `IntentSender`.
4. `GameScreen` (Iguina screen, binds `GameInput` on open).
5. `CameraManager(spriteBatch.RenderWindow)`.
6. Render pipeline lists: `groundRenderers = [GroundSpriteRenderer, EntitySpriteRenderer]`, `fringeRenderers = [HealthBarRenderer, WeatherParticleRenderer, FogRenderer]` (`GameSession.cs:92-104`).
7. `MapRepository` (local JSON/chunk cache) and `ContentSender`.
8. `SnapshotApplier` + `AckSender`.
9. `SystemScheduler` with 14 systems (see §6.2).
10. Packet handlers: `MapHandler`, `ReplicationHandler`, `ChatHandler`, `PartyHandler`, `TradeHandler`, `ShopHandler`; `Dispose` unregisters exactly those six (`GameSession.cs:148-160`).

### `SystemScheduler`

```csharp
internal sealed class SystemScheduler            // Systems/SystemScheduler.cs:5
{
    private readonly List<IClientSystem> _systems = [];
    public SystemScheduler AddSimulation(IClientSystem s);   // appends, returns this
    public void Update(World world, float dt)                // foreach in order
}
```

No priority, no enable flags, no fixed-step accumulator, no inter-system messaging. Order is purely list insertion order fixed at construction.

### `ReplicationState`

```csharp
internal sealed class ReplicationState(long localPlayerId)   // Replication/ReplicationState.cs:5
{
    public long LocalPlayerId { get; }
    public EntityId? LocalPlayerEntity => GetNetworkEntity(LocalPlayerId);
    public void RegisterNetworkEntity(long id, EntityId entity);
    public void UnregisterNetworkEntity(long id);
    public EntityId? GetNetworkEntity(long id);
    public long LastAppliedServerTick { get; set; }
    public void RequestKeyframe();     // LastAppliedServerTick = 0
}
```

`RequestKeyframe()` does **not** send anything; it only zeroes the local high-water mark.

### `SnapshotApplier`

```csharp
internal sealed class SnapshotApplier(World world, ReplicationState replication, DefinitionCatalog catalog)
{
    public void Apply(KeyframePacket packet);   // :20
    public void Apply(DeltaPacket packet);      // :45
}
```

### `Connection` (Client.Framework)

```csharp
public class Connection(IClientTransport transport)          // Client.Framework/Network/Connection.cs:15
{
    public void Start(Action onDisconnected);                // :20  wires transport.OnDataReceived += PacketDispatcher.Dispatch
    public void Poll() => transport.Poll();                  // :29
    public void SendPacket<T>(T packet, DeliveryChannel delivery = ReliableOrdered) where T : IClientPacket; // :33
    public bool TryConnect();                                // :39  hardcodes "localhost", Config.Port
    public int Latency { get; }                              // :18
}
```

### `PacketDispatcher` (Client.Framework)

Static class, one process-wide `Dictionary<Type, Action<IServerPacket>>` (`Client.Framework/Network/PacketDispatcher.cs:14`). `Register(object handler)` reflects over instance methods decorated with `[PacketHandler]` and picks the first parameter assignable to `IServerPacket`; it compiles an `Expression` that converts the packet to the concrete type and passes `default` for any other parameter (`:77-93`). A duplicate packet type only logs a warning and is overwritten (`:37-41`). `Dispatch(byte[])` deserializes with `PacketSerializer.Deserialize<IServerPacket>` and swallows handler exceptions into `Console.WriteLine` (`:62-75`). Packets with no registered handler are silently dropped (there is no `else` branch).

### `InputManager`

```csharp
public class InputManager(UISystem system, RenderWindow window)   // Input/InputManager.cs:28
public bool IsFocused { get; set; } = true;
public void BeginFrame();                                  // clears per-frame pressed/released sets
public bool IsScancodePressed(Keyboard.Scancode scancode); // gated on IsFocused && UISystem.FocusedEntity == null
public bool IsKeyPressed(Keyboard.Key key);
public bool WasKeyReleased(Keyboard.Key key);              // _releasedThisFrame.Contains(key)
public Vector2i MousePosition => Mouse.GetPosition(_renderWindow);
public event EventHandler<...> MouseButtonPressed/MouseButtonReleased/MouseMoved/KeyPressed/KeyReleased/TextEntered;
```

### `CameraManager`

```csharp
internal class CameraManager(RenderWindow renderWindow)     // Rendering/Camera/CameraManager.cs:11
{
    private readonly View _gameView = new(new FloatRect(new Vector2f(0,0), new Vector2f(800, 608)));
    public Rectangle TileSight { get; private set; }        // X,Y = first tile col/row; Width,Height = last tile col/row (inclusive)
    public void ApplyFrame(Vector2f center, Rectangle tileSight);  // :29
    public void BeginWorldDraw() => _renderWindow.SetView(_gameView);        // :39
    public void BeginUIDraw()   => _renderWindow.SetView(_renderWindow.DefaultView); // :45
}
```

### `SpriteBatch`

```csharp
public sealed class SpriteBatch                           // Rendering/SpriteBatch.cs:16
{
    public RenderWindow RenderWindow { get; }             // created in ctor, 800x608, Titlebar|Close, windowed, VSync on
    public event Action? WindowCloseRequested;
    public event Action<bool>? WindowFocusChanged;
    public void Draw(Texture, Rectangle src, Rectangle dst, Color? tint = null);
    public void Draw(Texture, int x, int y, int sx, int sy, int sw, int sh, Color? tint = null);
    public void Draw(Texture, Point position, Color? tint = null);
    public void DrawText(string, int x, int y, Color, TextAlign alignment = Left);
}
```

Despite the name it is an SFML `RenderWindow` owner with **one** cached `Sprite` and **one** cached `Text` (`:26-27`, `:62-74`). Every `Draw` mutates and re-draws that single sprite immediately. It is not a deferred batcher.

## 6. Execution Model / Control Flow

### 6.1 Bootstrap and the main loop

`Program.cs` (top-level) → `new LauncherApp(args.Contains("--offline"))` → `launcher.Run()`.

`LauncherApp` constructor (`src/CryBits.Client.Launcher/LauncherApp.cs:24-52`):

1. `Directories.Create()` (creates the `Data/`, `Graphics/`, `Audio/` folder tree).
2. `OptionsRepository.Read()` → `Options.Instance` from `Data/Options.json`.
3. `RegisterComponentTypes()` → `ComponentTypes.RegisterDefault()` **plus** `ComponentTypeRegistry.Register<NetworkId>(18)` (`:96-100`). The client is the only process that registers tag 18.
4. `new SpriteBatch()` → creates and shows the `RenderWindow`, enables VSync, subscribes `Closed`/focus events.
5. Transport: `--offline` → `EmbeddedHostRunner` + `LoopbackPair`; otherwise `UdpClientTransport.Connect("localhost", Config.Port, Config.GameName)` (blocks up to 1000 ms polling for the peer).
6. `new Game(_window, _connection)`, then `_connection.Start(onDisconnected: () => _game.EndSession())`.

The loop (`LauncherApp.cs:54-86`) is:

```
while (window.IsOpen)
    connection.Poll();                  // LiteNetLib PollEvents -> PacketDispatcher.Dispatch (synchronous, on this thread)
    window.DispatchEvents();            // SFML events -> InputManager buffers/events -> Iguina
    deltaTime = stopwatch.Elapsed.TotalSeconds; stopwatch.Restart();
    game.Update(deltaTime);
    game.Render(window);
    fps counter
```

**Timestep:** fully variable. `deltaTime` is wall-clock seconds for the whole previous iteration (including render). There is no accumulator, no max-delta clamp, and no fixed-step path anywhere in the client. Frame rate is bounded by `RenderWindow.SetVerticalSyncEnabled(true)` (`Rendering/SpriteBatch.cs:38`).

**Delta semantics:** `CameraSystem`, `MovementSystem`, `FogSystem`, animation, etc. are all `dt`-scaled; `WeatherSimulationSystem` particle motion is **per-frame** (not `dt`-scaled) — see §6.7 and §11.

**Ordering consequence:** SFML events are dispatched *before* `Game.Update`, whose first statement is `InputManager.BeginFrame()` which clears the per-frame key sets. Edge-triggered queries (`WasKeyReleased`) are therefore cleared before the systems that read them run; event-based paths (`GameInput`'s `KeyReleased` handler) execute earlier, inside `DispatchEvents`, and are unaffected.

### 6.2 Per-frame system order (exact)

`SystemScheduler` is populated in `GameSession.cs:113-127` in this exact order; `Update` iterates it once per frame after `_uiContext.Update`.

| # | System | Primary reads | Primary writes | Same-frame hand-off |
| --- | --- | --- | --- | --- |
| 1 | `FadeSystem` | `FadeComponent`, `SpriteComponent` | `FadeComponent.Timer`, `SpriteComponent.Tint.A`, destroys at A=0 | consumes blood splats created last frame |
| 2 | `FogSystem` | `FogComponent` | `FogComponent.OffsetX/Y` | render-only |
| 3 | `WeatherSimulationSystem` | `WeatherParticleComponent`, `TransformComponent`, local player `Position` | `TransformComponent`, `WeatherParticleComponent.Back`, destroys particles | sees particles spawned last frame |
| 4 | `WeatherSpawnSystem` | local player `Position`, map weather | creates entity + `TransformComponent` + `WeatherParticleComponent` | new particles are not moved until next frame |
| 5 | `LightningSystem` | `LightningComponent`, local player `Position`, map weather | `LightningComponent` | renderer reads updated intensity the same frame |
| 6 | `MovementInputSystem` | `MovementComponent` (local), keyboard, map tiles, `Position.MapId` | `MovementComponent` (local), sends `MoveIntent` | local prediction visible immediately |
| 7 | `ItemPickupSystem` | `MovementComponent`, `Position`, `InventoryState`, `GroundItem` | sends `CollectItemIntent` | event/edge based |
| 8 | `MovementSystem` | `MovementComponent`, `TransformComponent`, `Position` | `MovementComponent`, `TransformComponent` | integrates what #6 wrote; feeds #9 |
| 9 | `CameraSystem` | `CameraTargetTag`, `TransformComponent`, `ReplicationState.LocalPlayerEntity` | `CameraManager` view + `TileSight` | camera uses this frame's transform |
| 10 | `AckSystem` | — | sends `AckPacket` every 0.2 s | — |
| 11 | `CharacterAnimationSystem` | `AnimationState`, `MovementComponent`, `Position`, `AttackComponent` | `AnimationState`, decrements `AttackComponent` | reads attack cooldown *before* #12/#13 write it |
| 12 | `AttackHitSystem` | `AttackHit` | `AttackComponent`, `HurtComponent`, removes `AttackHit`, spawns blood | server-confirmed hits seen next frame by #11 |
| 13 | `AttackSystem` | keyboard (`LControl`), `AttackComponent`, Iguina Trade/Shop panels | `AttackComponent`, sends `AttackIntent` | local pose shows next frame (after #11) |
| 14 | `DamageDecaySystem` | `HurtComponent` | `HurtComponent` / removes it | renderer reads result immediately |

Same-frame dependency edges that matter:

- **6 → 8 → 9**: local prediction writes `MovementComponent`, `MovementSystem` converts it to `TransformComponent`, `CameraSystem` reads that transform in the same frame. The camera never lags the predicted position by a frame.
- **11 before 12/13**: an attack initiated locally (`#13`) or confirmed by the server (`#12`) only changes the drawn attack frame on the *next* frame.
- **8 (remote branch) → 11**: the tile change written by `MovementSystem` is what `CharacterAnimationSystem` sees as `IsMoving` in the same frame.
- **4 → 3** is a one-frame delay (spawner runs after simulation).

### 6.3 Client world model and identity bridging

- The client owns an independent `World` with its own `EntityRegistry` (`_nextId` starting at 1) — `World.Entities` is created inside `World` (`src/CryBits.Simulation/Core/World.cs:14`). Client `EntityId` values are **not** server ids.
- `World` is constructed with `enableDirtyTracking: false`, so `Dirty` is null and component versioning is unused. `World.TickCount` is never incremented by the client, so every client-side component write records version `0`.
- The client **shares the server's component types** for anything replicated: `Position`, `Vitals`, `PlayerAppearance`, `LevelComponent`, `AttributesComponent`, `InventoryState`, `EquipmentState`, `HotbarState`, `GroundItem`, `NpcState`, `AttackHit`, `PlayerTag`, `NpcTag`, `GroundItemTag`, `CollidableTag`, … These are the same CLR types compiled into `CryBits.Simulation` and deserialized by MemoryPack from the wire bytes.
- The client **adds** its own component types that never travel on the wire: `NetworkId`, `TransformComponent`, `MovementComponent`, `AnimationState`, `SpriteComponent`, `NameColorComponent`, `LocalPlayerTag`, `CameraTargetTag`, `FadeComponent`, `FogComponent`, `WeatherParticleComponent`, `LightningComponent`, `AttackComponent`, `HurtComponent`.
- `NetworkId(long Value)` is the bridge: `SnapshotApplier` looks up `ReplicationState.GetNetworkEntity(serverId)`; on first sight it spawns a client entity and calls `RegisterNetworkEntity(serverId, localEntity)`, and every spawner stamps the entity with `NetworkId(serverId)`.
- `NetworkId` is registered in `ComponentTypeRegistry` at tag 18 only by the client (`LauncherApp.cs:99`); the server never registers or sends it (`src/CryBits.Simulation/ComponentTypes.cs:8-29` registers 1–16, 19, 20, 21). Tag 17 is unused.
- `Position` on the client is maintained by the spatial grid exactly as on the server: `World.SetupSpatialGrid()` subscribes to `On<Position>()` add/change/remove and keeps `SpatialGrid` (`ChunkGrid`) in sync (`src/CryBits.Simulation/Core/World.cs:23-34`). This is what makes `ChunkGrid.FindAt<GroundItem>` / `FindAt<CollidableTag>` work client-side.

### 6.4 Replication algorithm (full)

**Entry:** `ReplicationHandler` (`Network/Handlers/ReplicationHandler.cs:9-13`) forwards `KeyframePacket` and `DeltaPacket` to `SnapshotApplier`.

**Component tag table:** `ComponentTypeRegistry` (`src/CryBits.Protocol/Serialization/ComponentTypeRegistry.cs:3-16`) is a static bidirectional map `Type ↔ byte`, populated by `ComponentTypes.RegisterDefault()` at process start. Server and client must both call it; ordering of registration is irrelevant.

#### 6.4.1 `Apply(KeyframePacket)` — `SnapshotApplier.cs:20-43`

```
received = {}
for each kfEntity in packet.Entities:                      // KeyframeEntity { EntityId, Kind, Components }
    received.add(kfEntity.EntityId)
    local = replication.GetNetworkEntity(serverId)
    if local == null:
        SpawnEntity(serverId, kfEntity.Kind, kfEntity.Components)   // may no-op if required components/defs missing
        local = replication.GetNetworkEntity(serverId)              // re-read: spawner registers the mapping
    if local != null:
        ApplyComponents(local, kfEntity.Components)
replication.LastAppliedServerTick = max(LastAppliedServerTick, packet.TickNumber)
PruneStaleEntities(packet.MapId, received)
```

Keyframe apply is additive + prune: it never removes components, and the only deletions come from `PruneStaleEntities`.

#### 6.4.2 `Apply(DeltaPacket)` — `SnapshotApplier.cs:45-87`

```
if packet.BaselineTick > replication.LastAppliedServerTick:
    replication.RequestKeyframe()      // sets LastAppliedServerTick = 0
    return                             // packet discarded entirely
replication.LastAppliedServerTick = max(LastAppliedServerTick, packet.TickNumber)

for each delta in packet.Entities:                             // EntityDelta { EntityId, Kind, Action, Components, RemovedTags }
    local = replication.GetNetworkEntity(delta.EntityId)
    if local == null && delta.Action == DeltaAction.Added:
        SpawnEntity(delta.EntityId, delta.Kind, delta.Components)
        local = GetNetworkEntity(delta.EntityId)
    if local != null:
        ApplyComponents(local, delta.Components)
        for each tag in delta.RemovedTags:
            world.Remove(local, ComponentTypeRegistry.Type(tag))

for each removedId in packet.RemovedEntities:
    local = GetNetworkEntity(removedId)
    if local != null:
        UnregisterNetworkEntity(removedId)
        world.Destroy(local)
```

Notes that are verifiable in source:

- `DeltaAction.Changed` for an unknown server id is silently ignored (no spawn, no buffering).
- Component removal goes through `ComponentTypeRegistry.Type(byte)` which is `_tagToType[tag]` — a **dictionary indexer**, so an unknown tag throws `KeyNotFoundException`. The `if (removedType != null)` guard at `:72` is unreachable for that reason, and a throw propagates out of the packet handler into `PacketDispatcher`'s `try/catch` (`Client.Framework/Network/PacketDispatcher.cs:66-74`), aborting the rest of that packet.
- There is no ordering/interpolation buffer, no tick queue, and no rollback state. Packets are applied the instant they are dispatched from `Connection.Poll()`.

#### 6.4.3 `ApplyComponents` — `SnapshotApplier.cs:89-100`

For each `ComponentData`: resolve `Tag → Type`; `MemoryPackSerializer.Deserialize(type, comp.Data)`; `world.Set(localId, obj)`. Serialization is by runtime `Type`, so the concrete type must exist on both sides and be `[MemoryPackable]`. Tags with no mapping are skipped (`type == null`). Because `world.Set` takes `object`, `Position` changes flow into the spatial grid automatically.

#### 6.4.4 Entity spawn rules — `SnapshotApplier.cs:102-189`

| Kind | Required components (else no spawn) | Spawner | Extra handling |
| --- | --- | --- | --- |
| `Player` | `PlayerAppearance` **and** `Position` | `PlayerSpawner.Spawn` / `SpawnLocal` | Local player (matching `ReplicationState.LocalPlayerId`) also gets `LocalPlayerTag`, yellow name, `LevelComponent`, `AttributesComponent`, `EquipmentState`, empty `InventoryState`/`HotbarState`; after registration the full `InventoryState`, `HotbarState`, `EquipmentState`, `AttributesComponent`, `LevelComponent` from the packet are re-applied (`:151-160`). |
| `Npc` | `NpcState` **and** `Position`, plus `catalog.Npcs.Get(NpcDefId) != null` | `NpcSpawner.Spawn` | `Vitals` defaults to `(0,0,0,0)` when absent. No `Position` is set by the spawner; it arrives via `ApplyComponents`. |
| `GroundItem` | `GroundItem` **and** `Position`, plus `catalog.Items.Get(ItemDefId) != null` | `GroundItemSpawner.Spawn` | Item definition drives the texture; `Amount` on the spawned component is hardcoded to 1 (`Spawners/GroundItemSpawner.cs:19`). |

If a spawn aborts (missing def / missing component), no `NetworkId` mapping is registered, and subsequent `Changed` deltas for that server id are dropped.

#### 6.4.5 Pruning — `SnapshotApplier.cs:191-208`

Runs **only on keyframe**. Iterates all client entities; destroys those that (a) have a `Position`, (b) `Position.MapId == packet.MapId`, (c) have a `NetworkId`, and (d) whose id is absent from the keyframe. Client-only entities (weather particles, fog, lightning, blood splats) have no `Position` and are never pruned. Entities on other maps are never pruned.

#### 6.4.6 Interpolation / extrapolation

There is **no** interpolation buffer, no entity snapshot history, and no extrapolation of server state. What exists instead:

- **Remote entities:** the server sends `Position` as a discrete tile change. `MovementSystem` (`Systems/Movement/MovementSystem.cs:20-43`) detects `movement.TileX != pos.X || movement.TileY != pos.Y`, rebuilds `MovementComponent` at the new tile with a **backwards** offset (`Right → OffsetX = -32`, `Left → +32`, `Up → OffsetY = +32`, `Down → -32`), `MovementState = Walking`, and preserves the old `SpeedPixelsPerSecond`. The following `Step` slides the offset to zero at that speed, i.e. a 32 px linear slide of ~0.533 s at walk speed (60 px/s) or ~0.356 s at run speed (90 px/s). This is presentation-side smoothing of one-tile jumps, not interpolation between snapshots.
- **Local player:** predicted immediately (below). The server's `Position` for the local player is applied to the `Position` component but is deliberately **not** fed back into `MovementComponent` (`MovementSystem.cs:20` gates the resync on `!world.Has<LocalPlayerTag>(entityId)`). There is no reconciliation, no rewind, no input buffer, and no ack of a specific move.
- **Animations/effects:** driven entirely locally by `dt` (walk cycle, attack pose, hurt flash, fade, fog, weather).

### 6.5 Movement pipeline, step by step

```
key held (arrow, scancode)                        [MovementInputSystem.cs:43-47]
  └─ throttle: at most one check per 0.030 s, only when MovementState == Stopped   [:31-33, :41]
       ├─ intentSender.Send(new MoveIntent(default, dir, Walking|Moving))           [:56]   (sequenced)
       │     └─ server: IntentIngress stamps SourceEntityId, MovementSystem moves the authoritative tile
       └─ local prediction:
            desired = LShift ? Moving : Walking                                    [:52-54]
            nextTile = tile + dir
            if map tile blocked OR CollidableTag entity at nextTile:
                 set only Direction, no movement                                    [:71-82]
            else set MovementComponent(nextTile, offset = ∓32 on one axis, speed, desired, dir)  [:84-95]
                                                                                            |
MovementSystem (same frame)                                                                 v
  if not LocalPlayerTag and Position.Tile != Movement.Tile: rebuild MovementComponent from Position
  Step(): offset += speed*dt toward 0, snap |offset| < 0.1 to 0, on overshoot/arrival -> Stopped
  TransformComponent = (TileX*32 + OffsetX, TileY*32 + OffsetY)                    [MovementSystem.cs:57-101]
                                                                                            |
CameraSystem (same frame): centre = (Transform.X+16, Transform.Y+16)                        v
CharacterAnimationSystem: IsMoving -> pendulum walk frames, attack pose if AttackComponent > 0.375
                                                                                            |
server delta (Position for local player)                                                    v
  ApplyComponents -> world.Set(Position)  —— does NOT alter MovementComponent (LocalPlayerTag skip)
```

Timing constants:

| Constant | Value | Client use | Server counterpart |
| --- | --- | --- | --- |
| `Grid` | 32 px | tile→pixel math | same |
| `WalkSpeedPixelsPerSecond` | 60 /s | slide speed, walk animation `0.15 s × (60 / speed)` | none (server moves one tile per accepted intent, instantly) |
| `RunSpeedPixelsPerSecond` | 90 /s | run slide speed | none |
| `AttackSpeed` | 750 ms | local cooldown `AttackSpeed/1000f` | `AttackSpeedTicks = 15` at 20 Hz = 750 ms |
| Movement input throttle | 0.030 s | `MovementInputSystem` | — |
| Attack input throttle | 0.030 s | `AttackSystem` | — |
| Pickup cooldown | 0.250 s | `ItemPickupSystem` | — |
| Ack interval | 0.2 s | `AckSystem` | `AckHandler` consumes `LastReceivedTick` |
| Tick rate | — | none | 20 Hz (`PeriodicTimer(1000/20)`) |

Because `MovementState` must be `Stopped` to start a new move, the practical cadence of accepted local moves is one tile per slide duration (≈0.533 s walking / ≈0.356 s running), independent of frame rate.

### 6.6 Networking

**Transport.** `UdpClientTransport` (`Client.Framework/Network/Transport/UdpClientTransport.cs:7-66`) owns a LiteNetLib `NetManager` + `EventBasedNetListener`. `NetworkReceiveEvent` copies `reader.GetRemainingBytes()` and invokes `OnDataReceived` inline; `Poll()` is `_netManager.PollEvents()`. `Send` maps `DeliveryChannel` straight onto LiteNetLib's `DeliveryMethod` via a cast.

**Wiring order.** `Connection.Start` subscribes `transport.OnDisconnected` and `transport.OnDataReceived += PacketDispatcher.Dispatch` (`Connection.cs:20-25`). In the launcher this happens *after* `Game` construction, but `UdpClientTransport.Connect` (and its 1 s connect poll) happens *before* `Connection` exists, so `OnConnected` has no subscriber during the initial handshake.

**Outbound channels used by the client:**

| Sender | Packet | Channel |
| --- | --- | --- |
| `AuthSender` | `ConnectPacket`, `RegisterPacket` | ReliableOrdered (default) |
| `AccountSender` | `CreateCharacterPacket`, `CharacterUsePacket`, `CharacterCreatePacket`, `CharacterDeletePacket` | ReliableOrdered |
| `ContentSender` | `RequestMapPacket` | ReliableUnordered |
| `IntentSender` | `IntentPacket` | Sequenced |
| `AckSender` | `AckPacket` | ReliableOrdered |

**Client vs server `PacketDispatcher` (differences):**

| Aspect | Client (`Client.Framework/Network/PacketDispatcher.cs`) | Server (`Host/Network/PacketDispatcher.cs`) |
| --- | --- | --- |
| Scope | `static`, process-wide | instance, injected via DI |
| Packet direction | `IServerPacket` | `IClientPacket` |
| Delegate shape | `Action<IServerPacket>` | `Action<Session, IClientPacket>` |
| Handler signature support | one `IServerPacket` parameter; other params get `default` | first param must be `Session` or `EntityId`, second is the packet; `EntityId` variant is null-guarded on `Session.Character.HasValue` |
| Duplicate registration | logs a warning and overwrites | throws `InvalidOperationException` |
| Unregister | supported (used by `GameSession.Dispose`) | not present |
| Unknown packet | silently ignored | logs a warning |
| Handler exception | caught, written to `Console` | not caught in `Dispatch` |

The full server-packet → handler → mutation mapping:

| Server packet | Handler (`file:line`) | Mutation |
| --- | --- | --- |
| `JoinPacket` | `AccountHandler.Join` (`AccountHandler.cs:11`) | `Game.StartSession(PlayerId)` → creates `GameSession` (new `World`, scheduler, replication, handlers). No world data yet. |
| `CreateCharacterPacket` | `AccountHandler.CreateCharacter` (`:17`) | Menu screen only. |
| `CharactersPacket` | `AccountHandler.Characters` (`:23`) | Builds `TempCharacter[]`; character-select screen. |
| `JoinGamePacket` | `AccountHandler.JoinGame` (`:38`) | `Game.OpenSessionScreen()` → `GameScreen.Open()` → `UiContext.CurrentScreen = Game`; world starts rendering. |
| `ConnectPacket` | `AuthHandler.Connect` (`AuthHandler.cs:18`) | `catalog.Classes = []`; show character list with no entries. |
| `AlertPacket` | `AuthHandler.Alert` (`:12`) | Iguina info message box ("Server"). |
| `ClassesPacket` | `ContentHandler.Classes` (`ContentHandler.cs:11`) | `catalog.Classes = packet.List`; class labels refresh. |
| `ItemsPacket` | `ContentHandler.Items` (`:18`) | `catalog.Items = packet.List`. |
| `NpcsPacket` | `ContentHandler.Npcs` (`:24`) | `catalog.Npcs = packet.List`. |
| `ShopsPacket` | `ContentHandler.Shops` (`:30`) | `catalog.Shops = packet.List`. |
| `MapRevisionPacket` | `MapHandler.MapRevision` (`MapHandler.cs:24`) | Destroys every other `PlayerTag` entity; loads the map from `MapRepository`; sets `world.CurrentMap`; music; sends `RequestMapPacket{true}`. |
| `MapPacket` | `MapHandler.Map` (`:49`) | Preserves same-map chunks, sets `world.CurrentMap`, saves the map to disk, `WeatherSpawner.Reset(DefaultWeather)`, `FogSpawner.Spawn(DefaultFog)`, music. |
| `ChunkRevisionPacket` | `MapHandler.HandleChunkRevision` (`:73`) | If `Version < 0`: removes `map.Chunks[(X,Y)]`. Otherwise nothing. |
| `ChunkPayload` | `MapHandler.ChunkPayload` (`:80`) | MemoryPack-deserializes `TileData[,]`; inserts or merges a `MapChunk` (per-field `??` fallback to the existing value). |
| `KeyframePacket` | `ReplicationHandler.Handle` (`ReplicationHandler.cs:10`) | `SnapshotApplier.Apply`: spawn missing entities, apply all components, bump `LastAppliedServerTick`, prune stale local entities. |
| `DeltaPacket` | `ReplicationHandler.Handle` (`:13`) | `SnapshotApplier.Apply`: baseline guard, spawn `Added`, apply `Components`, remove `RemovedTags`, destroy `RemovedEntities`, bump `LastAppliedServerTick`. |
| `MessagePacket` | `ChatHandler.Message` (`ChatHandler.cs:11`) | `Chat.AddText(text, colour)` (ring buffer of 50 lines). |
| `PartyPacket` | `PartyHandler.Party` (`PartyHandler.cs:14`) | Party view-model `Members` (empty list clears it). |
| `PartyInvitationPacket` | `PartyHandler.PartyInvitation` (`:29`) | If `Options.Instance.Party` → invitation dialog, else sends `PartyDeclineIntent`. |
| `TradePacket` | `TradeHandler.Trade` (`TradeHandler.cs:15`) | `TradeView.Open(packet.State)`. |
| `TradeInvitationPacket` | `TradeHandler.TradeInvitation` (`:21`) | Dialog, or auto-send `TradeDeclineIntent` when `Options.Instance.Trade` is false. |
| `TradeStatePacket` | `TradeHandler.TradeState` (`:33`) | `TradeView.SetStatus((TradeStatus)packet.State)`. |
| `TradeOfferPacket` | `TradeHandler.TradeOffer` (`:39`) | Updates own or partner offer in `TradeViewModel`. |
| `ShopOpenPacket` | `ShopHandler.ShopOpen` (`ShopHandler.cs:12`) | `ShopView.Open(shop)` from catalog, or `ShopView.Close()` if the id is unknown. |
| `MapsPacket` | — (unregistered) | Silently dropped by `PacketDispatcher.Dispatch`. |

Notable behavioural facts:

- `AuthHandler.Connect` clears `catalog.Classes` and shows the character list; `AccountHandler.Join` is what creates the session; `JoinGamePacket` is what *shows* the game screen. So the world exists (and starts receiving `Map`/`Keyframe`/`Delta`) while the menu is still on screen.
- `PacketDispatcher` is static, so handlers registered by `Game`'s constructor are never unregistered; `GameSession.Dispose` unregisters only its six handlers, by packet type, and will also drop a handler registered by a different instance for the same packet type.

### 6.7 Rendering pipeline

```
Game.Render
  └─ RenderPipeline.Present()                                   [RenderPipeline.cs:18-27]
       RenderWindow.Clear(Black)
       InGame()                                                // only if UiContext.CurrentScreen == Game
         CameraManager.BeginWorldDraw()                        // SetView(world View) — world pixel coordinates
         TilemapRenderer.DrawPanorama()                        // panorama sprite at world (0,0)
         TilemapRenderer.DrawLayer(Layer.Ground)
         GroundSpriteRenderer.Render()                         // blood splats, ground items
         EntitySpriteRenderer.Render()                         // characters, y-sorted
         TilemapRenderer.DrawLayer(Layer.Fringe)
         HealthBarRenderer.Render()
         WeatherParticleRenderer.Render()                      // particles + full-screen lightning quad
         FogRenderer.Render()
       DrawUI()
         CameraManager.BeginUIDraw()                           // SetView(DefaultView) — screen pixels
         UiContext.Draw()                                      // Iguina renders into its RenderTexture and Display()s it
         draw UiContext.Target.Texture as an SFML Sprite (full screen)
         UiContext.PostDraw?.Invoke()                          // Iguina custom draw hooks (item icons, portraits…)
       RenderWindow.Display()
```

Frame diagram with the loop:

```
 ┌──────────────────────────── main thread (LauncherApp.Run) ────────────────────────────┐
 │                                                                                       │
 │  connection.Poll()  ── LiteNetLib PollEvents ──► PacketDispatcher.Dispatch             │
 │        │                                            ├─ KeyframePacket → SnapshotApplier │
 │        │                                            ├─ DeltaPacket    → SnapshotApplier │
 │        │                                            ├─ MapPacket/ChunkPayload → World  │
 │        │                                            └─ chat/party/trade/shop → UI VMs  │
 │        ▼                                                                              │
 │  RenderWindow.DispatchEvents()  ──► InputManager buffers + GameInput/UI event handlers │
 │        ▼                                                                              │
 │  deltaTime = stopwatch.Elapsed; Restart                                               │
 │        ▼                                                                              │
 │  Game.Update(dt)                                                                       │
 │    InputManager.BeginFrame()   (clears per-frame pressed/released sets)                │
 │    UiContext.Update(dt)        (Iguina)                                                │
 │    SystemScheduler.Update(world, dt)                                                   │
 │       fade → fog → weather-sim → weather-spawn → lightning →                          │
 │       move-input → pickup → movement → camera → ack →                                  │
 │       animation → attack-hit → attack-input → damage-decay                             │
 │        ▼                                                                              │
 │  Game.Render(window) → RenderPipeline.Present()                                        │
 │       clear → world layers + entities + effects → UI target blit → Display             │
 └───────────────────────────────────────────────────────────────────────────────────────┘
   ▲                                                                                     │
   └──────────────────────────── next iteration ──────────────────────────────────────────┘
```

**Which SFML types appear where:**

| SFML type | Used by |
| --- | --- |
| `RenderWindow`, `VideoMode`, `Styles`, `State` | `SpriteBatch` ctor (`:31-38`), `Game.Render`, `RenderPipeline` |
| `View`, `FloatRect`, `SetView` | `CameraManager` (`:14`, `:39`, `:45`), `Game.Render` menu path |
| `Sprite`, `Texture`, `IntRect`, `Vector2f` | `SpriteBatch.Draw`; `Game.Render`/`RenderPipeline` blit the UI `RenderTexture.Texture` as a `Sprite` |
| `Text`, `Font` | `SpriteBatch.DrawText` (font `Fonts.Default`, size 10, 1 px outline) |
| `VertexArray`, `Vertex`, `PrimitiveType.Triangles`, `RenderStates` | `TilemapRenderer` (one array per tile texture index), `WeatherParticleRenderer` |
| `Color` | every renderer; also stored inside `SpriteComponent.Tint` and `NameColorComponent` |
| `RenderTexture` | `UiContext.Target` (Iguina off-screen surface) |
| `SFML.Audio.Sound` / `Music` | `AudioManager` |

**Camera math** (`Systems/Core/CameraSystem.cs:14-43`): picks the first entity with `CameraTargetTag` + `TransformComponent`, else `ReplicationState.LocalPlayerEntity`. Requires both alive and a `TransformComponent`, else the view is left untouched for that frame.

```
cx = Transform.X + 16            cy = Transform.Y + 16            // centre on the entity's tile centre
TileSight.Left   = max(0, (cx - 400) / 32)
TileSight.Top    = max(0, (cy - 304) / 32)
TileSight.Right  = (cx + 400) / 32          // integer division, not clamped
TileSight.Bottom = (cy + 304) / 32
_cameraView.Center = (cx, cy)
```

The view is 800×608 (`ScreenWidth`/`ScreenHeight`), i.e. 1:1 with the window; there is no zoom. `TileSight.Width`/`Height` hold the **last** visible tile index (an inclusive max), which the tilemap renderer and culling both treat as inclusive.

**TilemapRenderer** (`Rendering/Map/TilemapRenderer.cs`):

1. `DrawLayer(layer)` clears every cached `VertexArray` (`:26-27`).
2. Chunk range: `[TileSight.X/32 .. TileSight.Width/32] × [TileSight.Y/32 .. TileSight.Height/32]`; missing chunks are skipped.
3. For each 32×32 chunk tile: skip if outside `TileSight`, skip if `Texture == 0` (`IsVisible`), skip if `data.Layer != layerType`, and **skip all auto-tiles** (`if (!data.IsAutoTile)` at `:57` — auto-tiles are never drawn by this renderer).
4. Quad position `tileX*32, tileY*32`; texture coordinates `data.SourceX * 32, data.SourceY * 32`, size 32×32.
5. One `VertexArray` per tile texture index, drawn once with `new RenderStates(Textures.Tiles[texIndex])`. Tile tint is the map tint: `Color(map.ColorArgb >> 16, >> 8, >> 0)`.
6. `DrawPanorama` draws `Textures.Panoramas[map.Panorama]` at world `(0,0)` in the *world* view, so it scrolls with the camera rather than being screen-anchored.

**Entity sprite sorting** (`Rendering/Entities/EntitySpriteRenderer.cs`): collect every entity that has `TransformComponent` + `SpriteComponent` + `AnimationState` + `PlayerAppearance`; sort ascending by `Transform.Y` (top of screen first, i.e. painter's algorithm on the feet line); then per entity draw shadow (`Textures.Shadow`, `destY = Y + frameH - shadowH + 5`, width = frame width), sprite frame, and centred name at `(X + frameW/2, Y - frameH/2)`. No z-index component exists.

**Sprite sheet animation** (`Rendering/Entities/SpriteSheet.cs`, `Systems/Character/CharacterAnimationSystem.cs`):

- `SpriteSheet.Default = (Columns 3, Rows 4, RowDown 0, RowLeft 1, RowRight 2, RowUp 3)`; frame size = texture / (3, 4).
- Direction row comes from `Position.Direction`, falling back to `MovementComponent.Direction`.
- Idle → `FrameX = 1`, timer 0. Walk → pendulum `0 → 1 → 2 → 1 → 0` with `frameTime = 0.15 s × (60 / currentSpeed)` (so 0.15 s walking, 0.10 s running).
- Attack → `FrameX = columns-1` (2), timer 0, **while `AttackCountdown > 0.375`**; the system itself decrements `AttackCountdown` by `dt` (`:25-30`).
- Hurt is a render-time tint, not an animation: `(205,125,125, alpha)` when `HurtComponent` is present (`EntitySpriteRenderer.cs:44`, `:84-86`).

**Effects:**

- `WeatherParticleRenderer`: one `VertexArray` of 32×32 quads; source `(32,0)` for snow, `(0,0)` for rain/thunder, tint `(255,255,255,150)`; after the batch, for every entity with `LightningComponent.Intensity > 0` it draws `Textures.Blank` across `(0,0,800,608)` with `alpha = Intensity`.
- `FogRenderer`: for each `SpriteComponent + FogComponent` entity, draws a `(0,0,800,608)` destination from a source rect at `(OffsetX, OffsetY)`.
- Both the fog quad and the lightning quad are drawn **in world coordinates** (the world `View` is still active), so their on-screen position shifts with the camera; the weather particle transforms are also world coordinates even though the spawner seeds them in the `-32 .. ScreenWidth/Height` range (`Systems/Map/WeatherSpawnSystem.cs:58-74`).
- `HealthBarRenderer`: only when `0 < Hp < MaxHp`; background `Textures.Bars` source row y=4, fill row y=0, `fillWidth = Hp * frameW / MaxHp`, at `Y + frameH + 4`.
- `GroundSpriteRenderer`: every entity with `TransformComponent + SpriteComponent` and **no** `AnimationState` (ground items, blood splats); uses `SourceRect` if set, else the whole texture.

**UI overlay renderers** (`Rendering/UI/*`) are not part of `RenderPipeline`. They are constructed in `GameSession` and `Game` and handed to Iguina views, which invoke them from `UiContext.PostDraw` (e.g. item icons, equipment slots, portraits). `PortraitRenderer` is also used by `MenuScreen` for character selection.

### 6.8 Audio

All audio goes through `CryBits.Client.Framework.Audio.AudioManager` (SFML `Sound`/`Music`); there is no Iguina audio wiring in `UiContext` (it constructs only `SfmlRenderer` and `SfmlInputProvider`, `UI/UiContext.cs:51-56`).

| Trigger | Call | Gate |
| --- | --- | --- |
| `Game` ctor | `_audioManager.LoadSounds()` — loads every file in `Audio/Sounds` | — |
| `LightningSystem.TryThunder` (1/1000 per frame when weather is `Thunder`) | `PlaySound(Thunder1..4)` | `Options.Instance.Sounds` |
| `WeatherSpawner.Reset` on map load, `Rain` or `Thunder` | `PlaySound(Sounds.Rain, loop: true)` after `StopAllSounds()` | `Options.Instance.Sounds` |
| `MapHandler.MapRevision` / `Map` | `PlayMusic(map.Music)` or `StopMusic()` | `Options.Instance.Musics` |
| Menu / options views (UI lane) | `PlayMusic(Musics.Menu)` | `Options.Instance.Musics` |

`AudioManager.PlayMusic` returns early if a device already exists, so repeated calls are no-ops until `StopMusic` (`Client.Framework/Audio/AudioManager.cs:50-65`). Volume is hardcoded to 20 for both sounds and music.

### 6.9 Commands / chat

`Chat` (UI lane, `UI/Game/Chat.cs:26-29`) constructs `ChatCommandDispatcher(AddText)` and registers exactly three commands: `PartyInviteCommand`, `PartyLeaveCommand`, `TradeInviteCommand`.

Flow: `GameInput` binds `InputManager.KeyReleased` while the game screen is open (`UI/Game/GameScreen.cs:100-105`); Enter calls `Chat.Type()` which toggles the chat panel and, on close, takes the text input value. If `ChatCommandDispatcher.TryDispatch` returns false, `Chat.SendMessage` maps the first character to a chat channel (`'` global, `!name` private, default map) and sends `ChatMessageIntent` (`Chat.cs:77-103`).

`ChatCommandDispatcher.TryDispatch` (`Commands/ChatCommandDispatcher.cs:24-47`):

- returns `false` for anything not starting with `/` (so the caller handles it as chat);
- splits off the verb; `/help` is built in and lists every registered command (`Verb — HelpText`);
- unknown verb → writes `"Unknown command '/x'. Type /help for a list of commands."` in red and returns `true` (consumed);
- known verb → `command.Execute(parts[1..])` and returns `true`.

Commands only send intents through `IntentSender` (`PartyInviteCommand.cs:22`, `PartyLeaveCommand.cs:12`, `TradeInviteCommand.cs:22`); they do not touch the world or the UI beyond `writeLine`. `/party` and `/trade` without arguments print a usage line instead of sending.

## 7. Data Model

### 7.1 Wire packets consumed by the client

| Packet | Union id | Fields | Emitted by |
| --- | --- | --- | --- |
| `KeyframePacket` | 21 | `TickNumber`, `MapId`, `List<KeyframeEntity>{EntityId, Kind, Components}` | `CharacterService.Join` only (`Host/Services/CharacterService.cs:263-265`) |
| `DeltaPacket` | 24 | `TickNumber`, `BaselineTick`, `MapId`, `List<EntityDelta>`, `List<long> RemovedEntities` | `DeltaReplicator` on every tick with dirty components/events, `Sequenced` |
| `ChunkPayload` | 22 | `MapId`, `ChunkX/Y`, `Version`, `byte[] TileData` (MemoryPack `TileData[,]`), `WeatherOverride?`, `FogOverride?`, `LightingOverride?` | `DeltaReplicator.SendChunkPayload`, `CharacterService.Join` (initial neighbourhood), `ReliableOrdered` |
| `ChunkRevisionPacket` | 23 | `MapId`, `ChunkX/Y`, `Version` | `DeltaReplicator.SendChunkEviction` with `Version = -1` |
| `MapPacket` | 6 | `Map` **with `Chunks = []`** (non-editor) | `ContentSender.Map` |
| `MapRevisionPacket` | 7 | `MapId` | map change |
| `MapsPacket` | 5 | `Dictionary<Guid, Map>` | only in response to `RequestMapsPacket` (editor); **no client handler** |
| `JoinPacket` | 14 | `PlayerId` | `AccountSender.Join` |
| `JoinGamePacket` | 10 | — | end of join sequence |
| `MessagePacket` | 4 | `Text`, `ColorArgb` | chat/event fanout |
| `PartyPacket` / `PartyInvitationPacket` | 8 / 9 | `MemberIds[]` / `PlayerInvitation` | party service |
| `TradePacket` / `TradeInvitationPacket` / `TradeStatePacket` / `TradeOfferPacket` | 17–20 | state, invitation, status, `Own`, `Items` | trade service |
| `ShopOpenPacket` | 16 | `Id` | shop service |
| `ClassesPacket` / `ItemsPacket` / `NpcsPacket` / `ShopsPacket` | 11 / 13 / 12 / 15 | catalog lists | join sequence |
| `ConnectPacket` (server) / `AlertPacket` | 2 / 3 | — / `Message` | auth service |

`IServerPacket` union is defined at `src/CryBits.Protocol/Packets/Server/IServerPacket.cs:6-30`.

### 7.2 Component tag registry (wire contract)

`ComponentTypes.RegisterDefault()` (`src/CryBits.Simulation/ComponentTypes.cs:8-29`):

| Tag | Component | Replicated to client? | Client consumer |
| --- | --- | --- | --- |
| 1 | `Position` | yes | spatial grid, movement sync, weather/camera/anim |
| 2 | `PlayerTag` | yes | `MapHandler` player cleanup |
| 3 | `NpcTag` | yes | spawner / kind detection |
| 4 | `Vitals` | yes | `HealthBarRenderer`, spawners |
| 5 | `LevelComponent` | yes (local only in practice) | `SpawnLocal`, character view |
| 6 | `AttributesComponent` | yes (local) | `SpawnLocal` |
| 7 | `PlayerAppearance` | yes | `EntitySpriteRenderer` (name), spawners |
| 8 | `InventoryState` | yes (local) | `ItemPickupSystem`, inventory VM |
| 9 | `EquipmentState` | yes (local) | `SpawnLocal`, equipment VM |
| 10 | `HotbarState` | yes (local) | hotbar VM |
| 11 | `AttackCooldown` | yes | **no client reader found** |
| 12 | `NpcState` | yes | spawner (`NpcDefId`) |
| 13 | `GroundItem` | yes | `ItemPickupSystem`, `GroundItemSpawner` |
| 14 | `GroundItemTag` | yes | kind detection (server-side) |
| 15 | `ShopState` | yes | no client system reads it (UI lane) |
| 16 | `XpShareComponent` | yes | no client reader in scope |
| 19 | `MapLoadingTag` | yes | no client reader |
| 20 | `AttackHit` | yes | `AttackHitSystem` |
| 21 | `CollidableTag` | yes | `MovementInputSystem` blocking check |
| 18 | `NetworkId` | **no** (client-only registration) | id bridge, pruning |

### 7.3 Client-only component shapes

```csharp
sealed record TransformComponent(int X, int Y);                                            // pixels
sealed record MovementComponent(int TileX, int TileY, float OffsetX, float OffsetY,
                                float SpeedPixelsPerSecond, Movement MovementState, Direction Direction);
sealed record AnimationState(int FrameX, int FrameY, float Timer, CharacterAnimation Current);
sealed record SpriteComponent(Texture Texture, System.Drawing.Rectangle? SourceRect, Color Tint);
sealed record NetworkId(long Value);
sealed record AttackComponent(float AttackCountdown = 0f);
sealed record HurtComponent(float HurtCountdown = HurtComponent.Duration);   // Duration = 0.325
sealed record FadeComponent(float Timer = 0f, float IntervalSeconds = 0.1f, byte AmountPerTick = 1);
sealed record FogComponent(float SpeedX, float SpeedY, float OffsetX, float OffsetY);
sealed record WeatherParticleComponent(int Speed, int Start, bool Back, WeatherType Type);
sealed record LightningComponent(byte Intensity = 0, float DecayAccumulator = 0f);
sealed record NameColorComponent(Color Value);
sealed record CameraTargetTag;  sealed record LocalPlayerTag;
```

`SpriteComponent` embeds an SFML `Texture` and `Color`, so this component graph cannot be serialized or shared with the server — it is a rendering handle, not data.

### 7.4 Client-side persistence

- `MapRepository.LoadMap(id)` / `SaveMap(map)` (`src/CryBits.Persistence/Repositories/MapRepository.cs:23-39`) read/write `Content/Map/<id>/manifest.json` (JSON, chunks stripped) plus `chunks/<x>_<y>.chunk` (raw MemoryPack `MapChunk`). `MapHandler` loads on `MapRevisionPacket` and **saves** every incoming `MapPacket` (`Network/Handlers/MapHandler.cs:34,61`), so the client keeps a local map cache.
- `ChunkPayload` deserializes `TileData[,]` with MemoryPack and merges into `map.Chunks`, preserving existing fields when a payload field is null (`:89-101`).

## 8. Contracts & Boundaries

**Public surface of `CryBits.Client` consumed outside the assembly:** `CryBits.Client.Game` (public sealed, constructor `(SpriteBatch, Connection)`, `Update`, `Render`, `Fps`, `StartSession`, `OpenSessionScreen`, `EndSession`), `CryBits.Client.Rendering.SpriteBatch` (public, owns `RenderWindow`), `CryBits.Client.Rendering.IRenderer` (public interface), `CryBits.Client.Rendering.Entities.SpriteSheet` (public record), `CryBits.Client.Input.InputManager` (public class). Everything else in this scope is `internal` (e.g. `GameSession`, `SystemScheduler`, `SnapshotApplier`, all handlers/senders/systems).

**Leakage of third-party types through client signatures:**

- `SpriteBatch.Draw` takes `SFML.Graphics.Texture` / `SFML.Graphics.Color` and exposes `SFML.Graphics.RenderWindow`.
- `SpriteComponent` stores `SFML.Graphics.Texture` and `Color`; `NameColorComponent` stores `Color`; `MovementComponent` stores `CryBits.Definitions.Common.Movement/Direction`.
- `CameraManager` exposes `System.Drawing.Rectangle`; `TileSight` is in `System.Drawing` while `MapChunk`/tiles use that same rectangle convention.
- `ChatCommandDispatcher` and `IChatCommand` take `Action<string, SFML.Graphics.Color>`; `Chat` (UI lane) mixes `SFML.Graphics.Color` and `System.Drawing.Color`.
- `Connection.SendPacket<T>` is generic over `IClientPacket` and takes `CryBits.Transport.DeliveryChannel`; `UdpClientTransport` casts `DeliveryChannel` to LiteNetLib's `DeliveryMethod`.

**Cross-project internal access:** none of the client code uses reflection or `InternalsVisibleTo` to reach host internals; it only consumes public `CryBits.Simulation` types and `CryBits.Protocol` packets. The launcher (`CryBits.Client.Launcher`) additionally references `CryBits.Host` for offline mode and reaches into `WorldHost`, `SessionManager`, `HostPipelineBuilder`, `DeltaEncoder`, `InterestManager`, `IntentFunnel`, and the host services (`Offline/EmbeddedHostRunner.cs:1-58`).

**Events raised/consumed:** `SpriteBatch.WindowCloseRequested`, `SpriteBatch.WindowFocusChanged`, `InputManager.*` (six SFML-mirroring events), `UiContext.PostDraw`. No ECS-level event subscription is used by client systems; they poll `world.All` and components directly (`World.Events` exists but is only used internally by `SetupSpatialGrid`).

**Static/global state:** `PacketDispatcher._handlers`, `ComponentTypeRegistry`, `IntentRegistry`, `Textures.*` (all textures loaded in static initializers), `Options.Instance`, `Globals.Config`, `Sounds`/`Musics` constants. These are process-wide and shared with the editors if both run in one process.

## 9. Configuration & Tunables

| Setting | Location | Default | Effect |
| --- | --- | --- | --- |
| `ScreenWidth` / `ScreenHeight` | `Definitions/Globals.cs:30-32` | 800 / 608 | window size, view size, UI RenderTexture size, weather spawn range, fog/lightning quad size |
| `Grid` | `Definitions/Globals.cs:9` | 32 | tile size; all world↔pixel conversions |
| `WalkSpeedPixelsPerSecond` | `Globals.cs:22` | 60 | local & remote slide speed; walk animation frame time |
| `RunSpeedPixelsPerSecond` | `Globals.cs:27` | 90 | run slide speed |
| `AttackSpeed` | `Globals.cs:17` | 750 ms | local attack cooldown |
| `MaxInventory` / `MaxHotbar` | `Globals.cs:12-14` | 30 / 10 | allocated `InventoryState`/`HotbarState` arrays; pickup slot scan |
| `MaxRainParticles` / `MaxSnowParticles` | `Globals.cs:35-37` | 100 / 635 | weather spawn caps |
| `SnowMovement` | `Globals.cs:41` | 10 | snow horizontal drift amplitude |
| `Config.Port` / `Config.GameName` | `Definitions/ServerConfig.cs:9-11` | 7001 / "CryBits" | connect address key; **client never loads `settings.json`**, so these are the compile-time defaults |
| Movement/attack throttle | `MovementInputSystem.cs:22`, `AttackSystem.cs:21` | 0.030 s | max input poll cadence |
| Pickup cooldown | `ItemPickupSystem.cs:19` | 0.250 s | prevents intent spam |
| Ack interval | `AckSystem.cs:8` | 0.2 s | ack frequency → server `BaselineTick` freshness |
| `ThrottleInterval` reset style | `AttackSystem.cs:31` resets to 0, `MovementInputSystem.cs:33` subtracts | — | attack rate drifts slower than 30 ms; movement keeps cadence |
| Walk/attack frame time | `CharacterAnimationSystem.cs:11-12` | 0.15 s / 0.375 s | animation cadence and attack-pose window |
| `HurtComponent.Duration` | `Components/HurtComponent.cs:5` | 0.325 s | red flash length |
| `FadeComponent` defaults | `Components/FadeComponent.cs:3` | 0.1 s, 1 alpha | blood splat lifetime ≈ 25.5 s from alpha 255 |
| `LightningDecayInterval` | `LightningSystem.cs:19` | 0.025 s | −10 intensity per interval (190 → 0 in ~0.475 s) |
| `SnowDriftInterval` | `WeatherSimulationSystem.cs:15` | 0.035 s | snow X-step cadence |
| `SpriteSheet.Default` | `Rendering/Entities/SpriteSheet.cs:7` | 3×4, rows D/L/R/U | frame slicing for every character texture |
| VSync | `SpriteBatch.cs:38` | enabled | caps frame rate at display refresh |
| `ClickToExit`/UI theme path | `Client.Framework/Constants/Directories.cs:17` | `Data/UI` | Iguina `SystemStyle.json`, `Layout.json` |

## 10. Extension Points

**Add a client-only component.** Create a `sealed record` in `src/CryBits.Client/Components/`, add it to entities via `world.Set`/`SpawnBuilder.With`, read it in a system or renderer. Do **not** register it in `ComponentTypeRegistry` unless it is also server-side — tag 18 (`NetworkId`) is the only client-registered tag, and registering more would collide with the server's tag space (server tags are 1–16, 19–21).

**Add a client system.** Implement `IClientSystem` (`Systems/IClientSystem.cs:5`), then add one `.AddSimulation(new X())` line in `GameSession.cs:113-127`. Position in that chain *is* the execution order; there is no other registration mechanism. Systems must be world-polling and idempotent per frame; there is no event bus.

**Add a packet handler.** Create an `internal class` with a `[PacketHandler] internal void M(SomeServerPacket p)` method and register the instance in `GameSession` (in-game) or `Game` (pre-session) constructor. Handler dependencies are constructor-injected. If registering a type already handled, the client silently overwrites (warning on console).

**Add an outgoing packet.** Add a `IClientPacket` implementation with a free `[MemoryPackUnion]` id in `src/CryBits.Protocol/Packets/Client/IClientPacket.cs`, and a sender method calling `connection.SendPacket(packet, channel)`.

**Add an intent.** Define a `[MemoryPackable] record` deriving from `Intent`, register it with a free tag in `Game.RegisterIntentTypes` (`Game.cs:118-145`, tags 1–25 used), and send with `IntentSender.Send`. The server must make the matching `IntentRegistry.Register` call — the registry lives in `CryBits.Protocol` but is populated by each process.

**Add a spawnable entity kind.** Extend `EntityKind` (`Protocol/Packets/Server/KeyframePacket.cs:21-26`), add a case in `SnapshotApplier.SpawnEntity` (`:102-110`), and write a spawner under `src/CryBits.Client/Spawners/` that stamps `NetworkId` and `Position` (both are prerequisites for pruning and spatial queries).

**Add a chat command.** Implement `IChatCommand` and register it in the `Chat` constructor chain (`UI/Game/Chat.cs:26-29`). There is no per-command registration outside `Chat`.

**Add a map/tile layer or render stage.** `Layer` has exactly `Ground` and `Fringe`; a new stage means adding an `IRenderer` to `groundRenderers` or `fringeRenderers` in `GameSession.cs:92-101`.

## 11. Cross-Cutting Observations

- **The client does not run the server simulation.** It uses `CryBits.Simulation` types (`World`, `EntityRegistry`, `ChunkGrid`, `CommandBuffer`, `SpawnBuilder`, components, intents) but none of its systems: `GameSession.cs:113-127` registers only `IClientSystem`s, and `RenderPipeline`/`MovementSystem` here are client types that merely share names with `CryBits.Simulation.Systems.Movement.MovementSystem` (server) — two different classes with different algorithms (`Client/Systems/Movement/MovementSystem.cs:10` vs `Simulation/Systems/Movement/MovementSystem.cs:11`).
- **Client-side movement is predicted without reconciliation.** `MovementInputSystem` writes the local player's tile and offset (`:84-95`); the server's replicated `Position` is applied to the world but `MovementSystem` explicitly skips the local player when rebuilding `MovementComponent` (`MovementSystem.cs:20`). A server rejection (blocked tile, dead player, map loading) is therefore never reflected in the local tile. The only server feedback that alters local presentation is the `AttackHit`/`Hurt`/`Vitals` path.
- **The client's intent is sent before its own collision check.** `MoveIntent` is sent at `MovementInputSystem.cs:56`; the blocked-tile and solid-entity checks run at `:71-82`. The server repeats the same checks (`Simulation/Systems/Movement/MovementSystem.cs:45-49`), so blocked moves are rejected server-side after being sent.
- **`RequestKeyframe()` has no network effect.** `ReplicationState.RequestKeyframe` only sets `LastAppliedServerTick = 0` (`ReplicationState.cs:21-24`); there is no client packet requesting a keyframe, and the only keyframe the host emits is in `CharacterService.Join`. After a rejected delta (baseline ahead), the client can only recover if a later delta's `BaselineTick` is ≤ 0 — i.e. a re-join.
- **`ComponentTypeRegistry.Type(byte)` throws for unknown tags.** It indexes `_tagToType[tag]`, yet `SnapshotApplier` guards its call sites with null checks (`:71-73`, `:95-96`) that can never be false. An unknown tag (or a `RemovedTags` entry for a component the client did not register) raises `KeyNotFoundException` inside the handler and aborts processing of the remainder of that packet.
- **Component add/remove asymmetry.** Keyframes never remove components; deltas do, via `RemovedTags`. A component that exists on the client but was never in a keyframe (e.g. `AttackHit` consumed by `AttackHitSystem`) is simply removed locally; the server's later `RemovedTags` for it is a no-op (`World.Remove` is a no-op when absent).
- **Two attack cooldown representations.** `AttackComponent` (client, seconds, `Systems/Combat/*`) and `AttackCooldown` (server, tick number, tag 11) are unrelated; the client never reads the replicated `AttackCooldown`. `AttackHitSystem` re-arms `AttackComponent` on a confirmed hit (`AttackHitSystem.cs:24`), and `AttackSystem` re-arms it optimistically (`AttackSystem.cs:40`), so the cooldown start time depends on which path last ran.
- **Two "movement" notions.** `Position` (authoritative tile, server-owned) and `MovementComponent` (client display tile + offset, locally owned). `MovementSystem` reconciles remote entities from `Position` each frame but not the local player. `ItemPickupSystem` mixes both (`Position.MapId` for the map id, `MovementComponent.TileX/Y` for the tile).
- **Duplicated weather logic.** `GetEffectiveWeather` (chunk override → map default) is copy-pasted verbatim in `WeatherSimulationSystem.cs:21-31`, `WeatherSpawnSystem.cs:34-44`, and `LightningSystem.cs:21-31`.
- **Weather movement is frame-rate dependent.** `WeatherSimulationSystem` adds `particle.Speed` pixels per `Update` call for rain/thunder and snow Y (`:61-66`, `:90`) without multiplying by `dt`, unlike every other system. At 144 fps particles fall ~7× faster than at 20 fps. Rain/thunder `Speed` is 8–12 px/frame; snow is 1–2 px/frame.
- **Weather spawn is 1 % per frame.** `WeatherSpawnSystem.cs:29` (`Random.Shared.Next(0,100) != 0`) caps production at one particle per frame, so filling 635 snow particles takes ≥635 frames and is frame-rate dependent.
- **Lightning is a singleton entity, not a map property.** `WeatherSpawner.Reset` creates one entity with only `LightningComponent`; `LightningSystem` and `WeatherParticleRenderer` both iterate all entities to find it. Because it has no `Position`, it survives `PruneStaleEntities`.
- **Chunk overrides partially consumed.** `WeatherOverride` is read by the three weather systems; `FogOverride` and `LightingOverride` are stored on `MapChunk` (`MapHandler.cs:95-101`) but no client system or renderer reads them. `Map.DefaultLighting` is likewise unread in the client.
- **`ChunkRevisionPacket` with a positive version is ignored.** `MapHandler.HandleChunkRevision` only acts when `Version < 0` (eviction); the host only sends `-1` in practice, so a stale positive version would leave the chunk unrefreshed.
- **Auto-tiles are never rendered.** `TilemapRenderer` skips every tile with `IsAutoTile == true` (`:57`) and no auto-tile renderer exists in this scope; those tiles are invisible regardless of texture.
- **Fog and lightning overlays are world-space.** `FogRenderer` and the lightning quad use `(0,0,800,608)` while the world `View` is active, so they are anchored to world origin rather than the screen; with a player away from the origin the effect is offset off-screen. Weather particle coordinates are also seeded in screen-like ranges but drawn in world space.
- **Input edge-trigger ordering.** The launcher dispatches SFML events (`LauncherApp.cs:63`) and only afterwards calls `Game.Update` → `InputManager.BeginFrame()` (`Game.cs:59`), which clears `_pressedThisFrame`/`_releasedThisFrame`. Systems reading `WasKeyReleased` (`ItemPickupSystem.cs:27`) therefore observe an already-cleared set; `GameInput`'s hotbar/chat keys work because they are handled synchronously inside the event dispatch.
- **No `MapsPacket` handler.** The client ignores the packet entirely (no branch in `Dispatch`), while the editor uses it.
- **`Game.Render` and `RenderPipeline.DrawUI` duplicate the UI blit.** Both clear, draw `UiContext.Target` as a `Sprite`, and invoke `PostDraw` (`Game.cs:72-85`, `RenderPipeline.cs:45-59`); the menu path uses `DefaultView` directly instead of `CameraManager.BeginUIDraw`.
- **Global mutable statics.** `PacketDispatcher` is static, so `GameSession.Dispose`'s `Unregister` removes handlers by packet *type*, potentially removing a handler installed by another instance; `Game`'s own three handlers are never unregistered.
- **`SnapshotApplier` spawn prerequisites are silent.** Missing catalog entries (`Npcs.Get`, `Items.Get`) or missing `Position`/appearance/components cause the spawn to return without registering a mapping, and the delta stream for that server id is then permanently discarded (no retry path).
- **Ground item stack size is hardcoded client-side.** `GroundItemSpawner` writes `Amount: 1` regardless of the replicated `GroundItem.Amount` (`Spawners/GroundItemSpawner.cs:19`); the replicated component then overwrites it via `ApplyComponents`.

## 12. Open Questions

1. **Is there any keyframe recovery path?** `ReplicationState.RequestKeyframe` sets the counter to 0, but no client packet requests a keyframe and the host only emits one at join (`Host/Services/CharacterService.cs:263`). A `RequestKeyframePacket` would need to exist in `IClientPacket`; none is present (`Protocol/Packets/Client/IClientPacket.cs:5-25`).
2. **Who consumes `AttackCooldown` (tag 11), `ShopState` (15), `XpShareComponent` (16), `MapLoadingTag` (19) on the client?** No reader was found in `src/CryBits.Client` outside `UI/**`; the UI lane would settle this.
3. **Is `IsAutoTile` rendered by any other code path?** `TilemapRenderer` skips auto-tiles (`:57`); no autotile builder exists in this scope — `src/CryBits.Editors` would answer whether auto-tiles are purely editor-side metadata.
4. **Is the cleared-key-set ordering in `LauncherApp.Run` intended?** `DispatchEvents` precedes `BeginFrame` (`LauncherApp.cs:63`, `Game.cs:59`). Whether `ItemPickupSystem` (Space) is reachable at all depends on there being another `BeginFrame` call site; none exists in the launcher.
5. **What is tag 17 reserved for?** `ComponentTypes.RegisterDefault` skips it (`Simulation/ComponentTypes.cs:10-28`); no `ComponentTypeRegistry.Register(_, 17)` exists anywhere.
6. **Does the server ever send `ChunkRevisionPacket` with `Version >= 0`?** The client only handles negative versions (`MapHandler.cs:75-77`); `DeltaReplicator` only sends `-1`, but an editor-driven chunk revision path may exist in `CryBits.Editors`.
7. **How is `Globals.Config` populated in the client?** The client never reads `settings.json` (only `OptionsRepository` reads `Data/Options.json`), so `Config.Port`/`GameName` are the compiled defaults (`Definitions/ServerConfig.cs:9-11`). Whether a build task writes a client-side settings file is not visible in this scope.
