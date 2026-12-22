# Editors

## 1. Purpose & Scope

`CryBits.Editors` is an Avalonia 12 desktop application (`CryBits.Editors.csproj`, `OutputType=Exe`, startup object `CryBits.Editors.Program`) that hosts the game's content authoring tools: map/chunk/tile painting, class, item, NPC, shop and tileset metadata editing, plus a UI-layout (Iguina) editor and a raw UI-theme JSON editor. It is a single process that lives in the same binary as a headless game client: it owns a LiteNetLib UDP connection, the same `DefinitionCatalog` the server uses, the same SFML asset caches (`Textures`, `Fonts`), and the same Iguina `LayoutBuilder` that the real client uses to instantiate its interface.

This subsystem is **not** responsible for authority over content. All class/item/NPC/shop/map data is held server-side in `CryBits.Host.Services.ContentService` and persisted by the host's repositories; the editors mutate a local copy of the `DefinitionCatalog` and push whole dictionaries back over the wire. Tile metadata (`Tile.List`) and the UI theme/layout JSON files are **not** server-backed: the editors read and write them directly on the local disk.

Scope of this document: `src/CryBits.Editors/**` (65 `.cs`, 20 `.axaml`, 8,804 lines excluding `obj/`), with dependency facts drawn from `src/CryBits.Client.Framework/**` and `src/CryBits.Host/Services/ContentService.cs`.

## 2. Position in the Architecture

Runtime process: **editors only**. Nothing references `CryBits.Editors`; it is a leaf executable.

References (from `src/CryBits.Editors/CryBits.Editors.csproj`):

| Reference | Used for |
| --- | --- |
| `CryBits.Definitions` | `DefinitionCatalog`, `Map`, `MapChunk`, `ChunkCoord`, `TileData`, `TileAttributeUnion`, `Globals` |
| `CryBits.Protocol` | `ConnectPacket`, `Request*Packet`, `Write*Packet`, `MapPacket`, `MapsPacket`, `AlertPacket`, `[PacketHandler]` |
| `CryBits.Transport` | `DeliveryChannel`, `IClientTransport` |
| `CryBits.Client.Framework` | `Connection`, `PacketDispatcher`, `UdpClientTransport`, `Textures`, `Fonts`, `AudioManager`, `Options`, `OptionsRepository`, `InterfaceRepository`, `LayoutBuilder`, `Tile`, `TileRepository`, `Directories` |

NuGet packages: `Avalonia`, `Avalonia.Desktop`, `Avalonia.Fonts.Inter`, `CommunityToolkit.Mvvm`, `Dock.Avalonia`, `Dock.Model.Avalonia`, `Iguina`, `Iguina.Drivers.Sfml`, `LiteNetLib`, `MessageBox.Avalonia`, `Nox.Avalonia`, `Nox.Avalonia.DataGrid`, `Nox.Avalonia.Dock`, `Nox.Avalonia.PropertyGrid`, `PanAndZoom`, `SFML.Audio`, `SFML.Graphics`, `bodong.Avalonia.PropertyGrid`.

Two separate property-grid packages are referenced simultaneously: the **Nox** one supplies application styles only (`App.axaml:12-14` includes `dock:DockNoxTheme`, `dg:NoxDataGridTheme`, `pg:NoxPropertyGridTheme`), while the actual `PropertyGrid` control instances are the **bodong** `Avalonia.PropertyGrid.Controls.PropertyGrid` (`Forms/Maps/Panes/PropertiesPane.axaml:6`, `Forms/UI/EditorUILayoutWindow.axaml:101`). The property view-model base classes (`MiniReactiveObject`, `ReactiveObject`, `SelectableList<T>`, `[Trackable]`) come from `PropertyModels.*`, i.e. the bodong package.

Cross-project coupling worth noting: the editors construct `CryBits.Definitions.Globals.Config`-independent values but `Program.cs` reads `Config.Port`/`Config.GameName` from `CryBits.Definitions` (server settings type) to dial the server, and the editors call `CryBits.Client.Framework.Persistence.Repositories.OptionsRepository.Write()` directly from toolbar handlers (`Forms/Maps/Panes/ToolbarPane.axaml.cs:314`).

## 3. Key Concepts & Vocabulary

| Term | Definition | Where defined |
| --- | --- | --- |
| Chunk | A fixed 32×32 tile block; the unit of storage, versioning and network replication for a map | `src/CryBits.Definitions/Maps/MapChunk.cs:6`, size constant `src/CryBits.Editors/Forms/Maps/MapMath.cs:7` |
| `ChunkCoord` | Value-tuple key `(short X, short Y)` for the chunk dictionary | `src/CryBits.Definitions/Maps/ChunkCoord.cs:6` |
| Tile (map cell) | One `TileData` record: texture index, source cell inside the texture, autotile flag, attribute union, layer | `src/CryBits.Definitions/Maps/TileData.cs:6` |
| Tile (tileset metadata) | Per-tileset JSON describing which cells block and in which directions (`Block[4]`) | `src/CryBits.Client.Framework/Entities/Tile/Tile.cs:9` |
| Layer | `Ground` or `Fringe`; a property of each map cell and the paint target | `src/CryBits.Definitions/Maps/Layer.cs:3` |
| Attribute | Per-cell gameplay marker (`NoAttribute`, `BlockedTile`, `WarpTile`, `SpawnTile`, `ItemTile`) | `src/CryBits.Definitions/Maps/TileAttribute.cs:5-33` |
| AutoTile | A 2×3 multi-tile selection painted as one unit; `TileData.IsAutoTile` | `Forms/Maps/Panes/TileSheetPane.axaml.cs:112-118` |
| Zone | Numeric grouping used by map NPC spawns (`MapNpc.Zone`) and by `SpawnTile(byte Zone)` | `src/CryBits.Definitions/Maps/MapNpc.cs:6`, `TileAttribute.cs:27` |
| Chunk version | Monotonic `long` bumped on every cell write (`WithNextVersion`) | `src/CryBits.Definitions/Maps/MapChunk.cs:19` |
| Mode | Toolbar radio-group state: Normal, Attributes, Zones, NPCs | `Forms/Maps/Panes/ToolbarPane.axaml.cs:99-101`, `EditorMapsWindow.axaml.cs:155` |
| Tool | Normal-mode draw tool: Pencil, Rectangle, Area, Discover; Fill/Eraser are one-shot buttons | `ToolbarPane.axaml.cs:103-106`, `230-251` |
| Screen | A named top-level `PanelElement` in `Layout.json`; the runtime loads one at a time by name | `src/CryBits.Client.Framework/Persistence/Dtos/InterfaceDtos.cs:5`, `src/CryBits.Client/UI/UiContext.cs:59-70` |
| `Discriminator` | String key (`"Panel"`, `"Button"`, …) mapping JSON `$type`, C# DTO type, property VM type and the "Add" menu entry | `Forms/UI/ViewModels/ElementViewModelFactory.cs:27-47` |
| Blit | Copying an SFML `RenderTexture` frame into an Avalonia `WriteableBitmap` displayed by an `Image` | `src/CryBits.Editors/Utils/SfmlRenderBlit.cs:16-64` |
| Virtualization | `ShowVisualizationSafe` — enables fog/weather/panorama overlays in the map canvas | `Forms/Maps/EditorMapsWindow.axaml.cs:48-49` |
| Edition | "Edition" toggle, the logical inverse of Visualization, persisted into `Options.PreMapView` | `ToolbarPane.axaml.cs:309-323` |

## 4. Directory & File Map

### Root

| File | Lines | Responsibility |
| --- | --- | --- |
| `Program.cs` | 73 | Entry point; builds network, catalog, renderer, shell; starts the background loop thread; starts Avalonia with `ShutdownMode.OnExplicitShutdown` |
| `App.axaml` | 15 | Application-level Nox/Dock/DataGrid/PropertyGrid style resources, dark theme variant |
| `App.axaml.cs` | 23 | `ManualResetEventSlim` gate so the loop thread can wait for Avalonia initialisation |
| `CryBits.Editors.csproj` | — | Package/project references, `AvaloniaUseCompiledBindingsByDefault=true`, debug output to `../../Build/Client and Editors/` |
| `Assets/logo.webp` | — | Login window logo (`avares://CryBits.Editors/Assets/logo.webp`) |
| `Assets/icon.ico` | — | Present in the project, not referenced by any `.axaml` or code |

### Core / Logic / Graphics / Entities

| File | Lines | Responsibility |
| --- | --- | --- |
| `Core/EditorShell.cs` | 66 | Composition root: owns catalog, audio, connection, sender, renderer, tile/map renderers, `MapInstance`, `Loop`; volatile cross-thread state (`MapsWindow`, `LoginWindow`, `Fps`, `Working`) |
| `Logic/Loop.cs` | 82 | 10 ms `PeriodicTimer` tick loop: `Connection.Poll`, fog update, weather update, per-map music; runs on a dedicated thread |
| `Logic/Utils.cs` | 22 | `Block_Position(byte direction)` — 6×6 directional-block indicator offsets inside a 32 px cell |
| `Graphics/Renderer.cs` | 93 | SFML draw helpers: sprite blit with source/dest rects, rectangle outline from `Textures.Grid`, SFML `Text` at size 10, checkerboard transparent background |
| `Graphics/Renderers/MapRenderer.cs` | 288 | Renders the map canvas composite into `WinMap` and the tile-sheet view into `WinMapTile` |
| `Graphics/Renderers/TileRenderer.cs` | 86 | Renders the Tiles-editor preview into `WinTile`, including attribute/directional-block overlays |
| `Entities/MapInstance.cs` | 172 | Editor-side map effect instance: fog offsets, weather particles, rain/thunder audio, lightning decay |
| `Entities/MapWeatherParticleInstance.cs` | 69 | `struct` particle with `SetRain`/`MoveRain`/`SetSnow`/`MoveSnow` |
| `Utils/SfmlRenderBlit.cs` | 65 | SFML→Avalonia framebuffer copy (extension methods `Blit(this Image, …)`) |
| `Utils/MessageBox.cs` | 30 | Non-blocking wrapper over `MessageBox.Avalonia`, always posted to the UI thread |

### Forms/Login

| File | Lines | Responsibility |
| --- | --- | --- |
| `Forms/Login/LoginWindow.axaml` | 64 | Login form: logo, instructions, username/password, save-username checkbox, Connect button |
| `Forms/Login/LoginWindow.axaml.cs` | 44 | `Open`/`HideWindow` statics that marshal to the UI thread and reuse `shell.LoginWindow` |
| `Forms/Login/LoginViewModel.cs` | 49 | `[ObservableProperty]` fields + `ConnectCommand`: validation, transport connect, sends `ConnectPacket`, persists username |

### Forms/Maps (window, math, models)

| File | Lines | Responsibility |
| --- | --- | --- |
| `Forms/Maps/EditorMapsWindow.axaml` | 90 | Window chrome, toolbar row, Dock `RootDock`/`ProportionalDock`/`ToolDock`/`DocumentDock` model, status bar |
| `Forms/Maps/EditorMapsWindow.axaml.cs` | 400 | Map editor code-behind: pane construction, dock content injection, render tick, map selection, ~20 forwarding properties |
| `Forms/Maps/MapMath.cs` | 15 | `ChunkSize = 32`, `TileToChunk` (floor-division for negatives), `FloorDiv` |
| `Forms/Maps/Models/LayerVm.cs` | 14 | `ObservableObject` row for the layer grid: `Visible`, `Layer`, `Name`, `TypeName`, `Index` |
| `Forms/Maps/Models/MapProperties.cs` | 159 | `MiniReactiveObject` adapter exposing `Map` fields to the bodong `PropertyGrid` (`[Category]`, `[DefaultValue]`, `[Trackable]`) |

### Forms/Maps/Panes

| File | Lines | Responsibility |
| --- | --- | --- |
| `MapCanvasPane.axaml` / `.axaml.cs` | 22 / 260 | `ZoomBorder` + `Image`; pointer handlers, tile painting, selection maths, tile discovery; declares `CanvasDeps` |
| `ToolbarPane.axaml` / `.axaml.cs` | 96 / 329 | Every command: save/reload, modes, clipboard, tools, zoom, view toggles, editor launch buttons; declares `ToolbarDeps` |
| `TileSheetPane.axaml` / `.axaml.cs` | 50 / 129 | Tileset picker combo, autotile checkbox, two scrollbars, tile-rectangle selection |
| `LayersPane.axaml` / `.axaml.cs` | 101 / 156 | Layer `DataGrid` (visibility/index/name/type), add/edit/remove/reorder panel, hosts `ChunksPane` under a second tab |
| `ChunksPane.axaml` / `.axaml.cs` | 41 / 66 | Chunk list; add chunk left/up/down/right and delete-at-viewport buttons |
| `AttributesPane.axaml` / `.axaml.cs` | 78 / 126 | Block/Warp/Item/Directional-Block radio group, warp map+x+y, item+amount, clear-all |
| `ZonesPane.axaml` / `.axaml.cs` | 21 / 42 | Zone scrollbar (0..`MaxZones`) and "Clear" for `SpawnTile` attributes |
| `NpcPane.axaml` / `.axaml.cs` | 40 / 71 | NPC combo, zone spinner, add/remove/clear of `MapNpc` entries |
| `PropertiesPane.axaml` / `.axaml.cs` | 6 / 14 | Single bodong `PropertyGrid` (`NameWidth=110`) bound to `MapProperties` |
| `MapExplorerPane.axaml` / `.axaml.cs` | 24 / 91 | Filter box, New/Remove map buttons, map `ListBox`; raises `MapSelected` |

### Forms/Classes, Items, Npcs, Shops, Tiles

| File | Lines | Responsibility |
| --- | --- | --- |
| `Forms/Classes/EditorClassesWindow.axaml` / `.axaml.cs` | 465 / 201 | Class editor UI (list + general/attributes/textures/items/spawn); code-behind handles texture and item sub-lists |
| `Forms/Classes/ClassEditorViewModel.cs` | 168 | Binds class name/description/vitals/attributes/spawn; New/Remove/Save/Cancel commands |
| `Forms/Items/EditorItemsWindow.axaml` / `.axaml.cs` | 462 / 148 | Item editor UI; code-behind switches type panels, texture preview, requirement combos |
| `Forms/Items/ItemEditorViewModel.cs` | 209 | Item general/potion/equipment fields + New/Remove/Save/Cancel |
| `Forms/Npcs/EditorNpcsWindow.axaml` / `.axaml.cs` | 486 / 218 | NPC editor UI; code-behind manages drop list and ally list |
| `Forms/Npcs/NpcEditorViewModel.cs` | 187 | NPC general/attribute/behaviour fields + New/Remove/Save/Cancel |
| `Forms/Shops/EditorShopsWindow.axaml` / `.axaml.cs` | 222 / 173 | Shop editor UI; code-behind manages sold/bought item lists and currency |
| `Forms/Shops/ShopEditorViewModel.cs` | 55 | Shop name + New/Remove/Save/Cancel |
| `Forms/Tiles/EditorTilesWindow.axaml` / `.axaml.cs` | 142 / 110 | Tileset metadata editor: 298×443 canvas, scrollbars, attribute/dir-block radio, paint handler, 33 ms render timer |
| `Forms/Tiles/TileEditorViewModel.cs` | 72 | `TileIndex`, `ScrollX/Y`, `IsAttributeMode`, `MaxTileIndex`, Save/Clear/Cancel |

### Forms/UI

| File | Lines | Responsibility |
| --- | --- | --- |
| `EditorUILayoutWindow.axaml` / `.axaml.cs` | 121 / 162 | Screen picker, entity `TreeView`, 800×608 Iguina preview, property grid, Add flyout, 33 ms preview timer |
| `EditorUILayoutViewModel.cs` | 131 | Loads/saves `Layout.json`, screen list, add/remove/reorder element commands |
| `EditorUIThemeWindow.axaml` / `.axaml.cs` | 91 / 40 | Theme file list, raw JSON text editor, 400×300 preview |
| `EditorUIThemeViewModel.cs` | 80 | Enumerates `Data/UI` and `Data/UI/Styles` JSON, load/select/revert/save |
| `EntityNode.cs` | 16 | Tree node: `Header`, `Entity` (Iguina), `ConfigElement` (DTO), `Children` |
| `ViewModels/ElementViewModelFactory.cs` | 66 | Three dictionaries mapping DTO type ↔ discriminator, plus VM construction and default-element creation |
| `ViewModels/UIElementProperties.cs` | 143 | Abstract base property VM: name, X/Y/W/H, anchor (14-entry map), visible; pushes every edit into both DTO and live `Entity` |
| `ViewModels/PanelProperties.cs` | 34 | Panel texture + stretched fill override |
| `ViewModels/ButtonProperties.cs` | 78 | Texture and 4 checkable flags |
| `ViewModels/CheckboxProperties.cs` | 52 | Text, checked, exclusive selection |
| `ViewModels/RadioButtonProperties.cs` | 38 | Text, checked |
| `ViewModels/LabelProperties.cs` | 39 | Text, max width |
| `ViewModels/TitleProperties.cs` | 25 | Text |
| `ViewModels/ParagraphProperties.cs` | 39 | Text, style commands |
| `ViewModels/TextInputProperties.cs` | 55 | Placeholder, max length, masked |
| `ViewModels/NumericInputProperties.cs` | 80 | Default, decimals, min/max, step |
| `ViewModels/ProgressBarProperties.cs` | 58 | Min/max/value |
| `ViewModels/SliderProperties.cs` | 113 | Min/max/value, steps, orientation, wheel step, flipped |
| `ViewModels/PictureProperties.cs` | 9 | Identity/layout only |
| `ViewModels/SlotGridProperties.cs` | 78 | Columns/rows/slot size/spacing with computed W/H suppression |
| `ViewModels/ListBoxProperties.cs` | 40 | Selected index, allow deselect |
| `ViewModels/DropDownProperties.cs` | 40 | Selected index, allow deselect |

The UI folder contains **15 concrete property view-models** plus 1 abstract base and 1 factory (17 files), matching the 15 `$type` discriminators in `InterfaceDtos.cs:10-25`.

### Network / Iguina

| File | Lines | Responsibility |
| --- | --- | --- |
| `Network/PackageSender.cs` | 36 | All editor→server calls: `Connect` (`IsClientAccess = true`), 5 content requests, 5 content writes |
| `Network/Handlers/AuthHandler.cs` | 24 | `AlertPacket` → message box; `ConnectPacket` (server ack) → hide login, open map editor |
| `Network/Handlers/ContentHandler.cs` | 47 | Replaces catalog dictionaries/maps from `ClassesPacket`, `ItemsPacket`, `MapsPacket`, `MapPacket`, `NpcsPacket`, `ShopsPacket` |
| `Iguina/IguinaEditorPreview.cs` | 55 | Builds an offscreen `UISystem` from `Data/UI/SystemStyle.json` + `Graphics/Fonts/Georgia.ttf`, loads one entity, draws into a `RenderTexture` |
| `Iguina/StubInputProvider.cs` | 14 | `IInputProvider` that reports no input (preview is non-interactive) |

## 5. Core Types

### 5.1 Composition and rendering types

**`CryBits.Editors.Core.EditorShell`** (class, `internal sealed`, `Core/EditorShell.cs:18`)

```csharp
public EditorShell(DefinitionCatalog catalog, AudioManager audio, Connection connection,
    PackageSender sender, Renderer renderer)   // :20
public DefinitionCatalog Catalog { get; }      // :35
public AudioManager Audio { get; }             // :36
public Connection Connection { get; }          // :37
public PackageSender Sender { get; }           // :38
public Renderer Renderer { get; }              // :39  (only read by ctor-injected renderers)
public TileRenderer TileRenderer { get; }      // :40
public MapRenderer MapRenderer { get; }        // :41
public MapInstance MapInstance { get; }        // :42
public Loop Loop { get; }                      // :43
public volatile EditorMapsWindow? MapsWindow;  // :46
public volatile LoginWindow? LoginWindow;      // :49
public volatile short Fps;                     // :52
public volatile bool Working = true;           // :55
public void Close();                           // :57  disconnect + ≤1000 ms wait
```

The constructor wires lambdas `() => MapsWindow` into `MapInstance` and `MapRenderer` (`:29-31`), so both renderers resolve the active window lazily through the shell rather than holding a reference.

**`CryBits.Editors.Logic.Loop`** (class, `internal`, `Logic/Loop.cs:5`)

`public async Task Run()` (`:10`) owns a `PeriodicTimer(TimeSpan.FromMilliseconds(10))` (`:12`), counts ticks into `shell.Fps` once per second (`:21-30`), swallows and logs per-tick exceptions (`:32-35`), and calls `shell.Close()` on exit (`:37`). `Tick()` (`:40`) performs exactly four things: `Connection.Poll()`, `MapInstance.UpdateFog()`, `MapInstance.UpdateWeather()`, `MapsMusic()`. `MapsMusic()` (`:48`) stops music when there is no selected map, when the window is closed, when `ShowAudioSafe` is false, when `ShowVisualizationSafe` is false, or when `SelectedMap.Music` is empty; otherwise it calls `Audio.PlayMusic` when the current device is null or the name differs (`:78-80`). There is no rendering in this loop.

**`CryBits.Editors.Graphics.Renderer`** (class, `internal`, `Graphics/Renderer.cs:10`) — stateless SFML helper. `Draw(IRenderTarget, Texture, Rectangle source, Rectangle destiny, Color?)` (`:12`) creates a throw-away `Sprite` per call (allocation per draw, `:15`), sets `TextureRect`, `Position`, `Scale = destiny/source`, and `Color`. `DrawRectangle` (`:49`) draws four 1-px edges by sampling `Textures.Grid`. `DrawText` (`:62`) creates a throw-away SFML `Text` with `Fonts.Default`, `CharacterSize = 10`, outline 1 px at alpha 70, and supports `TextAlign.Left/Center/Right`. `DrawTransparentBackground` (`:86`) tiles `Textures.Transparent` across the whole target.

**`MapRenderer`** (`Graphics/Renderers/MapRenderer.cs:13`, `internal`, primary constructor `(Renderer, MapInstance, Func<EditorMapsWindow?>)`) holds two `RenderTexture?` fields: `WinMap` (`:17`) and `WinMapTile` (`:18`). It reads every piece of state from the live window (`Window` property, `:15`), never from its own copies.

**`TileRenderer`** (`Graphics/Renderers/TileRenderer.cs:12`) holds one `RenderTexture? WinTile` (`:17`) and exposes `Tile(int textureNum, int scrollX, int scrollY, bool modeAttributes)` (`:22`).

**`MapInstance`** (`Entities/MapInstance.cs:8`) is the editor's effect simulator: `FogX`/`FogY` (`:16-17`), `Weather` array (`:19`), `Lightning` (`:20`), plus four `long` timer stamps (`:11-14`). `UpdateFog` (`:27`) advances the fog offset per axis on independent timers `50 - |speed|` ms apart (`:60`, `:86`), wrapping at texture size. `UpdateWeather` (`:89`) loops rain sounds via `AudioManager.PlaySound(Sounds.Rain, true)` (`:107`), spawns particles while the first invisible slot is found (`:131-148`), moves visible particles, respawns when a particle passes 16000 px (`:158-159`), and rolls thunder at 1/1000 per tick with `Lightning = 190` for the first three thunder samples (`:162-170`). `UpdateWeatherType()` (`:22`) only resets the particle array to empty.

**`MapWeatherParticleInstance`** (`Entities/MapWeatherParticleInstance.cs:5`) is a public `struct` with `Visible/X/Y` public and `Speed/Start/Back` private; rain speed 8–12 px/tick, snow 1–2 px/tick with ±`Globals.SnowMovement` horizontal drift.

**`MapMath`** (`Forms/Maps/MapMath.cs:5`) — `ChunkSize = 32` (`:7`), `TileToChunk(int,int)` (`:9`) using sign-corrected integer division, `FloorDiv` (`:14`).

**`SfmlRenderBlit`** (`Utils/SfmlRenderBlit.cs:14`) — see §6.3.

### 5.2 Editor window inventory

| Window | Entry point | Primary VM | Data source | Persistence target |
| --- | --- | --- | --- | --- |
| `LoginWindow` | `LoginWindow.Open(shell)` (`Program.cs:45`, `:70`; reused on disconnect) | `LoginViewModel` | `Options.Instance`, `Connection` | `Data/Options.json` (username only) |
| `EditorMapsWindow` | `AuthHandler.Connect` (`Network/Handlers/AuthHandler.cs:22`), or `Open(shell)` | `MapProperties` (properties pane only) | `shell.Catalog.Maps` (network) | `WriteMapsPacket` → server |
| `EditorClassesWindow` | Toolbar secondary command (`ToolbarPane.axaml.cs:89`) | `ClassEditorViewModel` | `shell.Catalog.Classes` (network) | `WriteClassesPacket` |
| `EditorItemsWindow` | Toolbar (`:91`) | `ItemEditorViewModel` | `shell.Catalog.Items` | `WriteItemsPacket` |
| `EditorNpcsWindow` | Toolbar (`:92`) | `NpcEditorViewModel` | `shell.Catalog.Npcs` | `WriteNpcsPacket` |
| `EditorShopsWindow` | Toolbar (`:93`) | `ShopEditorViewModel` | `shell.Catalog.Shops` | `WriteShopsPacket` |
| `EditorTilesWindow` | Toolbar (`:94`) | `TileEditorViewModel` | `Tile.List` (in-memory) + `Textures.Tiles` | `Data/Tiles/{n}.json` via `TileRepository.WriteAll()` |
| `EditorUILayoutWindow` | Toolbar (`:90`) | `EditorUILayoutViewModel` + per-element `UIElementProperties` | `Data/UI/Layout.json` | same file (`InterfaceRepository.Save`) |
| `EditorUIThemeWindow` | "Edit Theme" command inside the layout editor (`Forms/UI/EditorUILayoutWindow.axaml.cs:37`) | `EditorUIThemeViewModel` | `Data/UI/*.json`, `Data/UI/Styles/*.json` | same files (`File.WriteAllText`) |

### 5.3 Login

`LoginWindow` is constructed lazily and cached: `shell.LoginWindow ??= new LoginWindow(shell.Sender, shell.Connection)` (`Forms/Login/LoginWindow.axaml.cs:15`). A `Closed` handler clears the cache and sets `shell.Working = false` (`:16-21`) which terminates the loop thread. `HideWindow` (`:30`) only hides, so the instance survives a successful login and is reused after a disconnect.

`LoginViewModel` (`Forms/Login/LoginViewModel.cs:10`) seeds `Username` from `Options.Instance.Username` (`:13`) and `SaveUsername` from `Username != string.Empty` (`:19`). `Connect()` (`:22`) validates both fields, calls `connection.TryConnect()` and shows "The server is currently unavailable." on failure (`:30-34`), sends `ConnectPacket` through `PackageSender.Connect` (`:36`), then writes/clears `Options.Instance.Username` and persists (`:38-47`). Because `Program.cs:29-30` already dials `localhost:Config.Port` before Avalonia starts, `TryConnect` returns `true` immediately whenever that initial dial succeeded (`CryBits.Client.Framework/Network/Connection.cs:39-44`); the button then only sends the credentials.

### 5.4 Maps window (deep dive)

#### 5.4.1 Window structure and Dock injection

`EditorMapsWindow.axaml` is a three-row grid: toolbar, `dock:DockControl`, status bar (`:20-89`). The dock model is declared inline (`:35-77`):

```
RootDock "Root"
└─ ProportionalDock "MainLayout" (Horizontal)
   ├─ ToolDock "LeftDock" (Proportion 0.21)     → Tool      "LeftPanel"
   ├─ ProportionalDockSplitter "LeftRightSplitter"
   ├─ DocumentDock "MapDock"                    → Document  "MapCanvas"
   ├─ ProportionalDockSplitter "CenterRightSplitter"
   └─ ProportionalDock "RightPanel" (Vertical, 0.21)
      ├─ ToolDock "ExplorerDock"                → Tool      "MapExplorer"
      ├─ ProportionalDockSplitter "RightSplitter"
      └─ ToolDock "PropertiesDock"              → Tool      "Properties"
```

The eight panes are constructed in code (`EditorMapsWindow.axaml.cs:118-125`) because they carry constructor-time event wiring, and are then attached to the dock model by id after the layout exists: `AssignContentToDockModels()` (`:179-204`) walks `RootDock.VisibleDockables` recursively and `AssignContent` (`:206-217`) switches on `dockable.Id` for the four ids. `LeftPanel` receives `_leftPanelRoot`, a `Grid` that stacks `_normalView` (tile sheet over layers, 3*/Auto/2* rows with a `GridSplitter`, `:128-138`) and three overlay panes toggled by `SetMode` (`:140-147`, `:155-177`).

`SetMode(string)` is the left-panel switch: `"Normal"`/`"Tile placement"` → tile+layers view, `"Attributes"` → `AttributesPane`, `"NPCs"` → `NpcPane`, `"Zones"` → `ZonesPane`; all four are hidden first (`:157-160`).

#### 5.4.2 Editing model

- **Storage**: `Map.Chunks` is `Dictionary<ChunkCoord, MapChunk>` (`src/CryBits.Definitions/Maps/Map.cs:19`), marked `[JsonIgnore]` for the host's JSON path but MemoryPack-serialised for the wire.
- **Cells**: `TileData(byte Texture, int SourceX, int SourceY, bool IsAutoTile, TileAttributeUnion Attribute, Layer Layer = Ground)` — a `record`, so every paint creates a copy (`tile with { … }`).
- **Paint layer**: `EditorMapsWindow._paintLayer` (`:96`), updated from `layersPane.PaintLayerChanged` (`:268`); `LayersPane.PaintLayer` (`LayersPane.axaml.cs:30`) is set by the layer grid selection (`:74-79`).
- **Layer list is UI-only**: `LayersPane.InitLayers()` (`:39-48`) discards and recreates exactly two entries (`Ground`, `Fringe`) on every map selection. Add/Edit/Remove/Up/Down mutate only the `ObservableCollection<LayerVm>` (`:103-155`); nothing writes layers back into `Map` or into `TileData`.
- **Selection**: `MapCanvasPane._defMapSelection` (start 1×1, `:60`) is the "area" rectangle; `SelectionRec` normalises negative width/height into positive extents (`:243-248`). `MapSelection` (`:252-259`) returns: 1×1 at the cursor when autotile is on; `TilesSelection.Size` at the cursor in Pencil+Normal mode; otherwise the normalised area rectangle.
- **Chunk creation**: `PaintTile` creates a missing chunk on demand, filling all 1024 cells with `new TileData(0, 0, 0, false, new NoAttribute())` and `Version = 1` (`:162-171`), then writes the cell and bumps the chunk: `chunk = chunk.WithNextVersion(); map.Chunks[coord] = chunk;` (`:173-175`).
- **Attribute writes** go through `AttributesPane.SetAttributeAt/ClearAttributeAt` (`:57`, `:69`) which operate on the **first cell of the selection only** (`mapSelection.X`, `mapSelection.Y`).
- **NPC placement**: `NpcPane.AddNpcAt(x, y)` appends a `MapNpc { NpcId, Zone, Spawn = true, X, Y }` (`NpcPane.axaml.cs:41-55`).

#### 5.4.3 Coordinate math

| Quantity | Formula | Where |
| --- | --- | --- |
| Chunk of a world tile | `TileToChunk(x,y)` = `(short)(x≥0 ? x/32 : (x-31)/32)` | `MapMath.cs:9-12` |
| Local cell in chunk | `((v % 32) + 32) % 32` | `MapCanvasPane.axaml.cs:159-160`, `AttributesPane.axaml.cs:61-62`, `ToolbarPane.axaml.cs:271-272` |
| Viewport origin (tiles) | `ViewportTileX = (int)(-ZoomBorder.OffsetX / (Grid * ZoomBorder.ZoomX))` | `MapCanvasPane.axaml.cs:48-49` |
| Pointer → world tile | `(int)(px / 32) + ViewportTileX` | `:145-150` |
| World tile → screen px | `(worldX - scrollX) * 32` | `MapRenderer.cs:98-99` |
| Tile-sheet cell (px) | `((int)(pt.X + scrollX) / 32, (int)(pt.Y + scrollY) / 32)` | `TileSheetPane.axaml.cs:78-79` |
| Tile source rect (px) | `ts.X*32, ts.Y*32, ts.Width*32, ts.Height*32` | `MapCanvasPane.axaml.cs:39-46` |
| Status bar chunk/local | `m.X / 32`, `((m.X % 32) + 32) % 32` | `EditorMapsWindow.axaml.cs:384-387` |

`ZoomBorder` is `Avalonia.Controls.PanAndZoom.ZoomBorder` with `EnablePan`, `EnableZoom`, `ZoomSpeed=1.2` (`MapCanvasPane.axaml:7-15`); the map `Image` has `Stretch="None"` and is left/top aligned, so the bitmap is displayed 1:1 device pixels before the zoom matrix.

#### 5.4.4 Tool state machine

There is no dedicated state-machine type; state is the union of `ToggleButton.IsChecked` flags read through properties, plus `_paintLayer`, `_defMapSelection`, `_mapPressed`, and `_showAudio`/`_showVisualization`.

Modes (exclusive, enforced in `ToolbarPane.ModesExclusive`, `:148-160`): `butMNormal` (default checked), `butMAttributes`, `butMZones`, `butMNPCs`.

Tools (exclusive among themselves, each handler re-checks itself to stay on, `:164-226`): `butPencil` (default checked), `butRectangle`, `butArea`, `butDiscover`. `butFill` and `butEraser` are plain `CommandBarButton`s that act immediately (`:230-251`).

Transition matrix implemented in `MapCanvasPane.OnPointerPressed` (`:74-104`), `OnPointerMoved` (`:121-143`), `OnPointerReleased` (`:106-119`):

| Mode | Button | Effect |
| --- | --- | --- |
| Normal | Left + Pencil | `PaintTile(cursor, MakeSetTile())` |
| Normal | Left + Discover | `TileDiscover()` — copies texture index, autotile flag and source cell from the cell under the cursor into the tile sheet (`:212-225`) |
| Normal | Right + Pencil | `PaintTile(cursor, empty TileData)` (erase, including attribute) |
| Normal | Left + Area | Sets `_defMapSelection` to a 1×1 rect at the cursor on press (`:89-90`); drag is suppressed from painting (`:133`) |
| Normal | Left + Rectangle | On move `MapRectangle` grows `_defMapSelection` (`:197-210`); on release every cell of the selection is painted (`:114-117`) |
| Attributes | Left | `SetAttributeAt(MapSelection)` on press and on every move (`:92-95`, `:141-142`) |
| Attributes | Right | `ClearAttributeAt(MapSelection)` on press only (`:96-99`) |
| NPCs | Left | `AddNpcAt(cursor.X, cursor.Y)` (`:100-103`) |
| Zones | — | No canvas interaction is wired; the Zones pane only exposes a scrollbar and a Clear button |

Toolbar one-shot commands: `Fill` paints every cell of `GetMapSelection()` (`:230-239`), `Eraser` paints empty cells over the selection (`:241-251`), `Copy` snapshots the selection into `TileData[w,h]` stored in `EditorMapsWindow._clipboardData` (`:255-280`), `Cut` = copy then erase (`:282-293`), `Paste` writes the clipboard at the selection origin (`:295-305`). Zoom `Reset`/`Fit` call `ZoomBorder.ResetMatrix()`/`AutoFit()` (`:82-83`).

**Undo/redo: not present.** No `Undo`, `Redo`, `CommandStack` or history type exists anywhere in `src/CryBits.Editors` (repository-wide grep returns no matches), and `MapChunk.Version` is the only change-tracking field.

#### 5.4.5 Rendering pipeline for the canvas

`OnLoaded` (`:219-297`) creates `MapRenderer.WinMap` at `MapCanvasWidth × MapCanvasHeight` and `WinMapTile` at tile-viewport size (`:287-289`), publishes itself as `shell.MapsWindow` (`:291`), starts the 33 ms `DispatcherTimer` (`:149-150`, `:292`), refreshes the map list (`:293`) and latches the initial audio/visualization flags (`:295-296`).

Every tick (`OnRenderTick`, `:311-348`):

1. If the `ZoomBorder` bounds differ from `WinMap.Size`, dispose and recreate `WinMap` at the new size (`:313-323`).
2. `MapRenderer.EditorMapsMap()` then `mapCanvasPane.ImgMap.Blit(WinMap)` (`:325-329`).
3. In Normal mode, resize `WinMapTile` to the tile viewport, `EditorMapsTile()`, `Blit` into `ImgTile` (`:331-345`).
4. `UpdateStatusBar()` writes `FPS` and the chunk/tile/world position labels (`:347`, `:380-389`).

`MapRenderer.EditorMapsMap` composites in this fixed order (`:45-52`): clear to black → panorama → tiles → weather → fog → grid/selection/preview → NPCs → `Display()`.

- **Panorama** (`:55-68`): drawn at `-MapScroll * 32` when `ShowVisualizationSafe` and `Panorama > 0`.
- **Tiles** (`:70-128`): iterates chunks from `scroll/32 - 1` to `(scroll + viewW)/32 + 1`, then all 1024 cells; skips cells with `Texture <= 0` and cells whose layer is hidden; source rect = `(SourceX*32, SourceY*32, 32, 32)`. Missing chunks are drawn as a 2×2 checker of 16×16-tile blocks in dark grey (`:109-123`) — i.e. a 512×512 px "no chunk" tile.
- **Attributes overlay** (`:130-189`): per-cell tint + letter — Blocked `R`+`B`, Warp `B`+`T`, Item `G`+`I`, Spawn `orange`+`Z`.
- **Fog** (`:191-209`): tiles `Textures.Fogs[fog.Texture]` from −1 to `view/32 + 2` in both axes, offset by `MapInstance.FogX/FogY`, alpha from `DefaultFog.Alpha`.
- **Weather** (`:211-224`): 32×32 sprite, source X 0 for rain/thunder and 32 for snow, alpha 150.
- **Grids + selection** (`:226-271`): a 32×32 outline per visible cell at alpha 70 when `ShowGrid`; when not autotiling and in Normal mode, a ghost preview of the selected tile follows Pencil (single) or fills the Rectangle selection; finally the selection rectangle outline.
- **NPCs** (`:273-287`): only in NPC mode — 32×32 green square at each `MapNpc` with `Spawn == true`, labelled with the 1-based list index.

`EditorMapsTile` (`:20-36`) clears to black, draws the checkerboard, blits `Textures.Tiles[TileSheetIndex + 1]` with a source offset equal to the scroll, outlines the selected source rect in brown `(165,42,42,250)` and the hovered cell in royal blue `(65,105,225,250)`.

#### 5.4.6 Property pane binding

`SelectMap` (`:352-370`) sets `SelectedMap`, propagates it to `LayersPane`, `ZonesPane`, `AttributesPane`, `NpcPane`, rebuilds layers, refreshes the warp combo, unsubscribes the previous `MapProperties.PropertyChanged`, constructs `new MapProperties(map, shell.MapInstance)`, and assigns it to `propertiesPane.PrgMapProperties.DataContext`. Only `Name` changes trigger a side effect: `explorerPane.RefreshList(SelectedMap?.Id)` (`:372-376`).

`MapProperties` maps 14 grid rows: `Name`, `Moral`, `Music` (General); `FogTexture`, `FogAlpha`, `FogSpeedX`, `FogSpeedY` (Fog, each writing `DefaultFog` via `with`); `WeatherTypeProp` (also calls `MapInstance.UpdateWeatherType`); `HueRed/Green/Blue` (packed into `Map.ColorArgb`); `Lighting`; `Panorama` (clamped to `Textures.Panoramas.Count - 1`). `WeatherIntensity` is `[Browsable(false)]` and a no-op getter/setter (`MapProperties.cs:92-97`).

### 5.5 Classes editor

Entry `EditorClassesWindow.Open(Window owner, DefinitionCatalog catalog, PackageSender sender)` (`:20`): refuses when `catalog.Maps.Count == 0` ("It must always have at least one map registered before editing classes."), then hides the owner, shows the editor, and re-shows the owner on `Closed` (`:28-31`).

Constructor (`:39-49`) fills `cmbItems` from `catalog.Items.Values` and `cmbSpawn_Map` from `catalog.Maps.Values`, then `RefreshClassList()` (`:51-63`) filters `catalog.Classes.Values` by `Name.StartsWith(filter, OrdinalIgnoreCase)` and hides `pnlContent` when nothing is selected.

Selection (`:65-82`) creates a `ClassEditorViewModel`, sets it as `DataContext`, wires `RequestClose → Close()` and `RequestRefreshList → RefreshClassList`, clamps `numTexture.Maximum` to `Textures.Characters.Count - 1`, syncs the spawn map combo, then refreshes the male/female texture lists and the initial-item list.

Code-behind owns two nested editors that are not in the VM: textures (`butMTexture_Click`/`butFTexture_Click` open an overlay panel, `:108-124`; `butTexture_Ok_Click` appends the index to `TextureMale`/`TextureFemale`, `:157-169`; delete removes by list index) and initial items (`butItem_Ok_Click` appends `new ItemSlot(item.Id, amount)`, `:181-187`). `numTexture_ValueChanged` writes the **static** `CurrentTextureIndex` (`:34`, `:142`) and blits the 4×4 character sheet preview (`:146-155`).

Validation is limited to: empty name filter tolerated; `Remove` refuses when `catalog.Classes.Count == 1` (`ClassEditorViewModel.cs:150`); spawn map selection writes `SpawnMapId` only when a `Map` is selected (`:196-200`). Nothing else is validated (no bounds checks on vitals/attributes beyond the XAML `Minimum`/`Maximum` of 0..9999).

Save semantics: `SaveCommand` sends the **entire** `catalog.Classes` dictionary (`ClassEditorViewModel.cs:155-160`) then closes; `CancelCommand` re-requests classes from the server and closes (`:162-167`), discarding local edits by overwriting the local dictionary when the response arrives.

### 5.6 Items editor

`EditorItemsWindow.Open` (`:18-24`) has no precondition. Constructor (`:30-49`) sets `numTexture.Maximum = Textures.Items.Count - 1`, populates rarity and bind combos from their enum counts, adds `"None"` plus every class to `cmbReq_Class`, then `RefreshItemList()` (`:51-64`).

Selection (`:71-98`) builds `ItemEditorViewModel`, subscribes `RequestClose`, `RequestRefreshList`, `RequestSelectItem`, mirrors `Type`, `ReqClassId`, `EquipType`, `Texture` into the XAML controls, and calls `UpdateTypePanels`/`UpdateWeaponDamageVisibility`.

`cmbType_SelectionChanged` (`:100-105`) writes `Type` directly on the model (bypassing the VM) and toggles `pnlPotion`/`pnlEquipment` (`:107-111`). `cmbReq_Class_SelectionChanged` writes `ReqClassId` (null for index 0, `:119-124`). `cmbEquipment_Type_SelectionChanged` writes `EquipType` and shows the weapon-damage row only for `Equipment.Weapon` (`:126-136`). Texture preview blits a single frame (`:138-147`).

Validation: none beyond `numTexture` clamping in the preview (out-of-range clears the image). `Remove` has no "keep at least one" guard (`ItemEditorViewModel.cs:189-194`), unlike classes.

Save: `WriteItems(catalog.Items)` then close (`:196-201`); `Cancel` → `RequestItems()` + close (`:203-208`).

### 5.7 NPCs editor

`EditorNpcsWindow.Open` (`:20-26`) has no precondition. Constructor (`:32-45`) fills `cmbMovement` from `Enum.GetValues<MovementStyle>()`, `cmbDrop_Item` from items, `cmbShop` from shops.

Selection (`:62-92`) builds `NpcEditorViewModel`, syncs behaviour/movement/attack-NPC/zone-independent fields, shows the shop row only for `Behaviour.ShopKeeper` (selecting the first shop when the NPC has none), and refreshes drop and ally lists.

Code-behind owns two nested editors: drops (`butDrop_Ok_Click` appends `new NpcDrop(itemId, amount, chance)`, `:159-166`; delete by item reference, `:168-173`) and allies (`butAllie_Ok_Click` appends `AllyIds` when absent, `:203-210`; delete by `Npc` instance from the bound list, `:212-217`). `chkAttackNpc_IsCheckedChanged` (**not** the usual `IsCheckedChanged` naming) writes `AttackNpc` and clears `AllyIds` when unchecked (`:181-191`). `cmbBehavior_SelectionChanged` refuses `ShopKeeper` when `catalog.Shops.Count == 0`, reverting the combo (`:111-129`).

Save: `WriteNpcs(catalog.Npcs)` + close (`NpcEditorViewModel.cs:174-179`); Cancel re-requests (`:181-186`).

### 5.8 Shops editor

`Open` (`:18-30`) refuses when `catalog.Items.Count == 0` ("It must have at least one item registered to open the store editor.").

`List_Update(Guid?)` (`:54-77`) filters shops by `Name.StartsWith(filter)` (case-sensitive ordinal), restores selection by id, and clears `DataContext` when the result is empty. `RefreshSelectedDetails` (`:79-91`) creates the VM, wires `RequestClose`/`RequestRefreshList`, selects the currency item and refreshes both item lists. `RefreshShopItems` (`:93-108`) rebinds `Sold`/`Bought` to `.ToList()` copies and restores the previous list indices clamped into range.

`OpenAddItemPanel(bool toSold)` (`:146-154`) resets item/amount/price; `butConfirm_Click` (`:156-172`) appends `new ShopItem(itemId, amount, price)` where amount/price are `(short)` casts of the numeric values.

Save: `WriteShops(catalog.Shops)` + close (`ShopEditorViewModel.cs:42-47`); Cancel → `RequestShops()` (`:49-54`).

### 5.9 Tiles editor

`EditorTilesWindow` (`:18`) is opened with the shared `TileRenderer`. Constants `CanvasW = 298`, `CanvasH = 443` (`:28-29`) match the XAML `Image` size (`EditorTilesWindow.axaml:43-49`). Construction (`:35-52`) builds `TileEditorViewModel`, sets `DataContext`, allocates `TileRenderer.WinTile` at 298×443 (`:47`), and starts a 33 ms timer (`:49-51`). `OnClosed` stops the timer and disposes `WinTile` (`:54-60`).

`OnRenderTick` (`:62-69`) calls `TileRenderer.Tile(viewModel.TileIndex, ScrollX, ScrollY, IsAttributeMode)` and blits.

Painting (`imgCanvas_PointerPressed`, `:71-109`) converts the click to `(position, tileDif)`: left click in attribute mode sets `Tile.List[tile].Data[x,y].Attribute = (byte)TileAttribute.Block`, right sets `0`; in directional-block mode it toggles `Block[i]` for every direction whose 8×8 indicator box (`Block_Position`, `Logic/Utils.cs:11-21`) contains the click, but only when the cell is not fully blocked (`:99-108`).

`TileEditorViewModel` (`Forms/Tiles/TileEditorViewModel.cs:10`) holds `TileIndex` (default 1), `ScrollX/Y`, `IsAttributeMode` (default true). `OnTileIndexChanged` resets scroll and recomputes bounds from `Textures.Tiles[TileIndex]` against the 298×443 canvas (`:31-37`, `:57-71`). `SaveCommand` calls `TileRepository.WriteAll()` then closes (`:39-44`); `ClearCommand` replaces `Tile.List[TileIndex]` with a fresh metadata grid sized from the texture (`:46-52`); `CancelCommand` just closes (`:54-55`).

Two factual gaps in this window: the XAML scrollbars `scrlTileX`/`scrlTileY` have no `Value` binding and no handlers (`EditorTilesWindow.axaml:52-74`), so `ScrollX/ScrollY` remain 0; and `Tile.List` is never populated anywhere in the solution (see §11.3).

### 5.10 UI layout editor (deep dive)

#### 5.10.1 Types and hierarchy

The element hierarchy exists twice — once as JSON DTOs and once as live Iguina entities:

| Discriminator | DTO (`InterfaceDtos.cs`) | Live entity (`LayoutBuilder`) | Property VM |
| --- | --- | --- | --- |
| `Panel` | `PanelElement : Element` (`:39`) | `Iguina.Entities.Panel` | `PanelProperties` |
| `Label` | `LabelElement` (`:44`) | `Label` | `LabelProperties` |
| `Title` | `TitleElement` (`:50`) | `Title` | `TitleProperties` |
| `Paragraph` | `ParagraphElement` (`:55`) | `Paragraph` | `ParagraphProperties` |
| `Button` | `ButtonElement` (`:61`) | `Button` | `ButtonProperties` |
| `Checkbox` | `CheckboxElement` (`:70`) | `Checkbox` | `CheckboxProperties` |
| `RadioButton` | `RadioButtonElement` (`:77`) | `RadioButton` | `RadioButtonProperties` |
| `TextInput` | `TextInputElement` (`:83`) | `TextInput` | `TextInputProperties` |
| `NumericInput` | `NumericInputElement : TextInputElement` (`:90`) | `NumericInput` | `NumericInputProperties` |
| `ProgressBar` | `ProgressBarElement` (`:99`) | `ProgressBar` | `ProgressBarProperties` |
| `Slider` | `SliderElement` (`:106`) | `Slider` | `SliderProperties` |
| `Picture` | `PictureElement` (`:117`) | `CryBits.Client.Framework.UI.Entities.Picture` | `PictureProperties` |
| `SlotGrid` | `SlotGridElement` (`:121`) | `CryBits.Client.Framework.UI.Entities.SlotGrid` | `SlotGridProperties` |
| `ListBox` | `ListBoxElement` (`:129`) | `ListBox` | `ListBoxProperties` |
| `DropDown` | `DropDownElement : ListBoxElement` (`:136`) | `DropDown` | `DropDownProperties` |

`Element` (`:26-37`) carries `Name`, `X`, `Y`, `Width`, `Height`, `Visible`, `Anchor` (string, default `"TopLeft"`), `DraggableMode` (string, default `"NotDraggable"`), `Children`. The DTO base is annotated `[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]` with 15 `[JsonDerivedType]` entries (`:10-25`).

`UILayout` is just `List<PanelElement> Screens` (`:5-8`), so **only panels can be screens**; every screen is a `PanelElement` whose `Children` are the top-level widgets.

#### 5.10.2 Property panel generation

Generation is **explicit factory, not reflection-based discovery**: `ElementViewModelFactory` holds

```csharp
Creators[typeof(PanelElement)] = (c, e) => new PanelProperties(c, e);   // :8-25, 15 entries
DiscriminatorToDto["Panel"] = typeof(PanelElement);                     // :27-44, 15 entries
DtoToDiscriminator = DiscriminatorToDto.ToDictionary(kv => kv.Value, kv => kv.Key); // :46-47
Create(Element, Entity)     // :49-54, unknown types fall back to PanelProperties
GetDiscriminator(Element)   // :56-57, unknown types fall back to "Panel"
CreateDefault(string)       // :59-65, unknown keys fall back to PanelElement via Activator
```

Each property VM receives both the DTO (`config`) and the live entity, and every setter writes both sides, then calls `RaisePropertyChanged`. Example: `UIElementProperties.X` sets `_config.X` and `_entity.Offset.SetPixels(value, Y)` (`:78-89`); `Width`/`Height` likewise (`:104-128`). The anchor list is a `SelectableList<string>` over a 14-entry `AnchorMap` (`:12-28`) whose `SelectionChanged` writes `_config.Anchor = name` **and** `_entity.Anchor = anchor` (`:49-57`). `SlotGridProperties` re-derives `Width`/`Height` from `Columns*SlotSize + Spacing*(Columns-1)` and hides the base values with `[Browsable(false)] public new int Width/Height` (`SlotGridProperties.cs:15-17`).

The property grid displayed is the bodong `PropertyGrid` with `IsQuickFilterVisible="False"` (`EditorUILayoutWindow.axaml:101`); categories used across the VMs are `Identity`, `Layout`, `State`, `Texture`, `Text`, `Text Input`, `Numeric Input`, `Range`, `Slot Grid`, `List`, `Checkable`.

#### 5.10.3 Window flow

`EditorUILayoutWindow` (`:16`) constructs `EditorUILayoutViewModel`, wires `RequestRefresh → RebuildTree` and `RequestOpenTheme → new EditorUIThemeWindow().Show()` (`:36-37`), creates `IguinaEditorPreview(800, 608)` (`:39`), loads `Data/UI/Layout.json` when the directory exists (`:41-43`, `:59-60`), starts a 33 ms timer (`:45-47`) and builds the Add flyout (`:49`).

`SelectScreen()` (`:68-87`) clears the preview and property grid, finds the `PanelElement` whose `Name` equals `SelectedScreen`, builds it through `LayoutBuilder.BuildScreen(preview.UISystem, screen)` which returns `(Panel, Dictionary<string,Entity> registry)`, loads the panel into the preview, then builds a tree: a root `EntityNode { Header = "[Screen] name", Entity = panel }` whose children come from `MakeElementNode` (`:94-103`). Each node's `Header` is `"[{discriminator}] {name}"`; the live entity is attached when the registry contains the element name.

`treEntities_SelectionChanged` (`:105-119`) stores `SelectedNode` and, only when the node has **both** an `Entity` and a `ConfigElement`, sets `propertyGrid.DataContext = ElementViewModelFactory.Create(...)`. Screen-level nodes therefore never show properties.

`BuildAddFlyout` (`:121-140`) hard-codes 15 `(key, label)` pairs; `AddElement` (`:142-156`) creates a default DTO with `Name = "New{discriminator}"`, `X=Y=0`, `Width=100`, `Height=24` and calls `_viewModel.AddElement`.

`EditorUILayoutViewModel` (`:9`) behaviour:
- `Load(themeDir)` reads `Layout.json` via `InterfaceRepository.Load`, fills `ScreenNames`, selects the first screen (`:42-57`).
- `AddElement` appends to **`Screens[0].Children`** regardless of the selected screen (`:65-71`); `Remove`/`Reorder` also operate on `Screens[0]` (`:73-99`). With more than one screen in the file, editing the second screen still mutates the first.
- `RemoveRecursive`/`ReorderInList` recurse depth-first through `Children` (`:111-130`).
- `Save` writes the path captured at load time via `InterfaceRepository.Save` (`:104-109`); if no `Layout.json` existed, `_configPath` stays empty and `Save` silently does nothing (`:107`).

Preview rendering: `OnRenderTick` → `_preview.Draw()` → `imgPreview.Blit(_preview.Target)` (`:62-66`), i.e. the same SFML→Avalonia blit used by the map canvas. `IguinaEditorPreview` builds `SfmlRenderer(Target, Directories.UiTheme.FullName, new Font(Graphics/Fonts/Georgia.ttf))` and `new UISystem(SystemStyle.json, renderer, new StubInputProvider())` (`IguinaEditorPreview.cs:21-28`). `LoadEntity` removes the previous root child before adding (`:31-36`); the stub input provider returns a zero point, no buttons, no wheel, no text and no keyboard interaction (`StubInputProvider.cs:6-13`), so nothing in the preview is clickable.

#### 5.10.4 Output document

The saved artefact is `Data/UI/Layout.json`, serialised by `InterfaceRepository` with `WriteIndented`, camelCase names, and `DefaultIgnoreCondition = WhenWritingNull | WhenWritingDefault` (`InterfaceRepository.cs:10-16`). Because of the ignore-default policy, any property equal to its default (`X = 0`, `Visible = true`, `Anchor = "TopLeft"`, empty `Children`) is omitted from the file. The runtime consumes it in `CryBits.Client.UI.UiContext.LoadScreen` (`src/CryBits.Client/UI/UiContext.cs:59-70`) by loading the same `Layout.json`, selecting a screen by name, and calling the same `LayoutBuilder.BuildScreen`. The editor's `SlotGrid`/`Picture` entities are also the client's runtime types (`CryBits.Client.Framework.UI.Entities.*`), so editor and client instantiate identical entity classes.

### 5.11 UI theme editor

`EditorUIThemeWindow` (`:14-26`) creates `EditorUIThemeViewModel`, calls `LoadFileList()`, creates `IguinaEditorPreview(400, 300)`, and starts a 33 ms timer that only re-draws the preview (`:35-39`).

`EditorUIThemeViewModel.LoadFileList` (`:25-40`) enumerates `Data/UI/Styles/*.json` sorted by file name, then appends `SystemStyle.json` and `Layout.json` if present. `SelectFile` (`:42-58`) resolves the path (top-level vs `Styles/`), caches `_savedContent`, and exposes `FileContent`. `Save` writes the raw text with `File.WriteAllText` (`:73-79`); `RevertFile` restores the cached text (`:66-71`); `RefreshPreview` is an empty body with the comment "Preview drawing is handled externally via the timer" (`:60-64`).

The preview `UISystem` is constructed **once** with `SystemStyle.json` at window construction (`IguinaEditorPreview.cs:27-28`), and nothing re-creates it after a save, so an edited theme file is not reflected in that preview instance.

### 5.12 Network handler types

- `PackageSender` (`Network/PackageSender.cs:12`) — `Connect(username, password)` sends `ConnectPacket { IsClientAccess = true }` on the default `ReliableOrdered` channel (`:14-15`). Requests (`RequestClasses`, `RequestMap(map)`, `RequestNpcs`, `RequestItems`, `RequestShops`) use `ReliableUnordered` (`:17-25`). Writes (`WriteClasses`, `WriteMaps`, `WriteNpcs`, `WriteItems`, `WriteShops`) send whole dictionaries on the default channel (`:26-35`).
- `AuthHandler` (`Network/Handlers/AuthHandler.cs:10`) — `[PacketHandler] Alert(AlertPacket)` → `MessageBox.Show`; `[PacketHandler] Connect(ConnectPacket)` → `LoginWindow.HideWindow(shell)` + `EditorMapsWindow.Open(shell)` (`:18-23`). Note the ack packet type is the client→server `ConnectPacket` type, reused as the server's success notification.
- `ContentHandler` (`Network/Handlers/ContentHandler.cs:7`) — `Classes`/`Items`/`Npcs`/`Shops` assign the packet's dictionary directly to the catalog property (replacing the collection instance); `Maps` clears and repopulates the existing dictionary (`:22-27`); a single `Map` replaces one entry (`:30-34`).

Both handler objects are registered once in `Program.cs:36-37` through `PacketDispatcher.Register`, which reflects over `[PacketHandler]` methods and builds compiled delegates (`CryBits.Client.Framework/Network/PacketDispatcher.cs:21-43`, `:77-93`).

## 6. Execution Model / Control Flow

### 6.1 Boot sequence

`Program.Main()` (`Program.cs:20-54`), in order:

1. `Directories.Create()` (`:22`) — creates every asset/data directory under `AppContext.BaseDirectory` (`CryBits.Client.Framework/Constants/Directories.cs:42-71`).
2. `OptionsRepository.Read()` (`:23`) — loads `Data/Options.json` into `Options.Instance` (`OptionsRepository.cs:10-20`).
3. Construct `AudioManager`, `DefinitionCatalog`, `Renderer`, `UdpClientTransport` (`:26-29`).
4. `clientTransport.Connect("localhost", Config.Port, Config.GameName)` (`:30`) — **blocking** up to 1000 ms polling LiteNetLib (`UdpClientTransport.cs:45-52`), executed on the main thread before Avalonia exists.
5. Construct `Connection`, `PackageSender`, `EditorShell` (`:31-33`). The shell immediately builds `MapInstance`, `TileRenderer`, `MapRenderer`, `Loop` (`EditorShell.cs:29-32`).
6. `audio.LoadSounds()` (`:35`) — loads every file in `Audio/Sounds` into SFML `Sound` objects (`AudioManager.cs:17-24`).
7. Register `AuthHandler` + `ContentHandler` (`:36-37`).
8. `connection.Start(onDisconnected: () => Leave(shell))` (`:40`) — subscribes `OnDisconnected` and `OnDataReceived → PacketDispatcher.Dispatch` (`Connection.cs:20-25`).
9. Start the loop thread (`:41-49`): a `Thread` with `IsBackground = true` that calls `App.WaitUntilReady()` (blocks on a `ManualResetEventSlim`), then `LoginWindow.Open(shell)` (posts to the UI thread), then `shell.Loop.Run().GetAwaiter().GetResult()`.
10. `BuildAvaloniaApp().StartWithClassicDesktopLifetime([], desktop => desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown)` (`:51-53`) — blocks the main thread for the app's lifetime.

`App.OnFrameworkInitializationCompleted` sets the ready event (`App.axaml.cs:18-22`); `App.Initialize` only loads XAML (`:13-16`). No main window is created by the framework — the login window is posted by the loop thread.

On transport disconnect, `Leave` (`Program.cs:61-72`) posts to the UI thread, closes every window in `desktop.Windows`, and re-opens the login window. Because `ShutdownMode` is `OnExplicitShutdown` and nothing calls `Shutdown()`, closing all windows does not terminate the process; the loop thread exits only when `shell.Working` becomes false (the login window's `Closed` handler, `LoginWindow.axaml.cs:20`), after which `Loop.Run` calls `shell.Close()` → `Connection.Disconnect()` plus a ≤1 s wait (`EditorShell.cs:57-65`).

### 6.2 Threading model (exact)

| Thread | Owns | Runs |
| --- | --- | --- |
| Avalonia UI thread (main) | All windows, panes, `DispatcherTimer`s, all SFML **rendering** into `RenderTexture`, all blits, all `Textures` access from the render path | `OnRenderTick` at 33 ms per open editor window; every pointer/command handler; `MessageBox.ShowAsync` |
| Editor loop thread (one, `IsBackground`) | `Loop.Run`, `Connection.Poll` (LiteNetLib `PollEvents`), therefore **all packet handler bodies** that do not explicitly post | 10 ms `PeriodicTimer` ticks: `Connection.Poll`, `MapInstance.UpdateFog`, `MapInstance.UpdateWeather`, `MapsMusic` |
| LiteNetLib internal receive thread | `_listener.NetworkReceiveEvent` → `OnDataReceived` (`UdpClientTransport.cs:27-32`) | Invokes `PacketDispatcher.Dispatch` directly on that thread |

Boundary crossings that exist:

- `EditorMapsWindow.Open`, `LoginWindow.Open`, `LoginWindow.HideWindow`, `MessageBox.Show` and `Program.Leave` all wrap their bodies in `Dispatcher.UIThread.Post`.
- `ContentHandler` mutates `DefinitionCatalog` dictionaries directly on whichever thread dispatched the packet (loop thread during `Poll`, or LiteNetLib's receive thread), while the UI thread enumerates the same dictionaries (e.g. `MapExplorerPane.RefreshList` iterating `Catalog.Maps.Values`, `MapExplorerPane.axaml.cs:27-29`).
- `EditorMapsWindow.SelectedMap` is a plain auto-property (`:93`) read by the loop thread through `shell.MapsWindow` in `MapsMusic()` (`Loop.cs:52`, `:71`, `:79`) and by `MapInstance.UpdateFog/UpdateWeather`; the flags `IsOpen`/`ShowAudioSafe`/`ShowVisualizationSafe` are `volatile` (`:43-49`), `SelectedMap` is not.
- `shell.Fps` is written by the loop thread (`Loop.cs:23`) and read by the UI thread (`EditorMapsWindow.axaml.cs:382`).
- `MapInstance` fog offsets and the `Weather` array are written on the loop thread and read inside `MapRenderer` on the UI thread (`MapRenderer.cs:203-204`, `:219-223`).

### 6.3 Hybrid rendering: Avalonia (Skia) + SFML

**There is no window-handle interop, no `RenderWindow`, no native child window and no GPU sharing.** SFML is used purely as an offscreen software/GPU rasteriser into `SFML.Graphics.RenderTexture` objects; Avalonia never learns that SFML exists. The only integration point is a CPU-side pixel copy into an Avalonia bitmap.

Mechanism, per frame, per editor window:

```
UI thread, DispatcherTimer (33 ms)
  ↓
MapRenderer.EditorMapsMap()            // MapRenderer.cs:38
  WinMap.Clear(Black)                  // RenderTexture, GPU/GL context owned by SFML
  ... sprite draws via Renderer.Draw (SFML Sprite per call) ...
  WinMap.Display()                     // :52  flush to the RenderTexture
  ↓
mapCanvasPane.ImgMap.Blit(WinMap)      // EditorMapsWindow.axaml.cs:328
  ↓
SfmlRenderBlit.Blit(Image, RenderTexture)          // SfmlRenderBlit.cs:16-21
  renderTexture.Texture.CopyToImage()  // :19  GPU→CPU readback into SFML.Graphics.Image
  ↓
BlitImage(Image, SfmlImage, 1, 1)                  // :30
  target.Source as WriteableBitmap     // :39  reuse if size matches
  new WriteableBitmap(PixelSize, 96dpi, PixelFormat.Rgba8888, AlphaFormat.Unpremul)  // :44-48
  using (var fb = bitmap.Lock())       // :52
      for each row y: Marshal.Copy(sfmlImage.Pixels, y*fullW*4, fb.Address + y*fb.RowBytes, frameW*4)  // :54-60
  target.InvalidateVisual()            // :63
```

Properties of this mechanism, as implemented:

1. **No handle usage.** Neither `SFML.Window` nor Avalonia interop types appear in the editors (repository grep for `RenderWindow`, `WindowHandle`, `NativeWindow`, `hwnd` in `src/CryBits.Editors` returns nothing). `Program.cs` never creates an SFML window.
2. **Two full-frame copies per tick per canvas.** `CopyToImage()` reads the framebuffer back to CPU, then `Marshal.Copy` writes it row-by-row into the locked bitmap. Both happen on the UI thread inside the `DispatcherTimer` callback. Row-pitch differences are handled explicitly via `fb.RowBytes` (`:58`), so the copy is correct for padded bitmaps.
3. **Fixed pixel format.** The bitmap is always created with `PixelFormat.Rgba8888` and `AlphaFormat.Unpremul` at 96 DPI (`:44-48`); there is no negotiation with the SFML image format. All bitmaps are RGBA regardless of platform.
4. **Resize is polling-based.** The map render target is compared against `ZoomBorder.Bounds` each tick and disposed/recreated inline (`EditorMapsWindow.axaml.cs:313-323`, `:333-341`); the tile sheet target likewise. The `WriteableBitmap` is recreated only when its `PixelSize` differs from the frame size (`SfmlRenderBlit.cs:41-50`).
5. **Zoom/pan is applied by Avalonia, not SFML.** `ZoomBorder` transforms the `Image` (`MapCanvasPane.axaml:7-15`); the rendered bitmap stays at 1:1 device pixels, so zooming upscales the bitmap.
6. **Multi-frame textures are cropped, not animated.** `Blit(Image, Texture, cols, rows)` divides the sheet into `frameW/frameH` and copies only the top-left frame (`:32-37`, `:57-59`); used by class/NPC previews with `cols: 4, rows: 4` (`EditorClassesWindow.axaml.cs:154`, `EditorNpcsWindow.axaml.cs:108`) and by the item preview with 1×1.
7. **Fragile points visible in source.** (a) Allocation/readback per tick with no throttling beyond the 33 ms timer; the number of ticks grows with every open editor window that renders (map window, tiles window, layout window, theme window each own a timer). (b) `SfmlRenderBlit` disposes the previous `WriteableBitmap` while it may still be the `Image.Source` of the previous frame (`:43`), then reassigns. (c) SFML `Texture`/`RenderTexture` objects are created and disposed on the UI thread (`EditorMapsWindow.OnLoaded`/`OnClosed`, `:287-289`/`:303-306`) while `Textures` (a process-wide static SFML texture cache) is also read from the loop thread via `MapInstance.UpdateFogX` (`MapInstance.cs:42`) — two threads touch SFML assets. (d) The theme/layout previews share the same blit path but different `RenderTexture` sizes (800×608, 400×300).
8. **`RenderTexture` lifetime is window-scoped.** `MapRenderer.WinMap`/`WinMapTile` are nulled and disposed in `EditorMapsWindow.OnClosed` (`:303-306`); `TileRenderer.WinTile` in `EditorTilesWindow.OnClosed` (`:57-58`); `IguinaEditorPreview.Target` in `Dispose` (`IguinaEditorPreview.cs:51-54`), called from both UI windows' `OnClosed`.

### 6.4 Content request/push flow (editor ↔ server)

```
LoginWindow.Connect
  Connection.TryConnect → transport.Connect("localhost", Config.Port, Config.GameName)
  PackageSender.Connect(user, pass) → ConnectPacket{IsClientAccess=true}

Host AuthService.Connect (src/CryBits.Host/Services/AuthService.cs:28)
  validates account + bcrypt, sets Session.Account.AccessLevel = Administrator (:60)
  if editor: requires AccessLevel >= Access.Editor (:67), sets session.InEditor = true (:73)
             then pushes Maps+Items+Shops+Classes+Npcs (editor=true, i.e. with chunks) (:74-78)
             then AuthSender.Connect(session) (:79)

Editors AuthHandler.Connect
  LoginWindow.HideWindow  →  EditorMapsWindow.Open(shell)   // map list already populated

ContentHandler.Classes/Items/Shops/Npcs → catalog dictionaries replaced
ContentHandler.Maps → catalog.Maps.Clear() + repopulate (each Map carries Chunks)
```

Saving:

```
Save All (map toolbar)  → PackageSender.WriteMaps(catalog.Maps)  → WriteMapsPacket
Host ContentService.WriteMaps (ContentService.cs:38)
  permission check (session.Account.AccessLevel < Access.Editor → Alert, return)
  catalog.Maps = packet.Maps; mapRepository.SaveAllMaps(...); worldInitializer.Initialize()
  for each session != sender: if InEditor → ContentSender.Map(t, map, editor:true)
                              else if character is on that map → ContentSender.Map(t, map)  // chunks stripped
```

Per-class/item/NPC/shop writes follow the same shape minus `worldInitializer` and with `contentRepository.SaveAll(...)`; every other session receives the full dictionary (`ContentService.cs:34-35`, `:77-78`, `:93-94`, `:109-110`). Reloading a single map (`butReload`) sends `RequestMapPacket { Id }`; the host answers from `catalog.Maps` with chunks when `session.InEditor` is set (`ContentService.cs:119-126`), which the editor applies through `ContentHandler.Map`.

### 6.5 Window open/close protocol

Every secondary editor follows the same shape:

```csharp
public static void Open(Window owner, …, PackageSender sender) {
    // optional precondition + MessageBox
    owner.Hide();
    var window = new …Window(catalog, sender);
    window.Closed += (_, _) => owner.Show();
    window.Show();
}
```

Used by Classes (`:20-32`), Items (`:18-24`), NPCs (`:20-26`), Shops (`:18-30`), Tiles (`:20-26`), UI layout (`:18-24`). Consequently only one content editor can be visible at a time and the map editor window is hidden while it is open; the map editor's `DispatcherTimer` keeps firing while hidden (the window is only `Hide()`n, so `IsOpen` stays true and rendering continues).

## 7. Data Model

### 7.1 Content model (server-owned, editor-mutated)

| Type | Shape | Notes |
| --- | --- | --- |
| `DefinitionCatalog` | 5 × `Dictionary<Guid, T>` (`Classes`, `Items`, `Maps`, `Npcs`, `Shops`) | `src/CryBits.Definitions/Catalog/DefinitionCatalog.cs:9-16`; created once in `Program.cs:27` and shared by reference with every handler and window |
| `Map` | `Definition` + `Moral`, `Panorama`, `Music`, `ColorArgb`, `DefaultWeather`, `DefaultFog`, `DefaultLighting`, `Chunks`, `Npc` | `[MemoryPackable] partial record`; `Chunks` is `[JsonIgnore]` (`Map.cs:19`) |
| `MapChunk` | `(short X, short Y, long Version, TileData[,]? Tiles, WeatherType? WeatherOverride, FogConfig? FogOverride, byte? LightingOverride)` | `WithNextVersion()` bumps `Version` (`MapChunk.cs:19`) |
| `TileData` | `(byte Texture, int SourceX, int SourceY, bool IsAutoTile, TileAttributeUnion Attribute, Layer Layer = Ground)` | `IsBlocked`/`IsVisible` computed (`TileData.cs:15-17`) |
| `TileAttributeUnion` | union of `NoAttribute`(0), `BlockedTile`(1), `WarpTile(Guid,int,int)`(2), `SpawnTile(byte)`(3), `ItemTile(Guid,int)`(4) | MemoryPack union ids fixed at declaration (`TileAttribute.cs:5-10`) |
| `FogConfig` | `record (byte Texture, sbyte SpeedX, sbyte SpeedY, byte Alpha)`, default `(0,0,0,255)` | `src/CryBits.Definitions/Maps/FogConfig.cs:6-9` |
| `MapNpc` | `Guid NpcId`, `byte Zone`, `bool Spawn`, `int X`, `int Y` | `MapNpc.cs:6-13` |

Serialisation notes: `ChunkCoord` and `MapChunk` and `TileData` are `[MemoryPackable]`; the `Chunks` dictionary is round-tripped by MemoryPack over the wire while the host's JSON path ignores it, so the same `Map` type has two different persisted shapes depending on transport.

### 7.2 Tile metadata (local only)

`CryBits.Client.Framework.Entities.Tile.Tile` — `[MemoryPackable]` but persisted with `System.Text.Json` (`TileRepository.cs:31`, `:47`): `byte Width`, `byte Height`, `TileData[,] Data`, where `TileData` here is `CryBits.Client.Framework.Entities.Tile.TileData { byte Attribute; bool[] Block = new bool[4] }`. Lives at `Data/Tiles/{index}.json` (`TileRepository.cs:20`, `:46`). `TileRepository.Read` creates and writes a default file when missing (`:22-28`).

Note the type-name collision: `CryBits.Definitions.Maps.TileData` (map cell, a record) vs `CryBits.Client.Framework.Entities.Tile.TileData` (tileset cell metadata, a class). Editors alias the former explicitly (`using DefinitionsTileData = CryBits.Definitions.Maps.TileData;`, `MapCanvasPane.axaml.cs:6`, `EditorMapsWindow.axaml.cs:13`).

### 7.3 UI layout and theme (local only)

- `Data/UI/Layout.json` — `UILayout` (list of `PanelElement` screens), camelCase, defaults omitted (`InterfaceRepository.cs:10-16`).
- `Data/UI/SystemStyle.json` — Iguina theme, consumed by `UISystem` construction only.
- `Data/UI/Styles/*.json` — style sheets enumerated by the theme editor.

### 7.4 Options (local only)

`Data/Options.json` ↔ `Options` (`Options.cs:3-18`). Editors write it from three places: `LoginViewModel.Connect` (username), `ToolbarPane.OnEdition`/`OnVisualization` (`PreMapView`). Keys that exist but are never read by the editors: `PreMapGrid`, `PreMapAudio`, `Sounds`, `Musics` (the latter two are read by `AudioManager`).

## 8. Contracts & Boundaries

### 8.1 Network contract (packets used by the editors)

| Packet | Direction | Channel | Payload | Host handler |
| --- | --- | --- | --- | --- |
| `ConnectPacket` | out | ReliableOrdered | `Username`, `Password`, `IsClientAccess = true` | `AuthService.Connect` |
| `ConnectPacket` | in (ack) | — | — | editor `AuthHandler.Connect` |
| `AlertPacket` | in | — | `Message` | editor `AuthHandler.Alert` |
| `MapsPacket` | in | — | editor: maps **with** `Chunks` | pushed at login; `ContentService.RequestMaps` |
| `MapPacket` | in | — | one map with chunks | `ContentService.RequestMap` when `InEditor` |
| `ClassesPacket`/`ItemsPacket`/`NpcsPacket`/`ShopsPacket` | in | — | full dictionaries | pushed at login + on every other session's write |
| `RequestClassesPacket` | out | ReliableUnordered | — | `ContentService.RequestClasses` |
| `RequestMapPacket` | out | ReliableUnordered | `Id`, `SendMap` (editor sends only `Id`) | `ContentService.RequestMap` |
| `RequestNpcs/Items/ShopsPacket` | out | ReliableUnordered | — | corresponding `Request*` |
| `WriteClasses/Maps/Npcs/Items/ShopsPacket` | out | ReliableOrdered | full dictionaries | `ContentService.Write*` |

Editor-side asymmetry to note: `PackageSender` has no `RequestMaps()` method even though `RequestMapsPacket` exists (`Protocol/Packets/Client/ContentClientPackets.cs:51`) and the host implements it (`ContentService.cs:139-143`); the editors obtain the full map list only from the login push.

### 8.2 Session/authorisation contract

`Session.InEditor` (`src/CryBits.Host/Core/Session.cs:19`) is set once at editor login (`AuthService.cs:73`) and is never cleared. It changes host behaviour in three places: map content includes `Chunks` only for editor sessions (`ContentSender.Map`/`Maps`, `src/CryBits.Host/Network/Senders/ContentSender.cs:12-20`), `RequestMap` returns the catalog copy instead of the live instance and skips simulation bookkeeping (`ContentService.cs:122-126` vs `:127-136`), and `WriteMaps` broadcasts to editor sessions unconditionally (`ContentService.cs:53-56`). Write authorisation is `session.Account.AccessLevel < Access.Editor` → `authSender.Alert` + return (`ContentService.cs:25`, `:41`, `:68`, `:84`, `:100`).

Note `AuthService.Connect` sets `session.Account.AccessLevel = Access.Administrator` unconditionally after password verification (`AuthService.cs:60`), before the editor check, so the persisted `record.Access` value is overwritten in memory.

### 8.3 Public surface / leakage

Everything in `CryBits.Editors` is `internal` except `MapWeatherParticleInstance` (`public struct`, `Entities/MapWeatherParticleInstance.cs:5`). There is no `InternalsVisibleTo`. Windows are therefore not addressable from other assemblies, which is consistent with the project being a leaf executable.

Leakage flows *into* the editors from `CryBits.Client.Framework`, whose public API exposes SFML types directly:

| Member | Leaked type |
| --- | --- |
| `Textures.Characters/Tiles/Faces/Panoramas/Fogs/Items/Weather/Blank/…` | `SFML.Graphics.Texture` (`Assets/Textures.cs:10-25`) |
| `Fonts.Default` | `SFML.Graphics.Font` (`Assets/Fonts.cs:8`) |
| `AudioManager.Sounds`, `CurrentMusicDevice`, `PlaySound`, `PlayMusic` | `SFML.Audio.Sound`, `SFML.Audio.Music` (`Audio/AudioManager.cs:9`, `:12`) |
| `Textures.ToSize()` extension | returns `System.Drawing.Size` (`Assets/Textures.cs:44`) |
| `Tile`/`TileData` | `System.Drawing` free, but `[MemoryPackable]` (`Entities/Tile/Tile.cs:8`) |

`CryBits.Editors.Graphics.Renderer` also exposes SFML types in its signatures (`IRenderTarget`, `Texture`, `TextureRect`) and `MapRenderer`/`TileRenderer` expose `public RenderTexture?` fields, so the "renderer" boundary is not a boundary at all — windows reach in and assign/dispose the render targets (`EditorMapsWindow.axaml.cs:287-289`, `:303-306`).

### 8.4 Intra-process contracts

Two record types define pane contracts and are the closest thing to an interface boundary in the map editor:

- `CanvasDeps` (`MapCanvasPane.axaml.cs:15-25`): `GetSelectedMap`, `GetPaintLayer`, `ToolbarPane`, `LayersPane`, `TileSheetPane`, `AttributesPane`, `NpcPane`, `RefreshChunkList` — all `required`.
- `ToolbarDeps` (`ToolbarPane.axaml.cs:23-42`): 17 members including `GetMapSelection`, `MakeSetTile`, `GetClipboard`/`SetClipboard`, `PaintTile`, `SetShowAudio`, `SetLeftPanelMode`, `PopulateNpcCombo`, `ParentWindow`.

`ChunksPane` uses loose properties instead: `ZoomBorder` (an Avalonia control) and `GetSelectedMap` (a `Func<Map?>`) are assigned by `EditorMapsWindow.OnLoaded` (`:228-229`), giving the pane a direct dependency on the map canvas control.

## 9. Configuration & Tunables

| Setting | Location | Default | Effect |
| --- | --- | --- | --- |
| `Globals.Grid` | `src/CryBits.Definitions/Globals.cs:9` | 32 | Pixel size of every tile/cell computation |
| `MapMath.ChunkSize` | `Forms/Maps/MapMath.cs:7` | 32 | Chunk dimensions (duplicated in `ChunkGrid.ChunkSize`, `src/CryBits.Simulation/Spatial/ChunkGrid.cs:12`) |
| `Globals.ScreenWidth/Height` | `Globals.cs:30`, `:32` | 800 / 608 | Used by weather particle seeding (`MapWeatherParticleInstance.cs:29`, `:33`, `:43`) and by UI layout pixel math |
| `Globals.MaxZones` | `Globals.cs:44` | 20 | `ZonesPane` scrollbar max (`ZonesPane.axaml.cs:13`), `NpcPane` zone spinner max (`NpcPane.axaml.cs:14`) |
| `Globals.SnowMovement` | `Globals.cs:41` | 10 | Snow horizontal drift amplitude |
| Loop tick | `Logic/Loop.cs:12` | 10 ms | Network poll + fog/weather simulation cadence |
| Map render tick | `EditorMapsWindow.axaml.cs:149` | 33 ms (~30 Hz) | Canvas + tile-sheet render and blit |
| Tiles render tick | `EditorTilesWindow.axaml.cs:49` | 33 ms | Tile preview render and blit |
| Layout preview tick | `EditorUILayoutWindow.axaml.cs:45` | 33 ms | Iguina preview render and blit |
| Theme preview tick | `EditorUIThemeWindow.axaml.cs:23` | 33 ms | Iguina preview render and blit |
| Map canvas fallback size | `EditorMapsWindow.axaml.cs:70`, `:79` | 800 × 600 | Used when `ZoomBorder.Bounds` is still 0 at load |
| Tile editor canvas | `EditorTilesWindow.axaml.cs:28-29`, `TileEditorViewModel.cs:67-68` | 298 × 443 | `RenderTexture` size and scroll-bound maths |
| UI preview size | `EditorUILayoutWindow.axaml.cs:39` | 800 × 608 | `RenderTexture` + `X.GetValueInPixels(800)`/`608` in `UIElementProperties` |
| Theme preview size | `EditorUIThemeWindow.axaml.cs:22` | 400 × 300 | `RenderTexture` size |
| Autotile selection size | `TileSheetPane.axaml.cs:114-116` | 2 × 3 | Fixed multi-tile block for autotiles |
| Fog wrap speed | `MapInstance.cs:60`, `:86` | `50 - abs(speed)` ms | Fog offset step interval |
| Snow step interval | `MapInstance.cs:117` | 35 ms | Horizontal drift update cadence |
| Lightning step | `MapInstance.cs:128`, `:169` | 25 ms / `Lightning = 190` | Fade and flash magnitude |
| Thunder chance | `MapInstance.cs:163` | 1/1000 per tick | Weather audio trigger |
| Weather despawn | `MapInstance.cs:158` | 16000 px | Particle respawn threshold |
| Audio volume | `AudioManager.cs:32`, `:60` | 20 | Sound and music volume |
| Server endpoint | `Program.cs:30`, `Connection.cs:42` | `"localhost"`, `Config.Port`, `Config.GameName` | Hard-coded host, configured port/key |
| Connect wait | `UdpClientTransport.cs:50`, `EditorShell.cs:63` | 1000 ms | Blocking connect and disconnect grace |
| Default slot-grid texture | `LayoutBuilder.cs:11` | `"Textures/TextBox.png"` | Fill texture for `SlotGrid` at runtime |
| Default new element geometry | `EditorUILayoutWindow.axaml.cs:150-154` | 100 × 24 at (0,0) | Every element added from the flyout |
| Window geometry | each `.axaml` | see individual files | `CanResize=False` on all content editors except the map window (`:14`) and the theme window |
| Persisted option keys | `Options.cs:7-17` | see file | `PreMapView` written by toolbar; `PreMapGrid`/`PreMapAudio` unused by editors |

Grid/zoom limits in XAML: the map canvas `ZoomBorder` sets `ZoomSpeed=1.2` (`MapCanvasPane.axaml:15`) with no explicit min/max zoom; the tile sheet's vertical scrollbar declares `Maximum="255"` but is recomputed at layout time (`TileSheetPane.axaml:37`, `TileSheetPane.axaml.cs:120-128`).

## 10. Extension Points

### 10.1 Add a new content editor window

1. Add `Forms/<Area>/Editor<Area>Window.axaml` + `.axaml.cs` with the `Open(Window owner, DefinitionCatalog, PackageSender)` pattern; `owner.Hide()` and restore on `Closed`.
2. Add a `[ObservableProperty]`-based `*EditorViewModel` in the same folder that exposes model properties with getter/setter pass-through plus `RequestClose`/`RequestRefreshList` events and `CreateNew`/`Remove`/`Save`/`Cancel` `[RelayCommand]`s.
3. `Save` must call `PackageSender.Write*`, `Cancel` must call `PackageSender.Request*`.
4. Add a `CommandBarButton` to `ToolbarPane.axaml` under `CommandBar.SecondaryCommands` (`:87-95`) and a click handler in `ToolbarPane.WireHandlers` (`:89-94`) wiring `Editor<Area>Window.Open(_deps!.ParentWindow!, _deps!.Catalog, _deps!.Sender)`.
5. If the content type is new (not one of the five), add the packet pair in `CryBits.Protocol`, a handler in `ContentHandler`, a sender method in `PackageSender`, and a host handler in `ContentService` with the `Access.Editor` guard.

### 10.2 Add a map-editor pane

1. Create `Forms/Maps/Panes/<Name>Pane.axaml(.cs)` as a `UserControl` with a parameterless constructor doing `InitializeComponent()` and event wiring.
2. Instantiate it in `EditorMapsWindow`'s constructor (`:118-125`) and add it either to `_leftPanelRoot` (overlay, hidden by default, toggled in `SetMode`, `:155-177`) or to a new `Tool`/`Document` node in the dock model by adding an `Id` in `EditorMapsWindow.axaml` and a `case` in `AssignContent` (`:206-217`).
3. Supply dependencies either through the existing `CanvasDeps`/`ToolbarDeps` records or by assigning public properties in `OnLoaded` (`:219-297`).
4. If the pane needs to alter cells, reuse `MapCanvasPane.PaintTileForTool(x, y, TileData)` via `ToolbarDeps.PaintTile`; that is the only path that creates missing chunks and bumps `Version`.

### 10.3 Add a new map mode

1. Add a `CommandBarToggleButton` to `ToolbarPane.axaml` next to the mode group (`:14-29`).
2. Add it to the exclusive array in `ModesExclusive` (`:150`) and to the `SetLeftPanelMode` dispatch (`:155-158`).
3. Add a `case` in `EditorMapsWindow.SetMode` (`:162-176`) naming the pane to show.
4. Add a branch in `MapCanvasPane.OnPointerPressed`/`OnPointerMoved`/`OnPointerReleased` for the new mode's mouse semantics.
5. If rendering changes per mode, add a `Mode<Name>` forwarding property in `EditorMapsWindow` (`:52-57`) and read it in `MapRenderer`.

### 10.4 Add a UI element type (15 touch points)

1. `src/CryBits.Client.Framework/Persistence/Dtos/InterfaceDtos.cs`: new `sealed class <Name>Element : Element` with its fields, plus a `[JsonDerivedType(typeof(<Name>Element), "<Name>")]` line on `Element` (`:10-25`).
2. `src/CryBits.Client.Framework/UI/LayoutBuilder.cs`: a `Build<Name>` method and a `Builders[typeof(<Name>Element)]` registration (`:13-30`).
3. `Forms/UI/ViewModels/<Name>Properties.cs`: subclass `UIElementProperties`, override `GetTypeDiscriminator()`, add `[Category]` properties writing to both DTO and entity.
4. `Forms/UI/ViewModels/ElementViewModelFactory.cs`: two dictionary entries (`Creators`, `DiscriminatorToDto`); `DtoToDiscriminator` derives automatically.
5. `Forms/UI/EditorUILayoutWindow.axaml.cs`: one `(key, label)` tuple in `BuildAddFlyout` (`:123-129`).
6. If the runtime needs to react to the element, add a typed accessor through `UiContext.Registry` (`src/CryBits.Client/UI/UiContext.cs:24-40`) — the editor preview has no such consumer and shows the element inert.

### 10.5 Add a tile attribute

1. Add the record to `TileAttributeUnion` with the next `[MemoryPackUnion]` id (`src/CryBits.Definitions/Maps/TileAttribute.cs:5-33`).
2. Handle it in `AttributesPane.GetSelectedAttribute` (`:36-55`) and add a `RadioButton` + options panel in `AttributesPane.axaml`.
3. Add the overlay case in `MapRenderer.EditorMapsMapAttributes` (`:159-177`).
4. Implement its gameplay meaning in the host/simulation (outside this subsystem).

## 11. Cross-Cutting Observations

### 11.1 Code-behind vs MVVM split

| Window | Lines code-behind / VM | VM holds | Code-behind holds |
| --- | --- | --- | --- |
| Login | 44 / 49 | all state + command | window lifetime only |
| Maps | 400 / 159 (`MapProperties`) | only the property-grid adapter | every editing operation, rendering, selection, clipboard, mode switching |
| Classes | 201 / 168 | scalar fields + 4 commands | texture lists, item lists, spawn-map combo, preview |
| Items | 148 / 209 | scalar fields + 4 commands | type panels, combos, preview |
| NPCs | 218 / 187 | scalar fields + 4 commands | drop list, ally list, behaviour/shop visibility |
| Shops | 173 / 55 | name + 4 commands | sold/bought lists, currency, add-item form |
| Tiles | 110 / 72 | index/scroll/mode + 3 commands | painting, render timer |
| UI Layout | 162 / 131 | layout document + add/remove/reorder/save | tree construction, preview, flyout, property grid wiring |
| UI Theme | 40 / 80 | file list/content/save | preview only |

In every content editor the `DataContext` of the window is swapped on list selection (`EditorClassesWindow.axaml.cs:70`, `EditorItemsWindow.axaml.cs:76`, `EditorNpcsWindow.axaml.cs:67`, `EditorShopsWindow.axaml.cs:85`), and commands that live on the *selected* item's VM are used to create new items (`CreateNewCommand` bound in the list panel), so "New" is only executable while an item is selected; `pnlContent`/`pnlRight` is hidden when the filtered list is empty (`EditorItemsWindow.axaml.cs:63`), which removes the New button along with the panel.

### 11.2 Duplicated logic between editors and client

| Concept | Editor implementation | Client implementation |
| --- | --- | --- |
| Chunk iteration + tile quad emission | `Graphics/Renderers/MapRenderer.cs:70-128` (nested loops, source rect `SourceX*32`) | `src/CryBits.Client/Rendering/Map/TilemapRenderer.cs:17-66` (same loops, batched `VertexArray` per texture) |
| Fog drift + wrap | `Entities/MapInstance.cs:37-87` (imperative, `FogX/FogY`, timers) | `src/CryBits.Client/Components/FogComponent.cs` + `Spawners/FogSpawner.cs` + `Rendering/Effects/FogRenderer.cs` |
| Weather particles | `Entities/MapInstance.cs:89-171` + `Entities/MapWeatherParticleInstance.cs` (struct array, audio in the same method) | `src/CryBits.Client/Components/WeatherParticleComponent.cs` + `Spawners/WeatherSpawner.cs` + `Systems/Map/WeatherSimulationSystem.cs` + `Rendering/Effects/WeatherParticleRenderer.cs` |
| UI layout instantiation | `IguinaEditorPreview` + `LayoutBuilder.BuildScreen` + registry → `EntityNode` | `src/CryBits.Client/UI/UiContext.cs:59-74` + the same `LayoutBuilder.BuildScreen` and registry |
| Iguina bootstrap | `IguinaEditorPreview.cs:19-29` (theme dir, `SystemStyle.json`, `Georgia.ttf`, `RenderTexture`) | `src/CryBits.Client/UI/UiContext.cs:42-57` (identical sequence, real `SfmlInputProvider`) |
| Attribute overlay letters | `MapRenderer.cs:159-177` (`B`/`T`/`I`/`Z`) | gameplay consumption in host/simulation (`BlockedTile`, `WarpTile`, `ItemTile`) |
| Chunk size constant | `MapMath.ChunkSize = 32` | `ChunkGrid.ChunkSize = 32` (`src/CryBits.Simulation/Spatial/ChunkGrid.cs:12`) |

### 11.3 Dead, unreachable or non-functional paths

| Item | Evidence |
| --- | --- |
| `Tile.List` never assigned | Declared `public static Tile[] List = [];` (`CryBits.Client.Framework/Entities/Tile/Tile.cs:12`); no assignment anywhere in the solution; `TileRepository.ReadAll()` (`TileRepository.cs:11-16`) has no callers. `TileRenderer` indexes it (`TileRenderer.cs:53`, `:68`, `:71`, `:79`) and `EditorTilesWindow` dereferences it (`:84`), so the tile attribute/dir-block overlay and click handler depend on an empty array |
| `TileRepository.WriteAll()` iterates the empty list | `TileRepository.cs:36` — saving from the Tiles editor writes nothing while `Tile.List.Length == 0` |
| Tiles editor scrollbars | `scrlTileX`/`scrlTileY` have no bindings or handlers (`EditorTilesWindow.axaml:52-74`), so `TileEditorViewModel.ScrollX/Y` never change after construction |
| `ZonesPane` zone picker | `ScrlZone` is exposed (`ZonesPane.axaml.cs:20`) but never read; the scrollbar only updates a label (`:14`, `:22-26`) and nothing creates `SpawnTile` attributes — so Spawn/Zone attributes are rendered (`MapRenderer.cs:173-176`) and cleared (`ZonesPane.axaml.cs:38`) but cannot be authored |
| `AttributesPane.Catalog` and `NpcPane.Catalog` | Declared (`AttributesPane.axaml.cs:24`, `NpcPane.axaml.cs:21`) but never assigned by `EditorMapsWindow`; both code paths early-return on `null` (`AttributesPane.axaml.cs:29`, `NpcPane.axaml.cs:28`), so the warp-target map combo, the item-attribute combo and the NPC combo stay empty. `OnItemToggled` therefore always shows "It must have at least one item registered…" and reverts to Block (`AttributesPane.axaml.cs:96-101`) |
| `butAttributes_Import` | Wired to an empty lambda (`AttributesPane.axaml.cs:20`) |
| `EditorMapsWindow.Open(context, parent)` | Overload declared (`EditorMapsWindow.axaml.cs:32-41`), no callers |
| `EditorShell.Renderer` | Property only read by the renderers passed in the constructor; no external reader |
| `EditorUIThemeViewModel.RefreshPreview` | Empty body (`EditorUIThemeViewModel.cs:60-64`), still bound to a button (`EditorUIThemeWindow.axaml:77`) |
| `MapProperties.WeatherIntensity` | `[Browsable(false)]`, getter returns 0, setter empty (`MapProperties.cs:92-97`) |
| `LayerVm.TypeName` edit | `OnLayerOk` writes `TypeName` but never `Layer` for an existing row (`LayersPane.axaml.cs:114-118`), so changing a layer's type in the edit panel does not change its paint target |
| `IguinaEditorPreview.UISystem` never reloaded | Built once per window (`IguinaEditorPreview.cs:27-28`); theme edits on disk are not re-read |
| `ToolbarPane.ShowGrid` persistence | `butGrid` is never initialised from `Options.PreMapGrid`, and `PreMapGrid`/`PreMapAudio` are never written |
| `butGrid` has no handler | `ShowGrid` is read every tick by `MapRenderer` (`:235`) and the toggle works, but no code reacts to the change (`ToolbarPane.axaml.cs:111` is the only reference besides the XAML) |

### 11.4 Static and global state

| State | Location | Mutated from |
| --- | --- | --- |
| `Textures.*` (SFML textures) | `CryBits.Client.Framework/Assets/Textures.cs:10-25` | Static initialiser on first touch, which happens on the UI thread during first render and on the loop thread via `MapInstance.UpdateFogX` (`MapInstance.cs:42`) |
| `Fonts.Default` | `Assets/Fonts.cs:8` | Static initialiser; used by `Renderer.DrawText` from the UI thread and by `IguinaEditorPreview` |
| `Tile.List` | `CryBits.Client.Framework/Entities/Tile/Tile.cs:12` | Only `TileEditorViewModel.Clear` (`:51`) |
| `Options.Instance` | `CryBits.Client.Framework/Options.cs:5` | Login VM, toolbar view handlers |
| `PacketDispatcher._handlers` | `Network/PacketDispatcher.cs:14` | `Program.cs:36-37` at boot; process-wide, so a second editor window cannot register an override without a warning (`:37-39`) |
| `EditorClassesWindow.CurrentTextureIndex`, `EditorItemsWindow.CurrentTextureIndex`, `EditorNpcsWindow.CurrentTextureIndex` | `:34`, `:26`, `:28` | Per-window `static` fields holding texture-preview state; they outlive window instances |
| `Program.BuildAvaloniaApp` | `Program.cs:56-59` | Also used by the Avalonia designer convention |

### 11.5 Window close, dispose and leak notes

- `EditorMapsWindow.OnClosed` (`:299-309`) stops the timer, disposes both render targets, nulls `MapRenderer.WinMap/WinMapTile` and clears `shell.MapsWindow`. It does **not** unsubscribe `_mapProps.PropertyChanged` (subscribed at `:364`); `MapProperties` holds a `Map` and a `MapInstance` reference and its handler closes over `explorerPane` and `SelectedMap`.
- `MapCanvasPane`, `ToolbarPane`, `TileSheetPane`, `MapExplorerPane` attach handlers to controls in `WireHandlers()` called from `OnLoaded` (`EditorMapsWindow.axaml.cs:222-225`); `ToolbarPane.WireHandlers` is called from `Attach` (`:55`), which runs once per window, so no double subscription occurs, but there is no corresponding detach.
- `LayersPane` subscribes its own control handlers in the constructor (`:62-72`), so re-creating the window creates fresh subscriptions only.
- The secondary editors (`Classes`, `Items`, `Npcs`, `Shops`, `Tiles`, `UI`) do not null any static or shell reference on close; `Tiles` disposes `TileRenderer.WinTile` (`:57-58`) and the UI windows dispose their `IguinaEditorPreview` (`EditorUILayoutWindow.axaml.cs:52-57`, `EditorUIThemeWindow.axaml.cs:28-33`).
- `MessageBox.Show` is fire-and-forget (`Dispatcher.UIThread.Post`, `Utils/MessageBox.cs:17-18`); dialogs are not parented to the active window (`MessageBoxManager.GetMessageBoxStandard("CryBits Editor", message)`, `:26-27`).
- Because every secondary editor hides the map window rather than closing it, `EditorMapsWindow.IsOpen` remains true and its 33 ms render timer keeps blitting while invisible; `Loop.MapsMusic` also keeps evaluating the hidden window (`Loop.cs:52-80`).

### 11.6 Ordering dependencies and state mutated from multiple places

- `EditorMapsWindow.OnLoaded` must run before any pane dependency is usable: `AssignContentToDockModels` (`:285`) requires the Dock layout to exist, and `mapCanvasPane.Deps` (`:232`) requires all panes to be constructed. `propertiesPane.PrgMapProperties.DataContext` is only set after a map is selected (`:365`), which itself requires `explorerPane.RefreshList()` (`:293`) to have selected the first map.
- Tile cells are written from three places: `MapCanvasPane.PaintTile` (`:154`, bumps chunk version), `AttributesPane.SetAttributeAt/ClearAttributeAt` and `ClearAttributes` (`:57`, `:69`, `:112`, **do not** bump `Version`), and `ZonesPane.OnClear` (`:28-41`, **does not** bump `Version`). Attribute edits therefore do not participate in the chunk version counter that tile paints maintain.
- `Map.Chunks` is mutated by `MapCanvasPane.PaintTile` (add), `ChunksPane.AddChunkAt`/`OnDeleteChunk` (`:42`, `:56`), `ContentHandler.Maps` (clear + repopulate) and `ContentHandler.Map` (replace one entry).
- The map list is mutated by `MapExplorerPane.OnNew`/`OnRemove` (`:70-90`) directly against `Catalog.Maps`, and by `ContentHandler` packets.
- `_showAudio`/`_showVisualization` are written from toolbar callbacks (`EditorMapsWindow.axaml.cs:257`, `ToolbarPane.axaml.cs:325`, `:313`, `:321`) and read by the loop thread through the volatile properties.
- `SelectMap` is the single place that re-points the whole editor at a new map (`:352-370`); `MapExplorerPane` raises `MapSelected` on every `ListBox` selection change, so filtering the list (which reassigns `ItemsSource` and forces index 0, `:31-36`) also re-selects a map and re-runs `SelectMap`.

### 11.7 Boundary violations

- Panes call `Shell`-free but renderer-coupled statics: `MapRenderer` reaches into `EditorMapsWindow` for 12 properties (`:52-91`) instead of receiving a read model; `TileRenderer` reads `CryBits.Client.Framework.Entities.Tile.Tile.List` statically (`:53-79`).
- `IguinaEditorPreview` instantiates the production `CryBits.Client.Framework.UI.Entities` entity types (via `LayoutBuilder`) and drives them with a stub input provider, so editor preview and runtime share mutable entity classes — the editor mutates the same objects the runtime would be using in a running client.
- Editor windows take `DefinitionCatalog` (a `CryBits.Definitions` type) and `PackageSender` (an editors-internal type) as public static-method parameters, i.e. the window layer knows the network layer directly rather than through an interface.
- `ToolbarPane` writes application options and calls `OptionsRepository.Write()` from a command handler (`:314`, `:322`), coupling the map toolbar to client-framework persistence.

## 12. Open Questions

1. **`Tile.List` population** — no assignment exists in the repository. Was it meant to be filled from `TileRepository.ReadAll()` at startup? The only reader of `ReadAll` is none; `EditorTilesWindow` and `TileRenderer` assume it is populated. Answering file: a missing call site in `src/CryBits.Editors/Program.cs` or a static constructor in `src/CryBits.Client.Framework/Entities/Tile/Tile.cs`.
2. **Zone authoring** — `SpawnTile` is rendered and cleared but never constructed. Is zone painting intended to be a fourth attribute radio button (`AttributesPane`), or a canvas mode using `ZonesPane.ScrlZone`? `ZonesPane.ScrlZone` and `MapCanvasPane` are the files that would show the intent.
3. **Layer semantics** — `LayersPane` exposes add/remove/reorder for a list that is rebuilt to exactly two `Layer` enum values on every map selection, and `LayersPane.OnLayerOk` never updates `LayerVm.Layer`. Whether more than the two `Layer` values were intended is not answerable from the editors; `src/CryBits.Definitions/Maps/Layer.cs` defines only `Ground`/`Fringe`.
4. **Attribute chunk versioning** — attribute writes do not bump `MapChunk.Version`. Whether the host relies on `Version` for anything other than map replication is not visible here; `src/CryBits.Host/Replication/EventFanout.cs:44` and `ContentSender.MapRevision` are the files that would answer it.
5. **`MapPacket` vs `MapsPacket` on the editor path** — the host's `ContentSender.Map(session, map, editor: true)` is used both for a single-map request and for broadcasts after `WriteMaps` (`ContentService.cs:55`), while the editor's `ContentHandler.Map` just replaces one entry. Whether the editor is expected to merge removed maps is unclear from source.
6. **UI layout multi-screen editing** — `EditorUILayoutViewModel.AddElement/Remove/Reorder` always operate on `Screens[0]` (`:68`, `:77`, `:94`) while the UI offers a screen selector (`EditorUILayoutWindow.axaml:16-21`). Whether editing non-first screens is intended to be unsupported is not stated anywhere; `EditorUILayoutViewModel.cs` is the only file involved.
7. **`IsClientAccess` naming** — `ConnectPacket.IsClientAccess` is `true` for the editors and `false` for the game client (`src/CryBits.Client/Network/Senders/AuthSender.cs:12`), and the host maps it to `editor` (`AuthService.cs:31`). Whether the flag was meant to mean "editor" or something else (e.g. a build channel) is not documented; `src/CryBits.Protocol/Packets/Client/AuthClientPackets.cs:10` is the declaration.
8. **Process exit** — with `ShutdownMode.OnExplicitShutdown` and no `Shutdown()` call, closing the login window stops the loop thread and disconnects but leaves the process alive. Whether an external launcher terminates it is outside this repository's editors project; `Program.cs:51-53` is the only relevant site.
