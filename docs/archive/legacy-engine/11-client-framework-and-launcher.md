# Client Framework & Launcher

## 1. Purpose & Scope

`CryBits.Client.Framework` is the shared infrastructure assembly used by both client-side executables: the game client (`CryBits.Client` + `CryBits.Client.Launcher`) and the content editors (`CryBits.Editors`). It owns asset caches (SFML textures, fonts, sounds, music), the client-side audio mixer, the browser-independent data directories, the client tile-attribute model, the client network facade (`Connection`, static packet dispatcher, LiteNetLib client transport), persisted user options, three JSON repositories, and the Iguina-based UI primitives (`Picture`, `SlotGrid`, `LayoutBuilder`) that render the client's XML-driven interface.

`CryBits.Client.Launcher` is the only executable that hosts `CryBits.Client`. It creates the window, owns the frame loop, and chooses between the online path (UDP to `localhost:7001`) and the offline path (`--offline`), where it embeds the full server host in-process over an in-memory loopback transport.

This document does not cover `CryBits.Client`'s rendering pipeline, screens, spawners or systems except where they consume Framework types, and does not cover the server host internals beyond the composition performed by `EmbeddedHostRunner`.

## 2. Position in the Architecture

```
CryBits.Editors (exe) ──────┐
                            ├──► CryBits.Client.Framework ──► CryBits.Persistence ─► CryBits.Definitions
CryBits.Client (lib) ───────┤                              ├─► CryBits.Protocol ────► CryBits.Definitions
                            │                              ├─► CryBits.Transport
CryBits.Client.Launcher ────┘                              └─► CryBits.Definitions
        │
        ├──► CryBits.Client
        ├──► CryBits.Host ──► Simulation, Persistence, Transport, Protocol, Definitions
        └──► CryBits.Simulation, CryBits.Persistence
```

- `Client.Framework` is referenced by `Client` (`CryBits.Client.csproj:31`), `Client.Launcher` (`:33`) and `Editors` (`:49`). Nothing references `Client.Launcher`.
- Runtime processes in scope: the **client process** (launcher hosting `Game`), the **editor process** (Avalonia shell that also uses `Connection`/`AudioManager`/`Textures`), and the **embedded host** created inside the client process in offline mode.

## 3. Key Concepts & Vocabulary

| Term | Definition | Where defined |
|---|---|---|
| Framework | `CryBits.Client.Framework`, the assembly shared by client and editors; no game logic, no rendering pipeline. | `src/CryBits.Client.Framework/CryBits.Client.Framework.csproj:6` |
| Tileset | One numbered PNG in `Graphics/Tiles/` plus a per-tileset metadata grid (`Tile.Data[x,y]`). Tileset index 1..N maps to file `1.png`..`N.png`. | `Assets/Textures.cs:30-41` |
| Tile attribute cell | `Client.Framework.Entities.Tile.TileData` — one grid cell: a `byte Attribute` plus a per-direction `bool[] Block`. | `Entities/Tile/TileData.cs:6-11` |
| Slot grid | Iguina entity drawing a fixed `Columns × Rows` lattice of slots with hover/click/double-click events, used for inventory, hotbar, equipment, shop and both trade sides. | `UI/Entities/SlotGrid.cs:7-173` |
| Picture | Iguina entity with no intrinsic drawing; raises `OnRenderPicture` so a view can draw arbitrary SFML content at its bounds. | `UI/Entities/Picture.cs:6-14` |
| Layout JSON | `Data/UI/Layout.json` deserialized into `UILayout.Screens`, a tree of polymorphic `Element` DTOs, converted to live Iguina entities by `LayoutBuilder`. | `Persistence/Dtos/InterfaceDtos.cs:5-8`, `UI/LayoutBuilder.cs:32-42` |
| UI theme | `Data/UI/` directory. The code requires `SystemStyle.json` (passed to `new UISystem(...)`) and `Layout.json` (read by `LoadScreen`); the directory must exist or `UiContext` throws. | `Constants/Directories.cs:17`, `src/CryBits.Client/UI/UiContext.cs:44-46,54,63` |
| Registry | `Dictionary<string, Entity>` keyed by the `Element.Name` string from the layout JSON; views resolve controls by key via `UiContext.Get<T>`. | `UI/LayoutBuilder.cs:35,56`; `src/CryBits.Client/UI/UiContext.cs:24,29` |
| Client transport | `IClientTransport` implementation over LiteNetLib: `UdpClientTransport` (network) or `LoopbackClientTransport` (offline). | `Network/Transport/UdpClientTransport.cs:7` |
| Embedded host | The server-side `WorldHost` + services + `HostPipelineBuilder` created inside the launcher process, connected to the client over `LoopbackPair` channels. | `src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:37-138` |
| Options | Mutable, process-global client preferences persisted to `Data/Options.json`. | `Options.cs:3-18` |

## 4. Directory & File Map

### 4.1 `src/CryBits.Client.Framework` (19 C# files, 1,174 lines)

| File | Lines | Responsibility |
|---|---|---|
| `Assets/Fonts.cs` | 9 | Static `Font Default` loaded from `<BaseDir>/Graphics/Fonts/Georgia.ttf` at type initialization. |
| `Assets/Musics.cs` | 6 | One music filename constant (`Menu.ogg`). |
| `Assets/Sounds.cs` | 10 | Five sound filename constants (`Rain.wav`, `Thunder1..4.wav`). |
| `Assets/Textures.cs` | 45 | Six eagerly-loaded texture lists (characters, tiles, faces, panoramas, fogs, items), ten single textures (weather, blank, shadow, bars, equipments, blood, party bars, directions, transparent, grid), `LoadTextures` helper, `ToSize` extension. |
| `Audio/AudioManager.cs` | 75 | Loads every file in `Audio/Sounds` into SFML `Sound` objects, plays/stops SFX and one streamed `Music` at a time, honours `Options.Sounds`/`Options.Musics`. |
| `Constants/Directories.cs` | 72 | `BaseDir = AppContext.BaseDirectory`; 27 `FileInfo`/`DirectoryInfo` roots (25 public, 2 private) for assets and data; `Create()` creates all of them. |
| `Entities/Tile/Tile.cs` | 44 | Per-tileset metadata: `Width`, `Height`, `TileData[,] Data`; static `Tile[] List` cache; `Tile(Size textureSize)` derives grid dimensions from an SFML texture size. |
| `Entities/Tile/TileData.cs` | 11 | Per-cell metadata: `byte Attribute`, `bool[] Block` sized to `Direction.Count`. |
| `Network/Connection.cs` | 45 | Facade over `IClientTransport`: event wiring, `SendPacket<T>`, `TryConnect`, `Poll`, `Latency`. |
| `Network/PacketDispatcher.cs` | 94 | Static, type-keyed dispatch table for `IServerPacket`; reflection registration bound through compiled expression trees. |
| `Network/Transport/UdpClientTransport.cs` | 66 | LiteNetLib `NetManager` client: connect with 1 s busy-wait, receive/disconnect/latency events, send with `DeliveryMethod` mapped from `DeliveryChannel`. |
| `Options.cs` | 18 | `Options.Instance` singleton with 11 persisted booleans/strings. |
| `Persistence/Dtos/InterfaceDtos.cs` | 138 | `UILayout` + abstract `Element` + 15 polymorphic element DTOs with `$type` discriminator. |
| `Persistence/Repositories/InterfaceRepository.cs` | 32 | Load/save `UILayout` JSON (camelCase, indented, ignore null+default). |
| `Persistence/Repositories/OptionsRepository.cs` | 29 | `Read()`/`Write()` of `Options.Instance` to `Data/Options.json` using `JsonConfig.Options`. |
| `Persistence/Repositories/TileRepository.cs` | 50 | `ReadAll`/`Write`/`WriteAll` of per-tileset `Tile` JSON in `Data/Tiles/{n}.json`; auto-creates a default file from the texture size when missing. |
| `UI/Entities/Picture.cs` | 15 | Iguina `Entity` subclass with a single `OnRenderPicture` event and a visibility-guarded `Render()`. |
| `UI/Entities/SlotGrid.cs` | 174 | Iguina `Entity` subclass computing its own pixel size, hit-testing slots, emitting click/hover events, computing slot rectangles. |
| `UI/LayoutBuilder.cs` | 241 | Static factory table mapping each `Element` DTO to an Iguina entity type; applies anchor/offset/visibility/draggable and recurses into children. |

### 4.2 `src/CryBits.Client.Launcher` (3 C# files, 262 lines)

| File | Lines | Responsibility |
|---|---|---|
| `Program.cs` | 4 | Top-level statements: `new LauncherApp(args.Contains("--offline"))`, `Run()`, implicit `Dispose` via `using`. |
| `LauncherApp.cs` | 101 | Composition + window + frame loop: `Directories.Create`, `OptionsRepository.Read`, component-type registration, `SpriteBatch` window, online or offline connection, `Game`, per-frame `Poll`/`DispatchEvents`/`Update`/`Render`, FPS counter. |
| `Offline/EmbeddedHostRunner.cs` | 157 | Builds a complete server host by hand (no DI), starts its tick loop on the thread pool, wires transport ↔ sessions ↔ dispatcher, and exposes a client-side `Connection` over `LoopbackPair`. |

### 4.3 `Assets/` folders inside the output directory (not in the repo)

The asset roots are resolved from `AppContext.BaseDirectory` (`Constants/Directories.cs:9`); the files themselves live beside the executable and are not part of the repository:

| Root | Path under `AppContext.BaseDirectory` | Contents |
|---|---|---|
| `Sounds` | `Audio/Sounds/` | All `*.wav` files, loaded wholesale keyed by filename |
| `Musics` | `Audio/Musics/` | `*.ogg`, loaded per playback |
| `Fonts` | `Graphics/Fonts/` | `Georgia.ttf` |
| `TexCharacters` | `Graphics/Characters/` | `1.png`..`N.png` |
| `TexTiles` | `Graphics/Tiles/` | `1.png`..`N.png` |
| `TexFaces` | `Graphics/Faces/` | `1.png`..`N.png` |
| `TexPanoramas` | `Graphics/Panoramas/` | `1.png`..`N.png` |
| `TexFogs` | `Graphics/Fogs/` | `1.png`..`N.png`, loaded repeatable |
| `TexItems` | `Graphics/Items/` | `1.png`..`N.png` |
| `TexWeather`, `TexBlank`, `TexShadow`, `TexBars`, `TexEquipments`, `TexBlood`, `TexPartyBars`, `TexDirections`, `TexTransparent`, `TexGrid` | `Graphics/Misc/*.png`, `Graphics/Interface/Equipments.png` | Single textures |
| `UiTheme` | `Data/UI/` | Observed in the build output: `Game.xmmp`, `Menu.xmmp` (XML Iguina documents, read by no source file), `Georgia.ttf`, `Textures/` (button/panel PNGs incl. `TextBox.png`). `SystemStyle.json` and `Layout.json` are required by code but absent from this folder at time of writing: `SystemStyle.json` exists only under `Content/Data/UI/`, and `Layout.json` is written by the editor layout tool (`src/CryBits.Editors/Forms/UI/EditorUILayoutViewModel.cs:44,108`) |
| `Tiles` | `Data/Tiles/` | `{tilesetIndex}.json` tile-attribute metadata |
| `Options` | `Data/Options.json` | Persisted options |

## 5. Core Types

### 5.1 `CryBits.Client.Framework.Assets`

```csharp
public static class Fonts
{
    public static readonly Font Default;                 // Fonts.cs:8, SFML.Graphics.Font
}

public static class Musics
{
    public const string Menu = "Menu.ogg";               // Musics.cs:5
}

public static class Sounds
{
    public const string Rain = "Rain.wav";               // Sounds.cs:5
    public const string Thunder1 = "Thunder1.wav";       // :6
    public const string Thunder2 = "Thunder2.wav";       // :7
    public const string Thunder3 = "Thunder3.wav";       // :8
    public const string Thunder4 = "Thunder4.wav";       // :9
}

public static class Textures                                     // Textures.cs:7
{
    public static readonly List<Texture> Characters;     // :10
    public static readonly List<Texture> Tiles;          // :11
    public static readonly List<Texture> Faces;          // :12
    public static readonly List<Texture> Panoramas;      // :13
    public static readonly List<Texture> Fogs;           // :14  (Repeated = true)
    public static readonly List<Texture> Items;          // :15
    public static readonly Texture Weather, Blank, Shadow, Bars, Equipments,
                                   Blood, PartyBars, Directions, Transparent, Grid; // :16-25
    private const string Format = ".png";                // :28
    private static List<Texture> LoadTextures(string directory, bool repeatable = false); // :30
    public static Size ToSize(this Texture texture);      // :44  (System.Drawing.Size)
}
```

### 5.2 `CryBits.Client.Framework.Audio.AudioManager`

```csharp
public class AudioManager                                       // AudioManager.cs:6
{
    public readonly Dictionary<string, Sound> Sounds = [];       // :9  key = file name incl. extension
    public Music? CurrentMusicDevice { get; private set; }       // :12
    public string CurrentMusicName { get; private set; }         // :15

    public void LoadSounds();                                    // :17
    public void PlaySound(string soundName, bool loop = false);  // :26
    public bool IsPlaying(string soundName);                     // :37
    public void StopAllSounds();                                 // :43
    public void PlayMusic(string musicName, bool loop = false);  // :50
    public void StopMusic();                                     // :67
}
```

### 5.3 `CryBits.Client.Framework.Constants.Directories`

```csharp
public static class Directories                                 // Directories.cs:3
{
    public const string Format = ".json";                        // :6
    private static readonly string BaseDir = AppContext.BaseDirectory; // :9

    public static readonly FileInfo      EditorOptions;          // :12  Data/Editors/Options.json
    public static readonly DirectoryInfo Sounds, Musics, Fonts;  // :13-15
    public static readonly FileInfo      Options;                // :16  Data/Options.json
    public static readonly DirectoryInfo UiTheme;                // :17  Data/UI
    private static readonly FileInfo     ToolsData;              // :18  Data/Tools.json
    private static readonly DirectoryInfo MapsData;              // :20  Data/Maps
    public static readonly DirectoryInfo Tiles;                  // :21  Data/Tiles
    public static readonly FileInfo      TexEquipments;          // :22  Graphics/Interface/Equipments
    public static readonly DirectoryInfo TexCharacters, TexTiles, TexFaces,
                                         TexPanoramas, TexFogs;  // :23-27
    public static readonly FileInfo      TexWeather, TexBlank, TexDirections, TexShadow,
                                         TexBars, TexBarsPanel, TexGrid, TexBlood,
                                         TexPartyBars, TexTransparent;   // :28-39
    public static readonly DirectoryInfo TexLights, TexItems;    // :34-35
    public static void Create();                                  // :42
}
```

### 5.4 `CryBits.Client.Framework.Entities.Tile`

```csharp
[MemoryPackable]
public partial class Tile                                        // Tile.cs:9
{
    public static Tile[] List = [];                              // :12  process-wide tileset cache
    public byte Width { get; set; }                              // :15
    public byte Height { get; set; }                             // :18
    public TileData[,] Data { get; set; }                        // :21

    [MemoryPackConstructor] public Tile();                       // :23-29  zeroed, Data = new TileData[0,0]
    public Tile(Size textureSize);                               // :31-43
}

[MemoryPackable]
public partial class TileData                                    // TileData.cs:7
{
    public byte Attribute { get; set; }                          // :9
    public bool[] Block { get; set; } = new bool[(byte)Direction.Count]; // :10
}
```

`Tile(Size)` derives `Width = w/Grid - 1`, `Height = h/Grid - 1` (`Globals.Grid = 32`) and allocates `Data[Width+1, Height+1]`, each cell with a `Block` array of `Direction.Count` entries (`Tile.cs:33-42`).

### 5.5 `CryBits.Client.Framework.Network`

```csharp
public class Connection(IClientTransport transport)               // Connection.cs:15
{
    public int Latency { get; }                                   // :18
    public void Start(Action onDisconnected);                     // :20
    public void Disconnect();                                     // :27
    public void Poll();                                           // :29
    public bool IsConnected { get; }                              // :31
    public void SendPacket<T>(T packet,
        DeliveryChannel delivery = DeliveryChannel.ReliableOrdered) where T : IClientPacket; // :33
    public bool TryConnect();                                     // :39
}

public static class PacketDispatcher                              // PacketDispatcher.cs:12
{
    public static void Register(object handler);                  // :21
    public static void Unregister(object handler);                // :48
    public static void Dispatch(byte[] data);                     // :62
    private static Action<IServerPacket> BuildInstanceHandler(MethodInfo, object); // :77
}

public class UdpClientTransport : IClientTransport                // UdpClientTransport.cs:7
{
    public int Latency { get; private set; }                      // :14
    public bool IsConnected { get; }                              // :16
    public event Action? OnConnected;                             // :18
    public event Action? OnDisconnected;                          // :19
    public event Action<byte[]>? OnDataReceived;                  // :20
    public UdpClientTransport();                                  // :22
    public void Connect(string address, int port, string key);    // :45
    public void Disconnect();                                     // :54
    public void Poll();                                           // :60
    public void Send(byte[] data, DeliveryChannel delivery);      // :62
}
```

### 5.6 `CryBits.Client.Framework.Options`

```csharp
public sealed class Options                                       // Options.cs:3
{
    public static Options Instance { get; set; } = new();          // :5
    public bool   SaveUsername { get; set; } = true;               // :7
    public string Username     { get; set; } = string.Empty;       // :8
    public bool   Sounds       { get; set; } = true;               // :9
    public bool   Musics       { get; set; } = true;               // :10
    public bool   Chat         { get; set; } = true;               // :11
    public bool   ShowMetrics  { get; set; } = false;              // :12
    public bool   Party        { get; set; } = true;               // :13
    public bool   Trade        { get; set; } = true;               // :14
    public bool   PreMapGrid   { get; set; }                       // :15
    public bool   PreMapView   { get; set; }                       // :16
    public bool   PreMapAudio  { get; set; }                       // :17
}
```

### 5.7 `CryBits.Client.Framework.Persistence`

DTO hierarchy (`Persistence/Dtos/InterfaceDtos.cs`), all under `JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")` declared on `Element` (`:10-25`):

| Type | Kind | Extra members | Line |
|---|---|---|---|
| `UILayout` | sealed class | `List<PanelElement> Screens` | `:5-8` |
| `Element` | abstract class | `Name`, `X`, `Y`, `Width`, `Height`, `Visible`, `Anchor`, `DraggableMode`, `List<Element> Children` | `:26-37` |
| `PanelElement` | sealed | `Texture` | `:39-42` |
| `LabelElement` | sealed | `Text`, `MaxWidth` | `:44-48` |
| `TitleElement` | sealed | `Text` | `:50-53` |
| `ParagraphElement` | sealed | `Text`, `EnableStyleCommands` | `:55-59` |
| `ButtonElement` | sealed | `Texture`, `Checked`, `ToggleCheckOnClick`, `ExclusiveSelection`, `CanClickToUncheck` | `:61-68` |
| `CheckboxElement` | sealed | `Text`, `Checked`, `ExclusiveSelection` | `:70-75` |
| `RadioButtonElement` | sealed | `Text`, `Checked` | `:77-81` |
| `TextInputElement` | class | `PlaceholderText`, `MaxLength`, `Masked` | `:83-88` |
| `NumericInputElement` | sealed : TextInputElement | `DefaultValue`, `AcceptsDecimal`, `MinValue`, `MaxValue`, `ButtonsStepSize` | `:90-97` |
| `ProgressBarElement` | sealed | `MinValue`, `MaxValue`, `Value` | `:99-104` |
| `SliderElement` | sealed | `MinValue`, `MaxValue`, `Value`, `StepsCount`, `Orientation`, `MouseWheelStep`, `FlippedDirection` | `:106-115` |
| `PictureElement` | sealed | _(none)_ | `:117-119` |
| `SlotGridElement` | sealed | `Columns`, `Rows`, `SlotSize`, `Spacing` | `:121-127` |
| `ListBoxElement` | class | `Items`, `SelectedIndex`, `AllowDeselect` | `:129-134` |
| `DropDownElement` | sealed : ListBoxElement | _(none)_ | `:136-138` |

Repositories:

```csharp
public static class InterfaceRepository                            // InterfaceRepository.cs:8
{
    private static readonly JsonSerializerOptions JsonOptions;     // :10-16 (indented, camelCase,
                                                                   //        ignore null+default, case-insensitive)
    public static UILayout Load(string path);                      // :18  returns new UILayout if file missing
    public static void Save(string path, UILayout config);         // :25  creates parent directory
}

public static class OptionsRepository                              // OptionsRepository.cs:7
{
    public static void Read();                                     // :10  writes defaults if file missing
    public static void Write();                                    // :23
}

public static class TileRepository                                 // TileRepository.cs:9
{
    public static Tile[] ReadAll();                                // :11
    private static Tile Read(byte index);                          // :18  creates + persists default when absent
    public static void WriteAll();                                 // :34
    public static void Write(byte index);                          // :39
    private static void Write(byte index, Tile tile);              // :44
}
```

### 5.8 `CryBits.Client.Framework.UI`

```csharp
public class Picture(UISystem system) : Entity(system, null)       // Picture.cs:6
{
    public event Action? OnRenderPicture;                          // :8
    public void Render();                                          // :10  returns early when !IsCurrentlyVisible()
}

public class SlotGrid : Entity                                     // SlotGrid.cs:7
{
    public int Columns { get; set; }                               // :11  setter recalculates size
    public int Rows { get; set; }                                  // :21
    public int SlotSize { get; set; }                              // :31
    public int Spacing { get; set; }                               // :41
    public int TotalSlots => Columns * Rows;                       // :51
    public int? HoveredSlot { get; private set; }                  // :52
    public event Action<int>? OnSlotLeftDown, OnSlotLeftUp, OnSlotRightClick,
                              OnSlotDoubleClick, OnSlotHoverEnter; // :54-58
    public event Action? OnSlotHoverLeave;                         // :59

    public SlotGrid(UISystem system, int columns, int rows, int slotSize, int spacing); // :70
    public void ResetHover();                                      // :135
    public Rectangle GetSlotRect(int slotIndex);                   // :144
}

public static class LayoutBuilder                                  // LayoutBuilder.cs:9
{
    private const string DefaultSlotGridTexture = "Textures/TextBox.png";       // :11
    private static readonly Dictionary<Type, Func<UISystem, Element, Entity>> Builders; // :13-30
    public static (Panel panel, Dictionary<string, Entity> registry)
        BuildScreen(UISystem ui, PanelElement screenElement);      // :32
}
```

## 6. Execution Model / Control Flow

### 6.1 Type-initialization order for assets (first touch wins)

```
first reference to Textures / Fonts
  └─ static initializer runs, in declaration order (Textures.cs:10-25)
       ├─ Characters  = LoadTextures("<BaseDir>/Graphics/Characters")
       ├─ Tiles       = LoadTextures("<BaseDir>/Graphics/Tiles")
       ├─ Faces       = LoadTextures("<BaseDir>/Graphics/Faces")
       ├─ Panoramas   = LoadTextures("<BaseDir>/Graphics/Panoramas")
       ├─ Fogs        = LoadTextures("<BaseDir>/Graphics/Fogs", repeatable: true)
       ├─ Items       = LoadTextures("<BaseDir>/Graphics/Items")
       └─ 10 single textures: new Texture(path + ".png")
  LoadTextures (Textures.cs:30-41)
       ├─ list[0] = null!                        // index 0 is a sentinel; tilesets are 1-based
       └─ for i = 1,2,3… while File.Exists("<dir>/<i>.png")
             list.Add(new Texture(path) { Repeated = repeatable })
```

Consequences visible in source:

- Loading stops at the **first missing index**, so a gap in `1.png .. N.png` silently truncates the list.
- There is no `try`/`catch` anywhere in `Assets/` or in `Constants/Directories.cs`; a missing single texture (`Weather.png`, `Blank.png`, …) or font (`Georgia.ttf`) throws from the SFML constructor during the static initializer, which surfaces to callers as a type-initialization failure. `Directories.Create()` (`:42-71`) creates the *directories* but copies no files.
- Assets are loaded once per process and never reloaded or disposed; there is no cache eviction, no reload on theme change, and no `Dispose` path for `Textures`/`Fonts`.
- The font path is constructed in three independent places: `Fonts.Default` via `Directories.Fonts` (`Assets/Fonts.cs:8`), `UiContext` directly (`src/CryBits.Client/UI/UiContext.cs:50`) and the editor preview (`src/CryBits.Editors/Iguina/IguinaEditorPreview.cs:23`).

### 6.2 Audio lifecycle

```
LoadSounds()                     AudioManager.cs:17-24
  foreach file in Directories.Sounds.GetFiles()
      Sounds[file.Name] = new Sound(new SoundBuffer(file.FullName))
      // key includes extension, e.g. "Rain.wav"; one SoundBuffer per file, kept for process lifetime

PlaySound(name, loop)            :26-35
  if (!Options.Instance.Sounds) return
  if (!Sounds.TryGetValue(name, out sound)) return          // silent no-op on unknown name
  sound.Volume = 20; sound.IsLooping = loop; sound.Play()   // volume reset on every call

PlayMusic(name, loop)            :50-65
  if (!Options.Instance.Musics) return
  if (CurrentMusicDevice != null) return                    // one track at a time; no switching
  if (!File.Exists(path)) return
  CurrentMusicDevice = new Music(path) { Volume = 20, IsLooping = loop }
  CurrentMusicDevice.Play(); CurrentMusicName = name

StopMusic()                      :67-74
  CurrentMusicName = ""; CurrentMusicDevice?.Stop(); .Dispose(); CurrentMusicDevice = null
```

`StopAllSounds()` (`:43-48`) stops every cached `Sound` but does not dispose the buffers. There is no fade, no per-sound volume, and no mixer abstraction: all playback is SFML `Sound`/`Music` directly.

### 6.3 Network control flow

```
Construction
  UdpClientTransport()                       UdpClientTransport.cs:22-43
    listener.NetworkReceiveEvent      → OnDataReceived(reader.GetRemainingBytes()); reader.Recycle()
    listener.PeerDisconnectedEvent    → _peer = null; OnDisconnected()
    listener.NetworkLatencyUpdateEvent→ Latency = ms
    listener.PeerConnectedEvent       → OnConnected()

Connect(address, port, key)                  :45-52
  _netManager.Start()
  _peer = _netManager.Connect(address, port, key)
  busy-wait up to 1000 ms polling PollEvents() until IsConnected   // blocks the calling thread

Frame loop (caller-driven; there is no internal thread)
  Connection.Poll()  → transport.Poll() → _netManager.PollEvents()
      → NetworkReceiveEvent → Connection's OnDataReceived → PacketDispatcher.Dispatch(bytes)
          → PacketSerializer.Deserialize<IServerPacket>(bytes)
          → _handlers[packet.GetType()]?.Invoke(packet)
              → handler exceptions are caught and printed to Console (PacketDispatcher.cs:67-74)
              → unknown packet types are silently dropped (no else branch, :66)

Send
  Connection.SendPacket<T>() → transport.Send(PacketSerializer.Serialize<IClientPacket>(packet), delivery)
  UdpClientTransport.Send    → _peer?.Send(data, (DeliveryMethod)delivery)   // enum cast, :64

Teardown
  Disconnect() → _peer?.Disconnect(); _netManager.Stop()                     // :54-58
```

- **Polling cadence is owned by the host loop:** `LauncherApp.Run()` calls `_connection.Poll()` once per rendered frame (`LauncherApp.cs:62`); the editor loop calls `shell.Connection.Poll()` every 10 ms tick (`src/CryBits.Editors/Logic/Loop.cs:12,42`).
- **Reconnect:** none. `TryConnect()` (`Connection.cs:39-44`) returns `true` immediately if already connected, otherwise calls `transport.Connect("localhost", Config.Port, Config.GameName)` and returns `IsConnected` — which is false until a peer connects, so the very first call almost always returns `false` unless the 1 s busy-wait inside `UdpClientTransport.Connect` succeeds.
- **Disconnect handling:** the transport's `PeerDisconnectedEvent` clears `_peer` and raises `OnDisconnected`, which `Connection.Start(onDisconnected)` forwards to the caller. The launcher passes `() => _game.EndSession()` (`LauncherApp.cs:51`); the editors pass `() => Leave(shell)` (`src/CryBits.Editors/Program.cs:40`).
- **`OnConnected` is a no-op in `Connection.Start`:** the lambda body is empty (`Connection.cs:22`). Additionally, both hosts call `transport.Connect(...)` *before* constructing `Connection`/calling `Start` (`LauncherApp.cs:45-51`, `Editors/Program.cs:29-40`), so the connect event that fires during that call is not observed by anything.
- **Packet dispatch registration:** `Register(handler)` reflects over instance methods carrying `[PacketHandler]` and needs one parameter assignable to `IServerPacket`; other parameters are filled with `default` (`PacketDispatcher.cs:86-92`). A duplicate registration overwrites the previous handler and prints a warning to `Console` (`:37-39`). `Unregister` removes by packet type and scans the same attribute set (`:48-60`). Handlers are registered by `Game` (`Game.cs:49-51`) and re-registered per session by `GameSession` and removed again on teardown (`GameSession.cs:135-155`).

### 6.4 UI construction flow

```
UiContext ctor                       src/CryBits.Client/UI/UiContext.cs:42-56
  themePath = Directories.UiTheme                       (.cs:44)
  if !Directory.Exists(themePath) throw DirectoryNotFoundException   (:45-46)
  Target    = new RenderTexture(width, height)          (:48)
  renderer  = new SfmlRenderer(Target, themePath, new Font(BaseDir/Graphics/Fonts/Georgia.ttf))  (:50-51)
  input     = new SfmlInputProvider(window)
  UISystem  = new UISystem(themePath/SystemStyle.json, renderer, input)
              // only the directory is existence-checked; the style file itself is not

LoadScreen(name)                     :59-82
  config       = InterfaceRepository.Load(themePath/Layout.json)     (:63)
                  // missing file → InterfaceRepository returns an empty UILayout
  screenElement= config.Screens.FirstOrDefault(s => s.Name == name) (:64)
  if (screenElement == null) return;                                // silent no-op screen
  (panel, reg) = LayoutBuilder.BuildScreen(UISystem, screenElement) (:68)
  UISystem.Root.AddChild(panel); Registry ← reg

LayoutBuilder.BuildScreen            LayoutBuilder.cs:32-42
  panel = BuildPanel(ui, screenElement)
  foreach child in screenElement.Children → BuildElement(ui, child, panel, registry)
      ├─ factory lookup by DTO runtime type (Builders table, :13-30); unknown type → null (skipped)
      ├─ registry[el.Name] = entity
      ├─ Anchor (Enum.TryParse → Anchor.TopLeft fallback), Offset.SetPixels(X, Y), Visible
      ├─ DraggableMode (Enum.TryParse, ignored on failure)
      ├─ parent.AddChild(entity)
      └─ if entity is Panel → recurse into el.Children (non-Panel parents do not recurse)

Picture rendering                    CharacterView.cs:45-54, SelectCharacterView.cs:54-57, CreateCharacterView.cs:65-68
  view subscribes FacePicture.OnRenderPicture += RenderFace
  view subscribes uiContext.PostDraw        += FacePicture.Render
  Game.Render → _uiContext.Draw() → Sprite(uiTarget.Texture) → _uiContext.PostDraw?.Invoke()  (Game.cs:75-84)
                                                                 → Picture.Render → OnRenderPicture
```

`Picture.Render()` itself has no caller inside `CryBits.Client.Framework`; it is invoked only through `UiContext.PostDraw` subscriptions in the client views. `SlotGrid` instead attaches to Iguina's own `Events.OnLeftMousePressed` / `OnLeftMouseReleased` / `OnRightMousePressed` / `AfterUpdate` in its constructor (`SlotGrid.cs:80-83`) and hit-tests with `UISystem.CurrentInputState.MousePosition` against `LastBoundingRect`, using a 300 ms window for double-click detection (`:92-103`).

### 6.5 Launcher startup and frame loop

```
Program.cs:3-4
  using var launcher = new LauncherApp(args.Contains("--offline"));
  launcher.Run();

LauncherApp ctor                                    LauncherApp.cs:24-52
  1. Directories.Create()                           :27   (creates Data/, Graphics/*, Audio/*)
  2. OptionsRepository.Read()                       :28
  3. RegisterComponentTypes()                       :29   → ComponentTypes.RegisterDefault();
                                                            ComponentTypeRegistry.Register<NetworkId>(18)
  4. _window = new SpriteBatch()                    :32   (SFML RenderWindow owned by Client assembly)
  5. if (offline)  _hostRunner = new EmbeddedHostRunner(); Start(); _connection = _hostRunner.ClientConnection
     else          transport = new UdpClientTransport(); transport.Connect("localhost", Config.Port,
                                                                       Config.GameName);
                   _connection = new Connection(transport)
  6. _game = new Game(_window, _connection)         :50
  7. _connection.Start(onDisconnected: () => _game.EndSession())   :51

Run()                                              :54-86
  while (_window.RenderWindow.IsOpen)
    try
      _connection.Poll()
      _window.RenderWindow.DispatchEvents()
      deltaTime = _stopwatch.Elapsed.TotalSeconds; _stopwatch.Restart()
      _game.Update(deltaTime)
      _game.Render(_window.RenderWindow)
      fps accounting once per second
    catch (Exception ex) → Console.WriteLine("[Error] Main loop threw an exception: …")   // loop continues

Dispose()                                          :88-94
  _game.Dispose(); _hostRunner?.Stop(); _hostRunner?.Dispose(); _connection.Disconnect()
  // _window / SpriteBatch is not disposed here
```

Window events are wired as `WindowCloseRequested → RenderWindow.Close()` and `WindowFocusChanged → no-op` (`LauncherApp.cs:33-34`).

### 6.6 Offline mode: `EmbeddedHostRunner` composition

`Start()` (`EmbeddedHostRunner.cs:44-138`) builds a server host by hand, in this order:

| # | Step | Line | Differs from the real server? |
|---|---|---|---|
| 1 | `new LoopbackPair()` — two unbounded `Channel<byte[]>` pipes | `:46` | Yes: `UdpTransport` in `Server/Program.cs:92` |
| 2 | `new DefinitionCatalog()` | `:47` | Same (`Program.cs:68`) |
| 3 | `ContentRepository`, `MapRepository`, `DataLoader(SilentLogger)` + `LoadAll()` | `:51-54` | Same repositories, but the logger discards output; server injects the DI logger |
| 4 | SQLite `SqliteConnection` at `<BaseDir>/Data/crybits.db`, opened; `DataConnection` via `UseSQLite(..., SQLiteProvider.Microsoft)`; `SchemaBootstrap.EnsureCreated` | `:57-61` | Yes: server uses `<BaseDir>/data.db` (`Persistence/Directories.cs:10`) and executes `PRAGMA journal_mode=WAL` (`Server/Program.cs:76-78`); no WAL pragma here |
| 5 | `AccountRepository`, `CharacterRepository` | `:63-64` | Same |
| 6 | `RegisterComponentTypes()` (again) | `:67`, `:140-144` | Duplicate of `LauncherApp.RegisterComponentTypes`; `ComponentTypeRegistry.Register` overwrites dictionary entries (`ComponentTypeRegistry.cs:10-11`), so it is idempotent |
| 7 | `new World(catalog)`, `new SessionManager()` | `:68-69` | Same as DI singletons |
| 8 | `PackageSender`, `ContentSender`, `ChatSender` | `:70-73` | Same |
| 9 | `DeltaEncoder`, `InterestManager`, `EventFanout` | `:75-78` | Same |
| 10 | `HostPipelineBuilder.Build(new DeltaReplicator(...))` | `:81-82` | Same 16-system pipeline (`Host/HostPipelineBuilder.cs:19-36`) |
| 11 | `new WorldHost(...)` with `SilentLogger<TickDriver>` | `:84-85` | Server resolves `WorldHost` from DI with the ZLogger logger |
| 12 | `pair.Server.Start(0, Config.GameName, 1)` | `:86` | Yes: port `0` (no socket) and `maxPlayers: 1` vs `Config.Port`/`Config.MaxPlayers` |
| 13 | `new WorldInitializer(_host).Initialize()` | `:88` | Same step as `Server.cs:51` |
| 14 | `new Host.Network.PacketDispatcher(SilentLogger)` | `:91` | Internal type reached through `InternalsVisibleTo` |
| 15 | Register `AuthService`, `CharacterService`, `AckHandler`, `IntentIngress` (plus `PartyService`/`TradeService`/`AuthSender`/`AccountSender` construction) | `:95-116` | Yes: **`ContentService` is absent**. The server registers it (`Server/Program.cs:114,126`) |
| 16 | `ThreadPool.QueueUserWorkItem(_ => _host.StartTickLoop(ct))` | `:119-121` | Server calls `host.StartTickLoop` on the host's own path (`Server.cs:67-68`) |
| 17 | Transport event wiring: `OnConnected → Sessions.Add(new Session(id))`, `OnDisconnected → remove`, `OnDataReceived → dispatcher.Dispatch(session, data)` | `:124-134` | Equivalent to `Server.cs:89-111`, but session removal here does not call `CharacterService.Leave` |
| 18 | `ClientConnection = new Connection(pair.Client)` | `:137` | Client-side wrapper over the loopback transport; `LauncherApp` then calls `.Start(...)` on it (`LauncherApp.cs:51`) |

`Stop()` only cancels the tick-loop `CancellationTokenSource` (`:146-149`); `Dispose()` cancels and disposes it and drops the host reference (`:151-156`). `pair.Server.Stop()` / the loopback server transport is never stopped, unlike the real server which calls `transport.Stop()` (`Server.cs:85`). `SilentLogger<T>` (`:26-35`) returns `false` from `IsEnabled` and discards every log call.

### 6.7 Online mode path

`LauncherApp.cs:43-48`: constructs `UdpClientTransport`, calls `Connect("localhost", Config.Port, Config.GameName)` directly (which blocks up to 1 s inside `UdpClientTransport.Connect`), then wraps it in `Connection`. The rest of the launcher is identical in both modes: `Game(_window, _connection)` plus `_connection.Start(...)`. There is no retry, no fallback to offline, and no UI when the connect fails — `Connect` simply returns with `IsConnected == false` and the client proceeds into the login screen, whose `TryConnect()` performs another connect attempt (`src/CryBits.Client/UI/Menu/Views/LoginView.cs:60`).

## 7. Data Model

### 7.1 `Options` → `Data/Options.json`

Written by `OptionsRepository.Write()` through `JsonConfig.Options` (`src/CryBits.Persistence/Serialization/JsonConfig.cs:8-14`: indented, camelCase property names, case-insensitive reads, `PointConverter`). No `DefaultIgnoreCondition` is applied, so every property is always emitted.

Observed file at `Build/Client and Editors/net11.0/Data/Options.json`:

```jsonc
{
  "saveUsername": true,
  "username": "123",
  "sounds": false,
  "musics": false,
  "chat": false,
  "showMetrics": true,
  "party": true,
  "trade": false,
  "preMapGrid": true,
  "preMapView": true,
  "preMapAudio": false
}
```

All eleven properties are emitted, in declaration order, camelCase and indented, with no null/default elision (unlike the layout repository below).

`Read()` (`OptionsRepository.cs:10-20`) writes defaults on first run when the file is absent, then assigns `Options.Instance`. `Write()` (`:23-28`) creates the parent directory and truncates the file.

### 7.2 UI layout → `Data/UI/Layout.json`

`UILayout` → `Data/UI/Layout.json`, serialized by `InterfaceRepository` with a different options object (`InterfaceRepository.cs:10-16`): indented, camelCase, `DefaultIgnoreCondition = WhenWritingNull | WhenWritingDefault`, case-insensitive reads. Polymorphism is stored as a `$type` discriminator with 15 concrete tags (`InterfaceDtos.cs:10-25`). No `Layout.json` exists in the build output at time of writing; the editor layout tool writes it (`src/CryBits.Editors/Forms/UI/EditorUILayoutViewModel.cs:44,108`). Illustrative shape derived from the DTOs:

```jsonc
{
  "screens": [
    {
      "name": "Game",
      "$type": "Panel", "x": 0, "y": 0, "width": 800, "height": 608,
      "anchor": "TopLeft", "draggableMode": "NotDraggable", "visible": true,
      "children": [
        { "name": "InventoryGrid", "$type": "SlotGrid", "columns": 5, "rows": 6,
          "slotSize": 32, "spacing": 4, "x": 10, "y": 300 }
      ]
    }
  ]
}
```

`Anchor` and `DraggableMode` are stored as strings and parsed with `Enum.TryParse` (`LayoutBuilder.cs:46,61`); unparsable values fall back to `Anchor.TopLeft` and leave the entity's default drag mode.

### 7.3 Tile metadata → `Data/Tiles/{n}.json`

`Tile` is `[MemoryPackable]` but is persisted with `System.Text.Json` through `JsonConfig.Options` (`TileRepository.cs:31,47`). One file per tileset index; `Read(byte index)` synthesises and immediately writes a blank grid when the file is missing (`:22-29`). Shape:

```jsonc
{
  "width": 15, "height": 15,
  "data": [ [ { "attribute": 0, "block": [false, false, false, false] }, … ], … ]
}
```

`Tile.Data` is a jagged 2-D array (`TileData[,]`), serialized by STJ as arrays of arrays.

### 7.4 Client tile model vs server tile model

Both assemblies define a type named `TileData`, in different namespaces, with different shapes and different persistence:

| Aspect | Client `CryBits.Client.Framework.Entities.Tile.TileData` | Server `CryBits.Definitions.Maps.TileData` |
|---|---|---|
| Kind | `partial class` | `sealed partial record` |
| Definition | `Entities/Tile/TileData.cs:7-11` | `src/CryBits.Definitions/Maps/TileData.cs:6-13` |
| Fields | `byte Attribute`, `bool[] Block` | `byte Texture`, `int SourceX`, `int SourceY`, `bool IsAutoTile`, `TileAttributeUnion Attribute`, `Layer Layer = Layer.Ground` |
| Positional ctor | none (object initializer) | `TileData(Texture, SourceX, SourceY, IsAutoTile, Attribute, Layer)` |
| Derived members | none | `IsBlocked => Attribute is BlockedTile`, `IsVisible => Texture > 0` (`:15-17`) |
| Grid container | `Tile.Data[x, y]`, one grid per tileset | `MapChunk.Tiles[x, y]`, one grid per map chunk (`src/CryBits.Definitions/Maps/MapChunk.cs:5-15`) |
| Serialization | STJ via `JsonConfig.Options` | MemoryPack (wire, `[MemoryPackable]`) and STJ for map manifests |
| Purpose | tileset authoring metadata edited by the tile editor: which cell is blocked and per-direction passability | map content: which tileset texture/source rect is drawn where, with layer and auto-tile flags |

The two universes meet only through the editors: `TileRenderer` reads the client `Tile.List[textureNum].Data[...]` to decide block/attribute drawing (`src/CryBits.Editors/Graphics/Renderers/TileRenderer.cs:53-79`), while the map canvas edits `CryBits.Definitions.Maps.TileData` values transmitted to the server. Four editor files alias the server type to avoid the collision (`EditorMapsWindow.axaml.cs:13`, `Panes/MapCanvasPane.axaml.cs:6`, `Panes/ToolbarPane.axaml.cs:16`, `Panes/ChunksPane.axaml.cs:7`).

The client never reads the client-side `Tile` model: the client's map path deserializes the server type instead (`src/CryBits.Client/Network/Handlers/MapHandler.cs:85-97`, `MemoryPackSerializer.Deserialize<TileData[,]>`).

## 8. Contracts & Boundaries

### 8.1 SFML and Iguina types in the public API

| Member | Leaked foreign type | File:line |
|---|---|---|
| `Fonts.Default` | `SFML.Graphics.Font` | `Assets/Fonts.cs:8` |
| `Textures.Characters/Tiles/Faces/Panoramas/Fogs/Items` | `List<SFML.Graphics.Texture>` | `Assets/Textures.cs:10-15` |
| `Textures.Weather` … `Textures.Grid` | `SFML.Graphics.Texture` | `:16-25` |
| `Textures.ToSize(this Texture)` | `SFML.Graphics.Texture` → `System.Drawing.Size` | `:44` |
| `AudioManager.Sounds` | `Dictionary<string, SFML.Audio.Sound>` | `Audio/AudioManager.cs:9` |
| `AudioManager.CurrentMusicDevice` | `SFML.Audio.Music` | `:12` |
| `Tile(Size textureSize)` | `System.Drawing.Size` | `Entities/Tile/Tile.cs:31` |
| `Picture : Iguina.Entities.Entity` | Iguina types in inheritance chain | `UI/Entities/Picture.cs:6` |
| `SlotGrid : Iguina.Entities.Entity`, `GetSlotRect → Iguina.Defs.Rectangle` | Iguina types | `UI/Entities/SlotGrid.cs:7,144` |
| `LayoutBuilder.BuildScreen((UISystem, PanelElement) → (Panel, Dictionary<string,Entity>))` | Iguina types | `UI/LayoutBuilder.cs:32-33` |

LiteNetLib types stay private: `UdpClientTransport` exposes only `IClientTransport` members and `DeliveryChannel`, and its `NetManager`/`NetPeer`/`EventBasedNetListener` fields are private (`UdpClientTransport.cs:9-11`).

### 8.2 Interfaces implemented / consumed

| Interface | Implementer in scope | Consumer |
|---|---|---|
| `CryBits.Transport.Abstractions.IClientTransport` | `UdpClientTransport` (`Network/Transport/UdpClientTransport.cs:7`), `LoopbackClientTransport` (Transport project) | `Connection` (`Connection.cs:15`) |
| `Iguina.Entities.Entity` (base class) | `Picture`, `SlotGrid` | Iguina `UISystem` tree |
| `[PacketHandler]`-attributed methods | client handlers (`AuthHandler`, `AccountHandler`, `ContentHandler`, `MapHandler`, `ReplicationHandler`, `ChatHandler`, `PartyHandler`, `TradeHandler`, `ShopHandler`) and editor handlers (`AuthHandler`, `ContentHandler`) | `PacketDispatcher.Register` |

### 8.3 Type → consumer matrix (verified by grep over `src/`)

| Framework type | `CryBits.Client` | `CryBits.Editors` | `CryBits.Client.Launcher` | External |
|---|---|---|---|---|
| `Assets.Fonts` | ✓ `Rendering/SpriteBatch.cs:40` | ✓ `Graphics/Renderer.cs:65` | — | — |
| `Assets.Musics` | ✓ `UI/Menu/MenuScreen.cs:40`, `UI/Game/Views/OptionsView.cs:57` | — | — | — |
| `Assets.Sounds` | ✓ `Spawners/WeatherSpawner.cs:21`, `Systems/Map/LightningSystem.cs:17` | ✓ `Entities/MapInstance.cs:99-165` | — | — |
| `Assets.Textures` | ✓ spawners, renderers, `PortraitRenderer`, `FogSpawner` | ✓ `MapProperties`, `TileSheetPane`, `EditorTilesWindow`, `EditorClassesWindow`, `EditorNpcsWindow` | — | — |
| `Audio.AudioManager` | ✓ `Game.cs:24`, `GameSession`, menu/game views, `MapHandler` | ✓ `Program.cs:26`, `EditorShell`, `MapInstance` | — | — |
| `Constants.Directories` | ✓ `UI/UiContext.cs:44,63` | ✓ `Program.cs:22`, `EditorUIThemeViewModel:28`, `EditorUILayoutWindow:60`, `IguinaEditorPreview:22` | ✓ `LauncherApp.cs:27` | — |
| `Entities.Tile.Tile` | — | ✓ `TileEditorViewModel:51`, `EditorTilesWindow:84`, `TileRenderer:53-79` | — | — |
| `Entities.Tile.TileData` | — | only through `Tile.Data` | — | — |
| `Network.Connection` | ✓ `Game.cs:23,32`, `GameSession`, `MetricsView`, `MenuScreen`, views | ✓ `Program.cs:31`, `EditorShell`, `LoginViewModel` | ✓ `LauncherApp.cs:19,41,47` | — |
| `Network.PacketDispatcher` | ✓ `Game.cs:49-51`, `GameSession.cs:135-155` | ✓ `Program.cs:36-37` | — | — |
| `Network.Transport.UdpClientTransport` | — | ✓ `Program.cs:29` | ✓ `LauncherApp.cs:45` | — |
| `Options` | ✓ `Options.Instance` in `LoginView`, `OptionsView`×2, `GameScreen`, `WeatherSpawner` | ✓ `ToolbarPane.axaml.cs:313,321` (`PreMapView`) | — | — |
| `Persistence.Dtos` (`UILayout`, 16 element types) | ✓ (`UiContext` via `InterfaceRepository`) | ✓ 20 files: `EditorUILayoutViewModel`, `EditorUILayoutWindow.axaml.cs`, `EntityNode`, `ElementViewModelFactory`, 16 `*Properties.cs` view models | — | — |
| `Persistence.Repositories.InterfaceRepository` | ✓ `UiContext.cs:63` | ✓ `EditorUILayoutViewModel:47,108` | — | — |
| `Persistence.Repositories.OptionsRepository` | ✓ `UI/Menu/Views/OptionsView`, `UI/Game/Views/OptionsView` | ✓ `Program.cs:23` | ✓ `LauncherApp.cs:28` | — |
| `Persistence.Repositories.TileRepository` | — | ✓ `TileEditorViewModel:42` (`WriteAll`) | — | — |
| `UI.Entities.Picture` | ✓ `TooltipView:18`, `CharacterView:26`, `SelectCharacterView:19-20`, `CreateCharacterView:27-28` | — (uses the `PictureElement` DTO only) | — | — |
| `UI.Entities.SlotGrid` | ✓ `ShopView`, `HotbarView`, `TradeView`, `CharacterView`, `InventoryView` | ✓ `Forms/UI/ViewModels/SlotGridProperties.cs:11` (cast of the live entity) | — | — |
| `UI.LayoutBuilder` | ✓ `UiContext.cs:68` | ✓ `EditorUILayoutWindow.axaml.cs:80` | — | — |

### 8.4 Members with no consumer

| Member | Finding |
|---|---|
| `TileRepository.ReadAll()` (`TileRepository.cs:11`) | Public; no caller anywhere in `src/`. It is also the only code that would populate `Tile.List` — and it does not: it builds a local `Tile[]` and returns it. |
| `Tile.List` (`Tile.cs:12`) | Never assigned. Only indexed: written at `TileEditorViewModel.cs:51`, read at `EditorTilesWindow.axaml.cs:84` and `TileRenderer.cs:53-79`. Initialised as `[]`, so the array is empty until some external code fills it; no such code exists in the repository. |
| `Tile.Width` / `Tile.Height` (`Tile.cs:15-21`) | Written by both constructors; no reader in `src/` (all consumers use `Data.GetUpperBound(...)`). |
| `Options.PreMapGrid`, `Options.PreMapAudio` (`Options.cs:15,17`) | No reference anywhere in `src/`. Only `PreMapView` (`:16`) is read, by the editor toolbar. |
| `Directories.EditorOptions` (`:12`) | Only referenced by `Directories.Create()` (`:44`); no reader. |
| `Directories.MapsData` (`:20`) | Only referenced by `Create()` (`:50`); no reader (the editors use `ContentRepository`/`MapRepository` through `Content`/`Map` JSON instead). |
| `Directories.TexBarsPanel` (`:33`), `Directories.TexLights` (`:34`) | Only referenced by `Create()` (`:63`, `:65`); no `Textures` field loads them. |
| `Directories.ToolsData` (`:18`) | Private; only used by `Create()` (`:52`). |
| `SlotGrid.HoveredSlot` (`:52`) | Public getter, `private set`; no external reader (used internally by `OnAfterUpdate`/`ResetHover`). |
| `Entities.Tile.TileData` (`TileData.cs:7`) | Only used as the element type of `Tile.Data`; never constructed or read outside `CryBits.Client.Framework`. |

## 9. Configuration & Tunables

| Setting | Location | Value | Effect |
|---|---|---|---|
| Asset base directory | `Constants/Directories.cs:9` | `AppContext.BaseDirectory` | Every asset/data path is resolved against the executable's folder, not the CWD |
| Client data extension | `:6` | `.json` | Tile metadata (`Data/Tiles/{n}.json`) and editor options |
| Texture extension | `Assets/Textures.cs:28` | `.png` | Both `1.png..N.png` lists and single textures |
| Fogs repeatability | `:14` | `repeatable: true` | `Texture.Repeated = true` for fog textures only |
| Sound volume | `Audio/AudioManager.cs:32` | `20` (SFML 0-100) | Reset on every `PlaySound` call |
| Music volume | `:60` | `20` | Set once per `Music` instance |
| Sound pool | `:19-23` | all files in `Audio/Sounds` | Filename (incl. extension) is the lookup key; unknown keys are silently ignored |
| Connect timeout | `Network/Transport/UdpClientTransport.cs:50` | 1000 ms busy-wait | `Connect` blocks the calling thread at most 1 s |
| Double-click window | `UI/Entities/SlotGrid.cs:93` | 300 ms | Two left presses on the same grid within 300 ms raise `OnSlotDoubleClick` instead of a second `OnSlotLeftDown` |
| Slot grid texture | `UI/LayoutBuilder.cs:11` | `"Textures/TextBox.png"` | Default stretched fill for every slot grid |
| `SlotGridElement` defaults | `Persistence/Dtos/InterfaceDtos.cs:123-126` | `1×1`, `SlotSize 32`, `Spacing 4` | Layout defaults when the JSON omits them |
| `SliderElement` defaults | `:108-114` | `MaxValue 10`, `Horizontal`, `MouseWheelStep 1` | Layout defaults |
| `Element` defaults | `:28-36` | `Anchor "TopLeft"`, `DraggableMode "NotDraggable"`, `Visible true` | Layout defaults |
| Options JSON options | `src/CryBits.Persistence/Serialization/JsonConfig.cs:8-14` | indented, camelCase, case-insensitive | Applies to `Options` and tile JSON |
| Layout JSON options | `Persistence/Repositories/InterfaceRepository.cs:10-16` | indented, camelCase, ignore null+default, case-insensitive | Applies to `Layout.json` only |
| Server port / key used by client | `src/CryBits.Definitions/ServerConfig.cs:9,11` | `7001`, `"CryBits"` | Hard-coded connect target `localhost` in both hosts (`LauncherApp.cs:46`, `Editors/Program.cs:30`, `Connection.cs:42`) |
| Offline DB path | `Offline/EmbeddedHostRunner.cs:57` | `<BaseDir>/Data/crybits.db` | SQLite file used by the embedded host |
| Offline server capacity | `:86` | port `0`, `maxPlayers 1` | Loopback only; the server transport never binds a socket |

## 10. Extension Points

**Add a sound effect**
1. Drop the `.wav` into `<BaseDir>/Audio/Sounds/` (no code change needed for loading — `LoadSounds` enumerates the directory).
2. Add a `public const string Name = "File.wav";` to `Assets/Sounds.cs`.
3. Call `audioManager.PlaySound(Sounds.Name, loop)`.

**Add a music track**
1. Drop the `.ogg` into `<BaseDir>/Audio/Musics/`.
2. Add a constant to `Assets/Musics.cs`.
3. Call `PlayMusic(Musics.X, loop)` — note `PlayMusic` returns early while `CurrentMusicDevice != null`, so `StopMusic()` must be called first to switch.

**Add a new UI element type**
1. Add a DTO to `Persistence/Dtos/InterfaceDtos.cs` deriving from `Element`, and a `[JsonDerivedType(typeof(NewElement), "New")]` on `Element` (`:10-25`).
2. Add a builder to the `Builders` table in `UI/LayoutBuilder.cs:13-30` and a `BuildNew` method that returns the Iguina entity.
3. Add the `$type: "New"` node to `Data/UI/Layout.json`.
4. Editors: register the discriminator in `src/CryBits.Editors/Forms/UI/ViewModels/ElementViewModelFactory.cs:40`-style table and add a `*Properties.cs` view model.
5. Consume it in a view through `uiContext.Get<IguinaType>("ElementName")` (the key is `Element.Name`).

**Add a new client-side packet handler**
1. Add an instance method annotated `[PacketHandler]` taking one `IServerPacket` subtype (extra parameters are filled with `default`).
2. `PacketDispatcher.Register(this)` on construction and `Unregister(this)` on teardown, following `GameSession.cs:135-155`.
3. Exceptions inside the handler are swallowed and printed; there is no failure signalling.

**Add a tileset**
1. Drop `N.png` into `<BaseDir>/Graphics/Tiles/` in the contiguous 1..N sequence.
2. `Textures.Tiles` picks it up on next process start (`LoadTextures` stops at the first gap).
3. `TileRepository.Read(index)` creates `Data/Tiles/N.json` on demand.

**Switch the launcher's connection target**
- `Connection.TryConnect` hard-codes `"localhost"` (`Connection.cs:42`); the launcher and editors hard-code it again where they call `transport.Connect` (`LauncherApp.cs:46`, `Editors/Program.cs:30`). There is no config file or CLI flag for host/port.

## 11. Cross-Cutting Observations

- **Two packet dispatchers with different policies.** `CryBits.Client.Framework.Network.PacketDispatcher` is `static`, keyed by `IServerPacket`, **overwrites** a duplicate registration with a `Console.WriteLine` warning (`PacketDispatcher.cs:37-39`), prints handler exceptions to `Console` (`:71-74`), and silently ignores unknown packet types (`:66`). `CryBits.Host.Network.PacketDispatcher` is instance-scoped, keyed by `IClientPacket`, **throws** `InvalidOperationException` on duplicates (`src/CryBits.Host/Network/PacketDispatcher.cs:36-42`), logs unknown packets through ZLogger (`:51`), and passes a `Session`/`EntityId` to handlers. Both are built with the same `System.Linq.Expressions` construction pattern (`Client…:77-93`, `Host…:54-93`).
- **The client-side transport wrapper duplicates the server transport's LiteNetLib event wiring without a shared base.** `UdpClientTransport` builds an `EventBasedNetListener` + `NetManager`, maps receive/disconnect/latency/connect to `Action`/`Action<byte[]>` events and recycles readers (`UdpClientTransport.cs:22-43`); `UdpTransport` on the server builds the same listener type, maps the same LiteNetLib events, keeps a `Dictionary<Guid, NetPeer>` and additionally handles `ConnectionRequestEvent`/`AcceptIfKey` (`src/CryBits.Transport/Udp/UdpTransport.cs:20-55`). `Connection` itself has no server counterpart; the server-side equivalent surface is `ITransport` + `Host.Network.PacketDispatcher.Dispatch(session, data)` (`src/CryBits.Server/Server.cs:106-111`).
- **Two runtimes of the same `World` type with different system sets.** Both sides instantiate `CryBits.Simulation.Core.World`, but the server executes a fixed 16-stage `TickPipeline` (`src/CryBits.Host/HostPipelineBuilder.cs:19-36`) driven by `TickDriver` at 20 Hz (`src/CryBits.Host/Scheduling/TickDriver.cs:12`), while the client executes an ad-hoc `SystemScheduler` list of `IClientSystem` per frame with a `float dt` (`src/CryBits.Client/Systems/SystemScheduler.cs:5-19`, `Game.cs:61`). The same `World`/component types therefore have two different execution laws depending on the process.
- **Two `Directories` classes with the same base-directory convention.** `CryBits.Client.Framework.Constants.Directories` (`Constants/Directories.cs:3`) owns client assets under `AppContext.BaseDirectory`; `CryBits.Persistence.Directories` (`src/CryBits.Persistence/Directories.cs:3`) owns `Content/` and `data.db` under the same `AppContext.BaseDirectory`. Both expose `Create()`; the client one creates 27 paths, the server one creates two. Nothing keeps them in sync, and the client never creates `Content/`.
- **The client and the embedded host use the same `Connection` type over different transports.** `LauncherApp` wraps `UdpClientTransport` in online mode and `LoopbackClientTransport` in offline mode (`LauncherApp.cs:37-48`), so every network code path above `IClientTransport` is identical; only `LoopbackClientTransport.Latency` (hard-coded `0`) and the absence of a socket differ (`src/CryBits.Transport/Transports/LoopbackTransport.cs`).
- **`Connection.Start` subscribes to `OnConnected` with an empty lambda** (`Connection.cs:22`). Combined with the fact that `transport.Connect` is called before `Start` in both hosts (`LauncherApp.cs:45-51`, `Editors/Program.cs:29-40`), no code in the repository observes a successful initial connection.
- **`Tile.List` is never populated.** `TileRepository.ReadAll()` (`TileRepository.cs:11`) is the only method that builds a `Tile[]`, and it returns it without assigning `Tile.List`; no other assignment exists (`grep "Tile.List ="` → none). Consumers index the static array directly (`TileEditorViewModel.cs:51`, `EditorTilesWindow.axaml.cs:84`, `TileRenderer.cs:53-79`). `TileRepository.WriteAll()` iterates `Tile.List.Length` (`:36`), which is `0` for the never-assigned `[]`; the index assignment at `TileEditorViewModel.cs:51` therefore throws `IndexOutOfRangeException` unless some out-of-tree code populates the array first.
- **Two independent tile representations** (client `TileData` vs `Definitions.Maps.TileData`) — see §7.4; the editors must alias one of them in four files, and the client's map pipeline uses the definitions type while the editor's tile painter uses the client type.
- **`Client.Framework` depends on the DB project only for JSON options.** `JsonConfig` is the sole consumed member of `CryBits.Persistence` (`OptionsRepository.cs:2,19,27`, `TileRepository.cs:4,31,47`), yet the reference brings linq2db + SQLite into the client and editor outputs.
- **`Options` is shared across client and editors.** The editor writes `Options.Instance.PreMapView` (`src/CryBits.Editors/Forms/Maps/Panes/ToolbarPane.axaml.cs:313,321`) into the same `Data/Options.json` the client reads; `PreMapGrid`/`PreMapAudio` have no reader at all.
- **The offline host duplicates the server's composition by hand and has diverged.** It omits `ContentService` (present in `src/CryBits.Server/Program.cs:114,126`), uses a different DB path without WAL, uses a discarding logger, never stops the loopback server transport, does not call `CharacterService.Leave` on disconnect, and registers component types twice (idempotent only because `ComponentTypeRegistry.Register` overwrites dictionary entries).
- **Assets are unmanaged process-lifetime statics.** `Textures`, `Fonts`, `AudioManager.Sounds` and `Options.Instance` are mutable process globals; the editors and the client both read them, so an editor process and a game process never conflict but two `AudioManager` instances in one process (`Game` creates one at `Game.cs:24`, the editor creates another at `Program.cs:26`) would each hold their own `Sound` objects over the same files.
- **`UiContext` re-derives the font/theme paths instead of using `Fonts.Default`/`Directories`.** The font path is built literally in three places (`Fonts.cs:8`, `UiContext.cs:50`, `IguinaEditorPreview.cs:23`), and `UiContext` throws `DirectoryNotFoundException` when `Data/UI` is absent (`UiContext.cs:44-46`) — i.e. a launch without assets fails inside UI construction, after `Directories.Create()` has already created the directory but not its contents.
- **Two UI document formats coexist in `Data/UI/`, one of them unread.** `Game.xmmp` and `Menu.xmmp` are XML `<Project><Panel …>` documents; no source file references the `.xmmp` extension (grep over `src/` returns zero matches). The runtime path used by both client and editor is the JSON `Layout.json` → `Element` DTO tree → `LayoutBuilder` pipeline (`UiContext.cs:63-68`). The `.xmmp` files are present in the build output and are ignored by the running code.
- **Required UI files are absent from the shipped theme folder.** `UiContext` and `IguinaEditorPreview` pass `Data/UI/SystemStyle.json` to `new UISystem(...)` without checking that the file exists (`UiContext.cs:54`, `IguinaEditorPreview.cs:27`), and `Data/UI/` in the build output contains no `SystemStyle.json` and no `Layout.json`. A `SystemStyle.json` exists only at `Content/Data/UI/SystemStyle.json` (and a second copy at `Content/Content/Data/UI/SystemStyle.json`), which is a different root.
- **The launcher owns a `SpriteBatch` it never disposes.** `Dispose()` disposes the game, host runner and connection, but not `_window` (`LauncherApp.cs:88-94`).

## 12. Open Questions

- **Who populates `Tile.List`?** Nothing in `src/` assigns it; `TileRepository.ReadAll()` builds but discards its array. Whether an older editor startup path did this, or the array is populated by an out-of-tree tool, is not answerable from the repository.
- **Is `Directories.MapsData` / `Data/Maps` still used?** The folder is created (`Directories.cs:50`) and `Build/Client and Editors/net11.0/Data/Maps` exists, but no code reads it; map content flows through `MapRepository`/`ContentRepository` under `Content/`. `src/CryBits.Persistence/Repositories/MapRepository.cs` is the file that would clarify the intended split.
- **What is `Directories.TexBarsPanel` for?** Created but never loaded; `Textures.Bars` uses `Bars.png` (`Textures.cs:19`) while `Bars_Panel` appears only in `Create()`. No consumer exists in `src/`.
- **Does offline mode ever load content?** `EmbeddedHostRunner` registers `AuthService`, `CharacterService`, `AckHandler` and `IntentIngress` but not `ContentService`. Whether the offline client requests content definitions at all (and would receive no response) depends on `ContentSender`/`ContentService` behavior in `src/CryBits.Host/Services/ContentService.cs`, which is outside this scope.
- **Is the editor meant to run without a server?** `Editors/Program.cs:29-31` connects unconditionally before opening the login window; there is no offline editor mode, and no branch that keeps the editor usable when `Connect` fails.
- **Which copy of `SystemStyle.json` is authoritative?** The runtime theme path (`Data/UI`) has none; `Content/Data/UI/` has one. Whether deployment copies it, or `Data/UI` is meant to be a symlink/overlay, is not expressed in any csproj or source file.
- **Are `Game.xmmp` / `Menu.xmmp` legacy artifacts?** No code reads them, and no parser for the `<Project>` XML exists in `src/`. The Iguina package may consume them by convention, but nothing in this repository calls such an API.
- **What handles `AudioManager` disposal?** No `Dispose` exists on `AudioManager`; who owns the SFML `SoundBuffer`/`Music` lifetime at process shutdown is not expressed anywhere in the assembly.
