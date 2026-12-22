# Client UI

## 1. Purpose & Scope

This subsystem owns every user-visible screen of the CryBits client: the login/registration/character-selection flow (`MenuScreen`) and the in-game HUD (chat, inventory, hotbar, equipment, stats, party, shop, trade, tooltips, options). It builds a retained Iguina entity tree from a designer-authored JSON layout, binds SFML/Iguina event handlers to view classes, mirrors replicated world state into view-model objects, and translates user gestures into `CryBits.Simulation.Intents` intents sent to the server.

It is **not** responsible for world simulation, packet framing, or authoritative game state. It also does not own the rendering primitives it calls: item icons, portraits, equipment slots and party bars are drawn through `SpriteBatch` renderers that live in `CryBits.Client.Rendering`, and the UI raster itself is produced by `Iguina.Drivers.Sfml`.

Projects covered: `src/CryBits.Client/UI/**` (screens, views, view-models, chat), plus the UI-support surface it depends on in `src/CryBits.Client.Framework/UI/**`, `src/CryBits.Client.Framework/Persistence/**`, and the layout editor in `src/CryBits.Editors/Forms/UI/**` + `src/CryBits.Editors/Iguina/**`.

## 2. Position in the Architecture

| Direction | Detail |
| --- | --- |
| Runs in | Client process only (`CryBits.Client.Launcher` → `CryBits.Client.Game`). The layout editor and its live Iguina preview run in the editors process (`CryBits.Editors`). |
| References | `Iguina` 1.1.8, `Iguina.Drivers.Sfml` 1.0.0, `SFML.Graphics/Window/System` 3.x, `CryBits.Client.Framework` (layout builder, DTOs, repositories, options, network, audio), `CryBits.Simulation` (World, components, events, intents), `CryBits.Definitions` (catalog, items, shops, globals), `CryBits.Client.Rendering` (SpriteBatch, `ItemIconRenderer`, `EquipmentSlotRenderer`, `PortraitRenderer`), `CryBits.Client.Commands` (chat commands). |
| Referenced by | `CryBits.Client.Game`, `CryBits.Client.Core.GameSession`, `CryBits.Client.Network.Handlers.*` (handlers call `MenuScreen`/`GameScreen`/`Chat` directly), `CryBits.Client.Input.GameInput`, `CryBits.Client.Rendering.RenderPipeline` (calls `UiContext.Draw()`), and `CryBits.Client.Systems.*` (e.g. `AttackSystem` receives `UiContext` to check focus). |
| Cross-project reach | `CryBits.Editors` references `CryBits.Client.Framework.UI.LayoutBuilder`, `...UI.Entities.SlotGrid`, and `...Persistence.Dtos` (see `src/CryBits.Editors/CryBits.Editors.csproj:31-32` and `src/CryBits.Editors/Forms/UI/EditorUILayoutWindow.axaml.cs:5-6`). The editors project therefore links the client's UI construction code against its own Iguina/SFML setup. |
| Runtime processes | Client (`Menu` and `Game` screens), Editors (layout preview only, no input). |

There is no server-side UI: the server only sends packets (`MessagePacket`, `PartyPacket`, `TradePacket`, `TradeOfferPacket`, `ShopOpenPacket`, replication keyframes/deltas) and receives intents.

## 3. Key Concepts & Vocabulary

| Term | Definition | Where defined |
| --- | --- | --- |
| Screen | A named root `PanelElement` inside `Layout.json` (`"Menu"`, `"Game"`). Loading a screen rebuilds the entire widget tree. | `src/CryBits.Client/UI/UiContext.cs:59-81` |
| Registry | `Dictionary<string, Entity>` mapping the designer-assigned element `Name` to the constructed Iguina entity. Views look widgets up by string key. | `src/CryBits.Client/UI/UiContext.cs:24`, filled at `:72-74` |
| View | A class deriving `ViewBase` that binds/unbinds handlers on already-built widgets, and usually polls view-model state in a `PostDraw` callback. | `src/CryBits.Client/UI/ViewBase.cs:3-20` |
| Bind / Unbind | The only lifecycle contract: `Bind()` subscribes Iguina events and `PostDraw` handlers; `Unbind()` must undo every subscription. | `ViewBase.cs:7-20` |
| PostDraw | A single `Action` multicast on `UiContext`, invoked after the UI render texture has been blitted to the window. Used for per-frame polling and for draw calls outside Iguina. | `UiContext.cs:27`, invoked at `src/CryBits.Client/Rendering/RenderPipeline.cs:58` and `src/CryBits.Client/Game.cs:84` |
| ScreenType | `Menu` / `Game` enum used by the render pipeline to decide whether world rendering precedes the UI. | `UiContext.cs:12-16`, read at `RenderPipeline.cs:31` |
| ViewModel | A plain C# object (no base class, no INotifyPropertyChanged) that subscribes to `World.Events` component changes and exposes mutable properties plus intent-sending methods. | `src/CryBits.Client/UI/Game/ViewModels/*.cs` |
| Intent | A MemoryPack-serialized command struct sent through `IntentSender` to the server (e.g. `InventorySwapIntent`, `TradeOfferIntent`). | `src/CryBits.Simulation/Intents/*`, registered in `src/CryBits.Client/Game.cs:118-145` |
| SlotGrid | Custom Iguina `Entity` that renders no children and instead hit-tests a columns×rows lattice, raising slot-index events. | `src/CryBits.Client.Framework/UI/Entities/SlotGrid.cs:7-174` |
| Picture | Empty Iguina `Entity` exposing `OnRenderPicture` + `Render()` so external SFML renderers can draw into its last bounding rect. | `src/CryBits.Client.Framework/UI/Entities/Picture.cs:6-15` |
| LayoutBuilder | Static factory converting `Element` DTOs into Iguina entities and producing the registry. | `src/CryBits.Client.Framework/UI/LayoutBuilder.cs:9-241` |
| `Layout.json` | The serialized `UILayout`; the only source of widget positions, textures, sizes, anchors and names. | path built at `UiContext.cs:63`; DTO at `src/CryBits.Client.Framework/Persistence/Dtos/InterfaceDtos.cs:5-8` |
| Drag ghost | The item icon drawn at mouse+6 px while `GameScreen.HotbarChange`/`InventoryChange` are non-null. | `src/CryBits.Client/UI/Game/Views/DraggableSlotView.cs:20-37` |
| Chat command | Slash-prefixed client-side command (`/party`, `/trade`, `/partyleave`, `/help`) handled before intents are sent. | `src/CryBits.Client/Commands/ChatCommandDispatcher.cs:24-47` |
| Theme | Directory `Data/UI` under `AppContext.BaseDirectory` holding `SystemStyle.json`, `Styles/*.json` and UI textures. | `src/CryBits.Client.Framework/Constants/Directories.cs:17` |

## 4. Directory & File Map

### 4.1 `src/CryBits.Client/UI` (root)

| File | Lines | Responsibility |
| --- | --- | --- |
| `UiContext.cs` | 107 | Owns `UISystem`, the offscreen `RenderTexture`, the entity registry, screen loading/clearing, per-frame update/draw, and the `PostDraw` hook. |
| `ViewBase.cs` | 21 | Abstract view lifecycle (`Bind`/`Unbind`) plus `Track` helper that records unsubscribe actions. |

### 4.2 `src/CryBits.Client/UI/Menu`

| File | Lines | Responsibility |
| --- | --- | --- |
| `MenuScreen.cs` | 99 | Holds the six menu views; exposes `ShowLogin/ShowRegister/ShowOptions/ShowSelectCharacter/ShowCreateCharacter`, loads the `"Menu"` layout, plays menu music. |
| `Views/BackgroundView.cs` | 25 | Binds the single always-present `OptionsButton`. |
| `Views/LoginView.cs` | 74 | Login form; validates connection, saves username, calls `AuthSender.Connect`. |
| `Views/RegisterView.cs` | 66 | Registration form; password-confirmation check, calls `AuthSender.Register`. |
| `Views/OptionsView.cs` | 69 | Menu-side sound/music toggles; persists via `OptionsRepository`; returns to login. |
| `Views/SelectCharacterView.cs` | 129 | Character carousel over an in-memory `TempCharacter[]`; use/delete/create buttons; renders face and sprite via `PortraitRenderer`. |
| `Views/CreateCharacterView.cs` | 175 | Character creation: name, gender radios, class cycling from `DefinitionCatalog.Classes`, texture cycling, face/sprite preview, calls `AccountSender.CreateCharacter`. |

### 4.3 `src/CryBits.Client/UI/Game`

| File | Lines | Responsibility |
| --- | --- | --- |
| `GameScreen.cs` | 146 | Constructs all 19 in-game views with their dependencies, binds/unbinds them, opens the `"Game"` layout, resets panel visibility, seeds checkbox state from `Options`. |
| `Chat.cs` | 105 | Chat scrollback buffer (max 50 lines), input toggle, message routing (global/map/private prefixes), owns `ChatCommandDispatcher`. |

### 4.4 `src/CryBits.Client/UI/Game/ViewModels`

| File | Lines | Responsibility |
| --- | --- | --- |
| `InventoryViewModel.cs` | 75 | Mirrors `InventoryState.Slots` (30 entries) into `InventoryItemViewModel[]`; sends swap/use/drop/sell intents. |
| `HotbarViewModel.cs` | 108 | Mirrors `HotbarState` and resolves each item slot's `Item` definition through `InventoryState`; sends swap/add/use intents. |
| `CharacterViewModel.cs` | 116 | Mirrors `PlayerAppearance`, `LevelComponent`, `AttributesComponent`, `EquipmentState`; sends add-point and equipment-remove intents. |
| `StatsViewModel.cs` | 59 | Mirrors `Vitals` + `LevelComponent` into HP/MP/EXP absolute values and integer percentages. |
| `PartyViewModel.cs` | 65 | Holds `List<PartyMemberViewModel>` populated by `PartyHandler`; updates HP/MP/name by matching network ids through `Func<long, EntityId?>`. |
| `ShopViewModel.cs` | 60 | Holds the currently opened `Shop` definition and its flattened `SoldItems` list; sends buy/sell/close intents. |
| `TradeViewModel.cs` | 110 | Holds `OwnOffer`/`TheirOffer` arrays filled from `TradeOfferPacket`; sends offer/offer-state/leave intents. |

### 4.5 `src/CryBits.Client/UI/Game/Views`

| File | Lines | Responsibility |
| --- | --- | --- |
| `CharacterView.cs` | 124 | Equipment grid + attribute labels/buttons + face portrait; unequip on right-click, add-point buttons. |
| `ChatView.cs` | 76 | Composes chat paragraphs from `Chat.Order` imperatively every frame; creates the messages scrollbar on first draw; drives panel visibility from `UISystem.FocusedEntity`. |
| `DraggableSlotView.cs` | 38 | Draws the dragged item icon at mouse+6 when a drag is active. |
| `DropItemView.cs` | 50 | Amount dialog for dropping a stack; sends `DropItemIntent` directly. |
| `HotbarView.cs` | 104 | Hotbar grid: swap, inventory→hotbar add, clear, use, tooltip; draws icons. |
| `InventoryView.cs` | 136 | Inventory grid: swap drag, right-click sell/drop, double-click use, tooltip with sale price; owns `DragOrigin`. |
| `MapNameView.cs` | 39 | Writes `World.CurrentMap.Name` into a label; red text on `Moral.Dangerous`. |
| `MenusView.cs` | 45 | Three toolbar buttons that toggle `CharacterPanel`/`InventoryPanel`/`OptionsPanel` exclusively. |
| `MetricsView.cs` | 31 | FPS and latency labels, visible only when `Options.ShowMetrics`. |
| `OptionsView.cs` | 84 | In-game sound/music/chat/metrics/party/trade checkboxes; persists to `OptionsRepository`. |
| `PartyInvitationView.cs` | 43 | Accept/decline party invite; sends `PartyAcceptIntent`/`PartyDeclineIntent`. |
| `PartyView.cs` | 35 | Draws party HP/MP bars and names via `SpriteBatch` (no Iguina widgets). |
| `ShopSellView.cs` | 51 | Amount dialog for selling a stack; delegates to `ShopViewModel.Sell`. |
| `ShopView.cs` | 103 | Shop window: name, currency label, sold-item grid, buy on double-click, tooltip with price, exposes `TryGetSalePrice`. |
| `StatsView.cs` | 35 | Writes HP/MP/EXP labels and progress-bar values every frame. |
| `TooltipView.cs` | 93 | Item tooltip: name coloured by rarity, description, potion/equipment stat lines, item icon drawn by `ItemIconRenderer`. |
| `TradeAmountView.cs` | 60 | Amount dialog for offering part of a stack; sends `TradeOfferIntent` directly. |
| `TradeInvitationView.cs` | 43 | Accept/decline trade invite; sends `TradeAcceptIntent`/`TradeDeclineIntent`. |
| `TradeView.cs` | 180 | Trade window: own/their grids, confirm/accept/decline buttons, offer-disable overlay, inventory→offer drag. |

### 4.6 `src/CryBits.Client.Framework` (UI support, in scope)

| File | Lines | Responsibility |
| --- | --- | --- |
| `UI/LayoutBuilder.cs` | 241 | DTO→Iguina factory for 15 element types; anchor/offset/visibility/draggable application; registry construction. |
| `UI/Entities/SlotGrid.cs` | 174 | Slot lattice entity: size recalculation, hit-testing, left/right press, release, 300 ms double-click detection, hover enter/leave, `GetSlotRect`. |
| `UI/Entities/Picture.cs` | 15 | Render-hook entity used for externally drawn portraits and item icons. |
| `Persistence/Dtos/InterfaceDtos.cs` | 138 | `UILayout` + polymorphic `Element` hierarchy with `$type` discriminators. |
| `Persistence/Repositories/InterfaceRepository.cs` | 32 | `System.Text.Json` load/save of `UILayout` (camelCase, indented, ignore defaults). |

### 4.7 `src/CryBits.Editors` (layout authoring)

| File | Lines | Responsibility |
| --- | --- | --- |
| `Forms/UI/EditorUILayoutWindow.axaml.cs` | 162 | Layout editor window: tree of elements, property grid, add-element flyout, 33 ms preview timer. |
| `Forms/UI/EditorUILayoutViewModel.cs` | 131 | Loads/saves `Layout.json`, screen list, add/remove/reorder commands. |
| `Forms/UI/ViewModels/UIElementProperties.cs` | 143 | Shared property model (X/Y/Width/Height/Anchor/Visible/Name) applied to both DTO and live entity. |
| `Forms/UI/ViewModels/SlotGridProperties.cs` | 78 | Slot-grid-specific property model (columns/rows/slot size/spacing) with derived width/height. |
| `Iguina/IguinaEditorPreview.cs` | 55 | Offscreen `UISystem` + `SfmlRenderer` at 800×608 with `StubInputProvider`; blitted into the Avalonia window. |
| `Iguina/StubInputProvider.cs` | 14 | `IInputProvider` that reports no mouse, no wheel, no text, no keyboard. |

### 4.8 Direct dependencies read for this document

| File | Lines | Relevance |
| --- | --- | --- |
| `src/CryBits.Client/Game.cs` | 146 | Constructs `UiContext`, `MenuScreen`, registers handlers, drives `Update`, renders menu UI, starts/ends sessions, registers intent type ids. |
| `src/CryBits.Client/Core/GameSession.cs` | 161 | Constructs all view-models, `Chat`, `GameInput`, `GameScreen`, renderers and packet handlers. |
| `src/CryBits.Client/Rendering/RenderPipeline.cs` | 60 | Draws world then `UiContext.Draw()` then `PostDraw`. |
| `src/CryBits.Client/Input/InputManager.cs` | 88 | Exposes `FocusedEntity`-aware key polling and raw mouse position. |
| `src/CryBits.Client/Input/GameInput.cs` | 49 | Enter → `Chat.Type()`, Numpad 0-9 → `HotbarUseIntent`. |
| `src/CryBits.Client/Replication/ReplicationState.cs` | 25 | Network-id ↔ `EntityId` map used by `PartyViewModel`. |

## 5. Core Types

### 5.1 `CryBits.Client.UI.UiContext` (internal sealed class, `IDisposable`)

```csharp
public RenderTexture Target { get; }
public UISystem UISystem { get; }
public Dictionary<string, Entity> Registry { get; }
public ScreenType CurrentScreen { get; set; }
public Action? PostDraw;

public T Get<T>(string key) where T : Entity;                 // (T)Registry[key]  → throws if missing
public bool TryGet<T>(string key, out T entity) where T : Entity;
public void LoadScreen(string screenName);
public void Clear();
public void Update(float deltaTime);   // UISystem.Update(deltaTime)
public void Draw();                    // Target.Clear(transparent); UISystem.Draw(); Target.Display();
```

Construction (`UiContext.cs:42-57`): validates `Directories.UiTheme`, creates `RenderTexture(width, height)`, loads `Graphics/Fonts/Georgia.ttf` as the default `SFML.Graphics.Font`, creates `SfmlRenderer(Target, themePath, font)` and `SfmlInputProvider(window)`, then `new UISystem(themePath/SystemStyle.json, renderer, input)`.

`LoadScreen` (`:59-81`) re-reads `Layout.json` from disk on every call, finds the first screen whose `Name` matches, `Clear()`s, calls `LayoutBuilder.BuildScreen`, attaches the root panel to `UISystem.Root`, copies the returned registry, and derives `CurrentScreen` from the name.

`Clear()` (`:83-88`) removes the root panel and empties the registry. It does **not** clear `PostDraw`.

### 5.2 `CryBits.Client.UI.ViewBase` (public abstract class)

```csharp
public abstract void Bind();
public virtual void Unbind();                               // runs and clears tracked unsubscribes
protected void Track(Action subscribe, Action unsubscribe);  // subscribe now, record unsubscribe
```

Only `PartyView`, `MapNameView` and `MetricsView` use `Track`; the remaining views override `Unbind` and repeat every unsubscribe by hand.

### 5.3 `CryBits.Client.UI.Menu.MenuScreen` (internal class)

Fields: one instance each of `BackgroundView`, `LoginView`, `RegisterView`, `UI.Menu.Views.OptionsView`, `SelectCharacterView`, `CreateCharacterView`; plus `AudioManager` and `UiContext`.

`Open()` (`MenuScreen.cs:37-48`) stops sounds, plays `Musics.Menu` when enabled, `LoadScreen("Menu")`, binds the background view, calls `ShowLogin()`, sets `CurrentScreen`. Each `ShowX()` calls `CloseAllViews()` then the target view's `Open()`. `Unbind()` unbinds the background view and closes all views.

### 5.4 `CryBits.Client.UI.Game.GameScreen` (internal class)

Holds 19 `readonly` view fields (`GameScreen.cs:16-34`) plus `UiContext`, `Chat`, `GameInput`. Two public drag channels:

```csharp
public short? HotbarChange;
public short? InventoryChange;
```

`Bind()` iterates a **newly allocated** list from the `Views` property (`:77-98`) and calls `Bind()` on each, then `_gameInput.Bind()`. `Unbind()` reverses order: game input first, then views. `Open()` (`:114-131`) loads the `"Game"` layout, binds, `ResetPanels()`, clears chat scrollback, resets the visibility timer, clears the chat input, and copies six `Options` values into the checkboxes. `ResetPanels()` (`:133-145`) hides `CharacterPanel`, `InventoryPanel`, `OptionsPanel`, `ChatPanel`, `Drop`, `PartyInvitation`, `ShopSell`, then closes `TradeView` and `ShopView`.

Note the constructor parameter `TooltipView tooltip` is stored twice: as `InformationView` and passed to other views (`:49`).

### 5.5 `CryBits.Client.UI.Game.Chat` (internal class)

```csharp
public List<Structure> Order = [];
public long VisibilityTimer;
public const byte LinesVisible = 9;
public const short SleepTimer = 10000;
public Chat(IntentSender intentSender, UiContext uiContext);
public void AddText(string message, Color color);
public void Type();
```

`Structure` is a mutable class with `string Text` and `SFML.Graphics.Color Color` (`Chat.cs:32-36`). The constructor builds `ChatCommandDispatcher(AddText)` and registers `PartyInviteCommand`, `PartyLeaveCommand`, `TradeInviteCommand` (`Chat.cs:26-29`).

### 5.6 `CryBits.Client.Framework.UI.Entities.SlotGrid` (public class : `Entity`)

```csharp
public int Columns / Rows / SlotSize / Spacing { get; set; }   // setters call RecalculateSize()
public int TotalSlots => Columns * Rows;
public int? HoveredSlot { get; private set; }

public event Action<int>?  OnSlotLeftDown;
public event Action<int>?  OnSlotLeftUp;
public event Action<int>?  OnSlotRightClick;
public event Action<int>?  OnSlotDoubleClick;
public event Action<int>?  OnSlotHoverEnter;
public event Action?       OnSlotHoverLeave;

public void ResetHover();
public Rectangle GetSlotRect(int slotIndex);
```

`RecalculateSize()` sets the entity size to `columns*slotSize + spacing*(columns-1)` × the row equivalent (`SlotGrid.cs:63-68`). The constructor subscribes to `Events.OnLeftMousePressed`, `OnLeftMouseReleased`, `OnRightMousePressed` and `Events.AfterUpdate` (`:80-83`). Each handler converts the current mouse position to a slot index with `GetSlotIndex`, which rejects positions inside grid padding gaps (`:154-173`).

### 5.7 `CryBits.Client.Framework.UI.LayoutBuilder` (public static class)

```csharp
public static (Panel panel, Dictionary<string, Entity> registry) BuildScreen(UISystem ui, PanelElement screenElement);
```

Private state: `Builders` dictionary of `Type → Func<UISystem, Element, Entity>` for 15 element types (`LayoutBuilder.cs:13-30`) and `DefaultSlotGridTexture = "Textures/TextBox.png"` (`:11`).

`BuildScreen` builds the root panel via `BuildPanel` **without registering it**, then recursively builds each child through `BuildElement` (`:32-42`). `BuildElement` (`:49-70`):

1. resolves the factory by exact DTO type (`:52`);
2. registers `registry[el.Name] = entity` (`:56`) — unnamed elements therefore share the empty-string key;
3. `ApplyAnchor` → `Enum.TryParse<Anchor>` with `TopLeft` fallback (`:44-47`);
4. `entity.Offset.SetPixels(el.X, el.Y)` (`:59`);
5. `entity.Visible = el.Visible` (`:60`);
6. `Enum.TryParse<DraggableMode>` with fallback (`:61-62`);
7. `parent.AddChild(entity)` (Z-order = JSON order);
8. recurses into children **only when the built entity is a `Panel`** (`:65-67`).

### 5.8 `CryBits.Client.Framework.Persistence.Repositories.InterfaceRepository` (public static)

```csharp
public static UILayout Load(string path);                 // returns empty UILayout if file missing
public static void Save(string path, UILayout config);
```

Serializer options: indented, camelCase, `WhenWritingNull | WhenWritingDefault` ignored, case-insensitive read (`InterfaceRepository.cs:10-16`).

### 5.9 `CryBits.Editors.Iguina.IguinaEditorPreview` (internal sealed, `IDisposable`)

Creates a 800×608 `RenderTexture`, an `SfmlRenderer` on it with the same Georgia font and theme directory, and a `UISystem` using `StubInputProvider`. `LoadEntity` removes the previous root and attaches the new one; `Draw` clears black, `UISystem.Draw()`, `Display()` (`IguinaEditorPreview.cs:19-49`). There is no `Update` call, so hover/animation state does not advance in the preview.

## 6. Execution Model / Control Flow

### 6.1 Bootstrap (client process)

```
LauncherApp ctor
 ├ Directories.Create()                 (creates Data/UI etc.)
 ├ OptionsRepository.Read()
 ├ new SpriteBatch()                    (800×608 window, Titlebar|Close, VSync)
 ├ new Game(window, connection)
 │   ├ new UiContext(window.Size.X, window.Size.Y, window)   → RenderTexture + SfmlRenderer + SfmlInputProvider + UISystem
 │   ├ new InputManager(UISystem, window)                    → hooks SFML window events
 │   ├ RegisterIntentTypes()                                 (ids 1..25)
 │   ├ new MenuScreen(...)                                   (constructs 6 views; no widgets yet)
 │   ├ PacketDispatcher.Register(AuthHandler, AccountHandler, ContentHandler)
 │   └ _menuScreen.Open()                                    → LoadScreen("Menu") + ShowLogin()
 └ _connection.Start(onDisconnected: () => _game.EndSession())
```

Citations: `src/CryBits.Client.Launcher/LauncherApp.cs:26-50`, `src/CryBits.Client/Game.cs:32-55`, `src/CryBits.Client/Rendering/SpriteBatch.cs:28-37`.

### 6.2 Frame loop

```
Connection.Poll()
RenderWindow.DispatchEvents()
Game.Update(dt):
    InputManager.BeginFrame()          → clears per-frame pressed/released sets
    UiContext.Update(dt)               → UISystem.Update(dt)  (layout pass, hover, click, AfterUpdate events)
    GameSession.Scheduler.Update(...)  (game only)
Game.Render(window):
    session != null → session.RenderPipeline.Present()
    session == null → window.Clear(black); SetView(DefaultView); UiContext.Draw(); blit Target; PostDraw(); Display()
```

Citations: `LauncherApp.cs:62-83`, `Game.cs:57-87`.

Session render path (`RenderPipeline.cs:18-59`):

```
window.Clear(black)
InGame():  if CurrentScreen == Game → camera.BeginWorldDraw(); panorama; Ground layer; ground renderers;
           Fringe layer; fringe renderers
DrawUI():  camera.BeginUIDraw() (DefaultView);
           UiContext.Draw();               // clear Target to transparent, UISystem.Draw(), Target.Display()
           draw Target.Texture as a Sprite at window origin;
           UiContext.PostDraw?.Invoke()
window.Display()
```

`PostDraw` therefore runs **after** the UI raster is on screen, which is why views read `Entity.LastBoundingRect` (computed during this frame's layout) and then draw icons/portraits straight onto the window with `SpriteBatch`. Icons are consequently drawn on top of the UI and are not clipped by any Iguina panel.

### 6.3 Menu ↔ Game switching

```
Menu → Game:  AccountHandler.JoinGame → Game.OpenSessionScreen()
                 _menuScreen.Unbind()        (background unbound, all menu views Closed)
                 GameSession.OpenScreen() → GameScreen.Open()
                     UiContext.LoadScreen("Game")   → Clear(); BuildScreen; Registry refilled
                     Bind()                          (19 views + GameInput)
                     ResetPanels(); chat cleared; Options → checkboxes

Game → Menu:  connection.onDisconnected → Game.EndSession()
                 GameSession.Dispose()       (unregister handlers, Screen.Unbind(), World.Clear())
                 _menuScreen.Open()          (LoadScreen("Menu"), ShowLogin)
```

There is **no navigation stack, no router, no shared navigation context**. `MenuScreen` is a fixed set of six view instances with explicit `ShowX()` methods; `GameScreen` shows panels by flipping `Panel.Visible`. The only screen-level state machine is `UiContext.CurrentScreen` (used solely to gate world rendering).

State that survives a switch:

| State | Survives? | Evidence |
| --- | --- | --- |
| `UISystem`, render target, renderer, input provider | Yes (same `UiContext` instance for the process lifetime) | `Game.cs:38` |
| Widget tree, registry | No — rebuilt from `Layout.json` | `UiContext.cs:67-74` |
| `Options.Instance` | Yes (singleton, file-backed) | `OptionsView.cs:29-31`, `OptionsRepository` |
| `DefinitionCatalog`, `Connection`, `AudioManager` | Yes (owned by `Game`) | `Game.cs:23-25` |
| View-models, `World`, `Chat` scrollback, party/trade/shop state | No — created per `GameSession`, abandoned on dispose | `GameSession.cs:62-89`, `:148-160` |
| Character-select `TempCharacter[]`, `_currentCharacter` | No — reset on each `Open` | `SelectCharacterView.cs:32-38` |
| Menu → Game return point | No — `Game.EndSession` always reopens Login | `Game.cs:105-111` |
| `UiContext.PostDraw` subscriptions | Only if the view unbound; `Clear()` does not reset it | `UiContext.cs:83-88` |

### 6.4 View bind/unbind lifecycle

Game screen: every view is bound in `GameScreen.Bind()`; each `Bind` adds Iguina event handlers and usually one or more `PostDraw` delegates. `Unbind` mirrors them.

Menu screen: `BackgroundView` is bound for the lifetime of the menu screen (`MenuScreen.Open` → `Unbind`), while the other five views bind only inside `Open()` and unbind in `Close()`; `MenuScreen.ShowX()` closes all views first, so exactly one panel view is bound at a time.

Because `PostDraw` is a plain delegate field with no per-view identity, a missing `Unbind` leaves a handler pointing at a view whose widgets may have been destroyed by `Clear()`.

### 6.5 Chat input flow

```
KeyReleased(Enter) → GameInput.OnKeyReleased → Chat.Type()          [GameInput.cs:29]
Chat.Type():
    lookup "ChatPanel", "ChatInput" (bail if absent)
    toggle panel.Visible
    if now visible → set VisibilityTimer; UISystem.FocusedEntity = input; return
    else → FocusedEntity = null; take input.Value; if length < 3 → clear, return
    clear input; if ChatCommandDispatcher.TryDispatch(message) → done
    else SendMessage(message)
SendMessage():
    '\'' prefix → ChatMessageIntent(Message.Global, text after quote, no addressee)
    '!'  prefix → split; ChatMessageIntent(Message.Private, content, first token as addressee)
    default     → ChatMessageIntent(Message.Map, whole text)
```

`ChatView` overrides the panel visibility every frame: `Panel.Visible = (UISystem.FocusedEntity == MessageTextInput)` and shows the hint paragraph otherwise (`ChatView.cs:34-40`). Incoming messages arrive via `ChatHandler.Message` → `Chat.AddText` and are rendered by `ChatView.OnPostDraw`, which synchronises a list of `Paragraph` entities with `Chat.Order` (append new lines, remove surplus, scroll to bottom when a new last line appears).

`InputManager.IsKeyPressed/IsScancodePressed/WasKeyReleased` all return `false` when `UISystem.FocusedEntity != null` (`InputManager.cs:59-81`), so gameplay keys are suppressed while a text field is focused. `GameInput.UseHotbar` repeats the same guard (`GameInput.cs:45`).

### 6.6 Screen-space hit testing and drag-and-drop

`SlotGrid` handles `Events.OnLeftMousePressed` on itself — Iguina dispatches the press to the entity under the pointer — and converts the pointer position into a slot index with `GetSlotIndex`. Two different "drag" mechanisms coexist:

1. **Grid-local drag** (`HotbarView._hotbarDragOrigin`, `InventoryView.DragOrigin`) — set on left-down, consumed on left-up of another grid.
2. **Global ghost channel** (`GameScreen.HotbarChange`, `GameScreen.InventoryChange`) — read by `DraggableSlotView` to draw the icon at `mouse + (6,6)`.

State machine (inventory ↔ hotbar ↔ trade):

```
                 left-down on non-empty inventory slot
   idle ────────────────────────────────────────────────► inventoryDrag(slot)
     ▲                                                      │  DragOrigin=slot; InventoryChange=slot
     │ left-up on inventory slot                            │
     │   InventoryViewModel.Swap(DragOrigin, slot)          │  left-up on hotbar slot
     │   InventoryChange=null                               │   HotbarViewModel.AddItem(hotbarSlot, DragOrigin)
     │                                                      │   InventoryChange=null (by HotbarView)
     │                                                      ▼
     │                                                   idle
     │ left-up on trade "own" slot
     │   amount == 1  → TradeViewModel.OfferItem(tradeSlot, invSlot, 1)
     │   amount  > 1  → TradeAmountView.Open(tradeSlot, invSlot)
     │                    → TradeOfferIntent(..., amount)
     ▼
   idle      (DragOrigin is NOT cleared by HotbarView/TradeView; only InventoryView.OnSlotLeftUp clears it)

                 left-down on occupied hotbar slot (Slot > 0)
   idle ────────────────────────────────────────────────► hotbarDrag(slot)
                                                             HotbarChange=slot
   left-up on hotbar slot → HotbarViewModel.Swap(a, b); HotbarChange=null
   right-click on hotbar slot → HotbarViewModel.Remove(slot)   (HotbarAddIntent with type None, slot 0)
   double-click on hotbar slot → HotbarViewModel.Use(slot)
```

Citations: `InventoryView.cs:47-65`, `HotbarView.cs:43-64`, `TradeView.cs:105-123`, `TradeAmountView.cs:44-54`, `DraggableSlotView.cs:20-37`.

Double-click is detected inside `SlotGrid.OnLeftMousePressed`: if two presses land on the same grid within 300 ms, `OnSlotDoubleClick` fires **instead of** `OnSlotLeftDown` for the second press (`SlotGrid.cs:92-102`). The first press of the pair has already produced a left-down + left-up pair, so a double-click on inventory also issues one self-swap (`InventorySwapIntent(slot, slot)`).

Right-click semantics by grid:

| Grid | Right-click behaviour |
| --- | --- |
| Inventory | If `Shop` panel visible → `ShopSellIntent` (with `ShopSellView` dialog when amount > 1); else if `Trade` panel not visible → `DropItemIntent` (with `DropItemView` dialog when amount > 1). Items with `Bind == BindOn.Pickup` are skipped. |
| Hotbar | Clears the slot (`HotbarAddIntent(slot, SlotType.None, 0)`). |
| Equipment | `EquipmentRemoveIntent` unless the item has `Bind == BindOn.Equip`. |
| Trade (own) | `TradeOfferIntent(slot, 0, 0)` (removes the offer line). |
| Shop | No right-click handler. |
| Trade (theirs) | No handlers at all. |

### 6.7 Screen transitions triggered from packet handlers

| Packet | Handler | UI effect |
| --- | --- | --- |
| `AlertPacket` | `AuthHandler.Alert` | `UISystem.MessageBoxes.ShowInfoMessageBox("Server", message)` |
| `ConnectPacket` | `AuthHandler.Connect` | clears `catalog.Classes`; `MenuScreen.ShowSelectCharacter([])` |
| `CharactersPacket` | `AccountHandler.Characters` | maps to `TempCharacter[]`; `ShowSelectCharacter` |
| `CreateCharacterPacket` | `AccountHandler.CreateCharacter` | `ShowCreateCharacter` |
| `ClassesPacket` | `ContentHandler.Classes` | replaces `catalog.Classes`; `MenuScreen.UpdateClassLabels` |
| `JoinPacket` | `AccountHandler.Join` | `Game.StartSession(playerId)` |
| `JoinGamePacket` | `AccountHandler.JoinGame` | `Game.OpenSessionScreen()` |
| `MessagePacket` | `ChatHandler.Message` | `Chat.AddText` |
| `PartyPacket` | `PartyHandler.Party` | replaces `PartyViewModel.Members` |
| `PartyInvitationPacket` | `PartyHandler.PartyInvitation` | auto-declines when `Options.Party == false`, else `PartyInvitationView.Show` |
| `TradePacket` | `TradeHandler.Trade` | `TradeView.Open(packet.State)` |
| `TradeInvitationPacket` | `TradeHandler.TradeInvitation` | auto-declines when `Options.Trade == false`, else `TradeInvitationView.Show` |
| `TradeStatePacket` | `TradeHandler.TradeState` | `TradeView.SetStatus((TradeStatus)packet.State)` |
| `TradeOfferPacket` | `TradeHandler.TradeOffer` | `TradeViewModel.UpdateOwnOffer` / `UpdateTheirOffer` |
| `ShopOpenPacket` | `ShopHandler.ShopOpen` | resolves `catalog.Shops.Get(id)`; `ShopView.Open(shop)` or `Close()` |
| `KeyframePacket`/`DeltaPacket` | `ReplicationHandler` | `SnapshotApplier.Apply` → `World.Set` per component |

## 7. Data Model

### 7.1 Layout DTOs (`InterfaceDtos.cs`)

`UILayout` has one member: `List<PanelElement> Screens` (`:7`). `Element` is abstract with `[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]` and 15 `[JsonDerivedType]` registrations (`:10-25`).

`Element` base fields (`:26-37`):

| Field | Type | Default | Runtime effect |
| --- | --- | --- | --- |
| `Name` | string | `""` | registry key |
| `X`, `Y` | int | 0 | `Offset.SetPixels` |
| `Width`, `Height` | int | 0 | `Size.SetPixels` (per-widget interpretation, see 7.2) |
| `Visible` | bool | `true` | `Entity.Visible` at build |
| `Anchor` | string | `"TopLeft"` | parsed into `Iguina.Defs.Anchor` |
| `DraggableMode` | string | `"NotDraggable"` | parsed into `DraggableMode` |
| `Children` | `List<Element>` | `[]` | built only if parent entity is a `Panel` |

Per-type extras: `PanelElement.Texture`; `LabelElement.Text`/`MaxWidth`; `TitleElement.Text`; `ParagraphElement.Text`/`EnableStyleCommands`; `ButtonElement.Texture`/`Checked`/`ToggleCheckOnClick`/`ExclusiveSelection`/`CanClickToUncheck`; `CheckboxElement.Text`/`Checked`/`ExclusiveSelection`; `RadioButtonElement.Text`/`Checked`; `TextInputElement.PlaceholderText`/`MaxLength`/`Masked`; `NumericInputElement.DefaultValue`/`AcceptsDecimal`/`MinValue`/`MaxValue`/`ButtonsStepSize`; `ProgressBarElement.MinValue`/`MaxValue`/`Value`; `SliderElement.MinValue`/`MaxValue`/`Value`/`StepsCount`/`Orientation`/`MouseWheelStep`/`FlippedDirection`; `PictureElement` (no extras); `SlotGridElement.Columns`/`Rows`/`SlotSize`/`Spacing`; `ListBoxElement.Items`/`SelectedIndex`/`AllowDeselect`; `DropDownElement` derives from `ListBoxElement`.

Because `DefaultIgnoreCondition = WhenWritingDefault`, any property left at its default is omitted from the file; `Checked = false`, `Visible = false`, `X = 0` etc. are not serialized.

Representative serialized shape (field names camelCased by the repository):

```json
{
  "screens": [
    {
      "name": "Game",
      "width": 800,
      "height": 608,
      "children": [
        { "$type": "Panel", "name": "InventoryPanel", "x": 6, "y": 300, "width": 190, "height": 200,
          "texture": "Textures/Panel.png",
          "children": [
            { "$type": "SlotGrid", "name": "InventoryGrid", "x": 4, "y": 20,
              "columns": 5, "rows": 6, "slotSize": 32, "spacing": 1 }
          ] }
      ]
    }
  ]
}
```

(The concrete values are not in the repository — see §8.4.)

### 7.2 Units, anchoring, scaling

* All serialized geometry is **integer pixels**, applied through `SetPixels` (`LayoutBuilder.cs:59`, `:83`, `:95`, `:105`, `:168`, `:175`, `:201`, `:224`, `:234`). There are no normalized/percentage fields in the DTO.
* `SlotGrid` ignores `Width`/`Height` from the DTO: `BuildSlotGrid` never applies them, and `RecalculateSize()` overwrites the size from `columns/rows/slotSize/spacing` (`LayoutBuilder.cs:205-218`, `SlotGrid.cs:63-68`). `SlotGridProperties.Width/Height` are `[Browsable(false)]` derived values (`SlotGridProperties.cs:15-17`).
* `Label` applies `Width` only when `MaxWidth > 0`, and pairs it with a fixed height of 20 px plus word-wrap (`LayoutBuilder.cs:141-151`).
* `Button` does not use DTO text: `BuildButton` clears `Paragraph.Text` so the caption comes from the texture icon (`:84`). `PanelElement` has no text field at all.
* Anchoring is delegated to Iguina: `entity.Anchor = Anchor.<value>` (`:44-46`); resolution against parent/root size happens inside `UISystem.Update`. Unknown anchor strings silently become `TopLeft`.
* Scaling: none. The window is created at the fixed `Globals.ScreenWidth × ScreenHeight` = 800×608 with `Styles.Titlebar | Styles.Close` and no resize handler (`SpriteBatch.cs:30-36`); `UiContext` allocates its `RenderTexture` once at that size (`Game.cs:38`) and blits it 1:1 at the window origin (`RenderPipeline.cs:51-56`). The editor preview uses the same 800×608 and additionally hardcodes those numbers when converting entity offsets back to pixels (`UIElementProperties.cs:82-127`).

### 7.3 Persistence path

```
Designer edits  →  Layout.json  →  UiContext.LoadScreen  →  LayoutBuilder  →  registry  →  ViewBase views
```

Concrete locations:

* Runtime path: `Path.Combine(Directories.UiTheme.FullName, "Layout.json")` = `<AppContext.BaseDirectory>/Data/UI/Layout.json` (`UiContext.cs:63`, `Directories.cs:9,17`).
* Editor path: same directory, used both by `EditorUILayoutViewModel.Load(themeDir)` (`EditorUILayoutViewModel.cs:42-47`) and `Save` (`:104-109`).
* Editor entry point: `EditorUILayoutWindow` resolves the theme dir with `Directory.Exists(Directories.UiTheme.FullName)` (`EditorUILayoutWindow.axaml.cs:59-60`), loads the layout, and rebuilds the preview on a 33 ms `DispatcherTimer` tick (`:45-47`, `:62-66`).
* Selecting a screen in the editor calls `LayoutBuilder.BuildScreen(_preview.UISystem, screen)` and attaches the result to the preview (`:68-87`). The element tree in the left panel is built from the DTO list, matching DTO names to registry entities (`:94-103`). Selecting a node creates a property view-model that mutates **both** the DTO and the live entity (`UIElementProperties.cs:49-57`, `:80-128`); structural edits (add/remove/move) mutate only the DTO and force a full rebuild (`EditorUILayoutViewModel.cs:65-99`).
* Structural edits are applied to `_currentLayout.Screens.FirstOrDefault()` (`EditorUILayoutViewModel.cs:68`, `:77`, `:94`), i.e. the first screen, while the preview renders the screen selected by name.
* `Save` serialises the whole `UILayout` back to the same file (`InterfaceRepository.Save`).

No `Layout.json` exists in the repository or in the examined build output (`Build/Client and Editors/net11.0/.../Data/UI/` contains only `SystemStyle.json` and `Styles/`). When the file is absent, `InterfaceRepository.Load` returns an empty `UILayout`, `LoadScreen` finds no matching screen and returns without clearing or building anything (`UiContext.cs:63-65`).

### 7.4 Widget-tree data shapes

| Object | Shape | Lifetime |
| --- | --- | --- |
| `UISystem.Root` | one child: the current screen root `Panel` | replaced on every `LoadScreen` |
| `UiContext.Registry` | `string → Entity`, name-keyed, flat (hierarchy not represented) | cleared on `Clear()` |
| `Chat.Order` | `List<Chat.Structure>` capped at 50 entries, oldest removed | per `GameSession` |
| `ChatView._messageParagraphs` | `List<Paragraph>` mirroring `Chat.Order`; paragraph width fixed at 330 px | per bound `ChatView` |
| VM slot arrays | `InventoryItemViewModel[30]`, `HotbarItemViewModel[10]`, `CharacterEquipmentItemViewModel[Equipment.Count]`, `TradeOfferItemViewModel[30]` ×2 | per `GameSession` |
| `GameScreen.HotbarChange` / `InventoryChange` | `short?` drag ghost selectors | per `GameScreen` |

### 7.5 Configuration values that are persisted through the UI

`Options` (`src/CryBits.Client.Framework/Options.cs:3-19`) is a mutable singleton (`Options.Instance`) with `SaveUsername`, `Username`, `Sounds`, `Musics`, `Chat`, `ShowMetrics`, `Party`, `Trade`, `PreMapGrid`, `PreMapView`, `PreMapAudio`. UI writes go through `OptionsRepository.Write()` (`Menu/Views/LoginView.cs:52`, `Menu/Views/OptionsView.cs:50,56`, `Game/Views/OptionsView.cs:44,50,63,70,76,82`); file is `Data/Options.json` (`Directories.cs:16`).

## 8. Contracts & Boundaries

### 8.1 Public surface other code depends on

| Member | Visibility | Consumers |
| --- | --- | --- |
| `UiContext.UISystem` | public property (internal class) | `Chat.Type`, `ChatView`, `ShopSellView`, `DropItemView`, `TradeAmountView`, `AuthHandler`, `InputManager`, `AttackSystem` |
| `UiContext.Registry` | public property | `MenusView`, `InventoryView`, `HotbarView`, `GameScreen.ResetPanels`, `Chat`/`ChatView` |
| `UiContext.PostDraw` | public field | every polling view |
| `UiContext.CurrentScreen` | public property | `RenderPipeline.InGame` |
| `UiContext.Get<T>` / `TryGet<T>` | public method | all views |
| `ViewBase.Bind` / `Unbind` / `Track` | public | screens |
| `SlotGrid.*` events, `TotalSlots`, `GetSlotRect`, `ResetHover`, `Columns/Rows/SlotSize/Spacing` | public | 6 in-game views, editor properties |
| `Picture.OnRenderPicture` / `Render` | public | `SelectCharacterView`, `CreateCharacterView`, `CharacterView`, `TooltipView` |
| `LayoutBuilder.BuildScreen` | public static | `UiContext`, `EditorUILayoutWindow` |
| `InterfaceRepository.Load/Save`, `UILayout`, `Element` hierarchy | public | client runtime + editors |
| `Picture`/`SlotGrid` derive from `Iguina.Entities.Entity` | public inheritance | exposes Iguina types in public signatures |

`GameScreen` and `MenuScreen` are `internal`, so packet handlers inside `CryBits.Client` can reach views directly (`TradeHandler`, `PartyHandler`, `ShopHandler`, `AccountHandler`) — but `CryBits.Client.Framework` cannot.

### 8.2 Implicit contracts

* **Registry key contract.** Views hardcode widget names; the layout designer must keep those names stable. `Get<T>` casts the entity and does not validate the type (`UiContext.cs:29`); a renamed element throws `KeyNotFoundException`, a retyped element throws `InvalidCastException`. `TryGet` is used only in `Chat.Type` and `GameScreen.ResetPanels`.
* **`PostDraw` contract.** Handlers must tolerate widgets whose `LastBoundingRect` is from the current layout pass, and must unsubscribe in `Unbind`.
* **Drag contract.** `InventoryView.DragOrigin` is the cross-grid source-of-truth read by `HotbarView` and `TradeView`; only `InventoryView.OnSlotLeftUp` clears it (`InventoryView.cs:56-65`).
* **`GameScreen.HotbarChange`/`InventoryChange`** are the only channel the ghost renderer reads; both must be null when no drag is active.

### 8.3 Boundary observations

* `CryBits.Client.Framework` (a "framework" library) publicly exposes Iguina and SFML types: `LayoutBuilder.BuildScreen(UISystem, PanelElement)`, `SlotGrid : Iguina.Entities.Entity`, `Picture : Entity`, and `UiContext` holds `SFML.Graphics.RenderTexture`. `CryBits.Client.Framework/CryBits.Client.Framework.csproj:12` references `Iguina`; SFML arrives transitively through the driver package.
* `Chat` and `ChatCommandDispatcher`/`IChatCommand` take `SFML.Graphics.Color` in their signatures (`Chat.cs:35,45`, `IChatCommand` implementations, `ChatHandler.cs:16`).
* `ChatHandler` converts the packet's ARGB int into `System.Drawing.Color`, then into `SFML.Graphics.Color` (`ChatHandler.cs:15-16`), while `Iguina.Defs.Color` is used elsewhere for the same concept (`ChatView.cs:60-61`, `TooltipView.cs:7`). Three colour types coexist in the UI layer.
* The editors project reaches into `CryBits.Client.Framework` UI/DTO/persistence namespaces, so the layout DTO is a shared contract between the two applications.
* No `InternalsVisibleTo` is required for the editors because the shared types are public.

### 8.4 View → ViewModel → intent map

All widgets are resolved from the registry by name; "none" means the view holds no view-model and keeps its own local fields or reads a screen-owned object (`Chat`, `World`, `Options.Instance`).

| View | ViewModel | Intents / side effects sent | Displayed state source |
| --- | --- | --- | --- |
| `CharacterView` | `CharacterViewModel` | `AddPointIntent(attr)` ×5 buttons, `EquipmentRemoveIntent(slot)` | VM `Name/Level/Points/Strength..Vitality/TextureNum/Equipment[]` ← `PlayerAppearance`, `LevelComponent`, `AttributesComponent`, `EquipmentState` |
| `ChatView` | none (uses `Chat`) | none (chat sends via `Chat.Type`) | `Chat.Order` |
| `DraggableSlotView` | none (`InventoryViewModel`/`HotbarViewModel` reads) | none | `GameScreen.HotbarChange`/`InventoryChange` indices |
| `DropItemView` | none | `DropItemIntent(slot, amount)` | local `_inventorySlot` + `NumericInput` |
| `HotbarView` | `HotbarViewModel` | `HotbarSwapIntent`, `HotbarAddIntent`, `HotbarUseIntent` | VM `Slots[]` ← `HotbarState` + `InventoryState` |
| `InventoryView` | `InventoryViewModel` | `InventorySwapIntent`, `InventoryUseIntent`, `DropItemIntent`, `ShopSellIntent` | VM `Slots[]` ← `InventoryState` |
| `MapNameView` | none | none | `World.CurrentMap.Name` / `Moral` |
| `MenusView` | none | none (toggles `Panel.Visible` in registry) | registry panels |
| `MetricsView` | none | none | `Func<short> getFps` (`Game.Fps`), `Connection.Latency`, `Options.ShowMetrics` |
| `OptionsView` (game) | none | `OptionsRepository.Write()`, `AudioManager` calls | `Options.Instance` |
| `PartyInvitationView` | none | `PartyAcceptIntent`, `PartyDeclineIntent` | `PartyInvitationPacket.PlayerInvitation` |
| `PartyView` | `PartyViewModel` | none | VM `Members` ← `PartyPacket` + `Vitals`/`PlayerAppearance` |
| `ShopSellView` | `ShopViewModel` | `ShopSellIntent` | local `_inventorySlot` |
| `ShopView` | `ShopViewModel` | `ShopBuyIntent`, `ShopCloseIntent` | `ShopViewModel.OpenedShop`/`SoldItems` ← `catalog.Shops` (definition data) |
| `StatsView` | `StatsViewModel` | none | VM ← `Vitals`, `LevelComponent` |
| `TooltipView` | none | none | `Show(item, pos, contextLine)` argument + item definition fields |
| `TradeAmountView` | none | `TradeOfferIntent(tradeSlot, invSlot, amount)` | local `_ownSlot`/`_inventorySlot` |
| `TradeInvitationView` | none | `TradeAcceptIntent`, `TradeDeclineIntent` | `TradeInvitationPacket.PlayerInvitation` |
| `TradeView` | `TradeViewModel` | `TradeOfferIntent`, `TradeOfferStateIntent(Accepted/Declined/Confirmed)`, `TradeLeaveIntent` | VM `OwnOffer`/`TheirOffer` ← `TradeOfferPacket`; button visibility from `TradeView.Open/SetStatus` |
| `BackgroundView` (menu) | none | `Connection.Disconnect()` + `ShowOptions()` | none |
| `LoginView` (menu) | none | `AuthSender.Connect`, `Connection.TryConnect`, `OptionsRepository.Write` | `Options.Instance` |
| `RegisterView` (menu) | none | `AuthSender.Register` | local text inputs |
| `OptionsView` (menu) | none | `OptionsRepository.Write`, audio start/stop | `Options.Instance` |
| `SelectCharacterView` (menu) | none | `AccountSender.CharacterUse/CharacterDelete/CharacterCreate` | local `TempCharacter[]` from `CharactersPacket` |
| `CreateCharacterView` (menu) | none | `AccountSender.CreateCharacter(name, isMale, classId, textureNum)` | `DefinitionCatalog.Classes` + local `_currentClass`/`_currentTexture` |

### 8.5 Data-binding paths (inventory, trade, party, stats, shop)

**Inventory update**

```
KeyframePacket/DeltaPacket
 → ReplicationHandler.Handle                       (Network/Handlers/ReplicationHandler.cs:9-13)
 → SnapshotApplier.Apply → ApplyComponents         (Replication/SnapshotApplier.cs:89-99)
 → world.Set(localId, InventoryState)              (SnapshotApplier.cs:156; World.Entity.cs:43-56)
 → WorldEvents.Raise(ComponentAction.Changed)      (WorldEvents.cs:43-52, 90-92)
 → InventoryViewModel.OnInventoryChanged           (ViewModels/InventoryViewModel.cs:41-52)
      copies ItemId/Amount and resolves Item via catalog.Items.Get
 → InventoryView.OnPostDraw                        (Views/InventoryView.cs:122-135)
      Grid.GetSlotRect(i) → ItemIconRenderer.DrawItem(item, amount, rect)
```

**Trade update**

```
TradeOfferPacket → TradeHandler.TradeOffer                     (Handlers/TradeHandler.cs:38-45)
 → TradeViewModel.UpdateOwnOffer / UpdateTheirOffer             (ViewModels/TradeViewModel.cs:75-103)
      (allocates new TradeOfferItemViewModel per slot; Definition from catalog.Items.Get)
 → TradeView.OnPostDraw over OwnGrid/TheirGrid                   (Views/TradeView.cs:154-179)
TradePacket → TradeHandler.Trade → TradeView.Open(packet.State)  (opens/closes panel, resets offers)
TradeStatePacket → TradeView.SetStatus → button visibility       (Views/TradeView.cs:59-75)
```

**Party update**

```
PartyPacket → PartyHandler.Party                    (Handlers/PartyHandler.cs:13-26)
 → PartyViewModel.Members = new List<PartyMemberViewModel>   (only Id populated)
 → Vitals change → PartyViewModel.OnVitalsChanged            (ViewModels/PartyViewModel.cs:36-47)
      matches member by _lookup(member.Id) == evt.Entity      (_lookup = ReplicationState.GetNetworkEntity)
 → PlayerAppearance change → OnAppearanceChanged             (:49-58)
 → PartyView.OnPostDraw draws bars/names                     (Views/PartyView.cs:17-34)
```

**Stats update**

```
Vitals / LevelComponent replication → World.Set → ComponentChanged
 → StatsViewModel.OnVitalsChanged / OnLevelChanged    (ViewModels/StatsViewModel.cs:35-52)
      absolute values + integer percentages
 → StatsView.OnPostDraw                                (Views/StatsView.cs:25-34)
      HpBar.ValueSafe = HpPercent; HpValueLabel.Text = $"HP: {Hp}/{MaxHp}" …
```

**Shop open**

```
ShopOpenPacket → ShopHandler.ShopOpen                                (Handlers/ShopHandler.cs:11-17)
 → catalog.Shops.Get(packet.Id)                                       (client-side definitions only)
 → ShopView.Open(shop)                                                (Views/ShopView.cs:32-40)
      → ShopViewModel.Open(shop) builds SoldItems from shop.Sold       (ViewModels/ShopViewModel.cs:30-41)
      → NameLabel.Text / CurrencyLabel.Text from VM; Panel.Visible = true; Bind()
 → ShopView.OnPostDraw draws sold-item icons (amount + price tooltip)  (Views/ShopView.cs:90-102)
ShopClose (button) → ShopViewModel.Close() → ShopCloseIntent + local clear  (ViewModels/ShopViewModel.cs:43-48)
```

## 9. Configuration & Tunables

| Setting | Location | Default | Effect |
| --- | --- | --- | --- |
| Theme directory | `Directories.UiTheme` (`Directories.cs:17`) | `<BaseDir>/Data/UI` | root for `SystemStyle.json`, `Styles/`, textures and `Layout.json`; `UiContext` throws `DirectoryNotFoundException` if absent (`UiContext.cs:45-46`) |
| System style | `Path.Combine(themePath, "SystemStyle.json")` (`UiContext.cs:54`) | file in theme dir | Iguina theme (`ThemeIdentifier` `"CryBits Menu UI"`, `DefaultTexture` `"Textures/TextBox.png"`, `TextScale`/`TextureScale`/`CursorScale` 1, `TimeToLockInteractiveState` 0.1) |
| Default font | `<BaseDir>/Graphics/Fonts/Georgia.ttf` (`UiContext.cs:50`) | Georgia | passed to `SfmlRenderer` as the fallback font |
| Screen resolution | `Globals.ScreenWidth/Height` (`Globals.cs:30,32`) | 800 × 608 | window size, UI render-target size, editor preview size |
| Layout file | `UiContext.cs:63` | `Data/UI/Layout.json` | screen definitions |
| Slot-grid placeholder texture | `LayoutBuilder.cs:11` | `Textures/TextBox.png` | 1×1 stretched fill behind every `SlotGrid` |
| Inventory capacity | `Globals.MaxInventory` (`Globals.cs:12`) | 30 | VM array size; also used as trade-offer array size |
| Hotbar capacity | `Globals.MaxHotbar` (`Globals.cs:14`) | 10 | VM array size; `GameInput` maps Numpad 0-9 |
| Chat scrollback | `Chat.MaxLines` (`Chat.cs:19`) | 50 | oldest line evicted |
| Chat visible lines | `Chat.LinesVisible` (`Chat.cs:18`) | 9 | declared but never read |
| Chat hide delay | `Chat.SleepTimer` (`Chat.cs:20`) | 10000 ms | assigned to `VisibilityTimer` only |
| Chat message min length | `Chat.Type` (`Chat.cs:69`) | 3 | shorter input is discarded |
| Chat paragraph width | `ChatView.cs:59` | 330 px | wrap width per message |
| Double-click window | `SlotGrid.cs:93` | 300 ms | per-grid, not per-slot |
| Drag ghost offset | `DraggableSlotView.cs:23-24` | +6 px, +6 px | icon follows cursor |
| Tooltip offsets | `InventoryView.cs:119`, `HotbarView.cs:89`, `ShopView.cs:86`, `CharacterView.cs:81`, `TooltipView.cs:35-38` | e.g. `panel.X-186`, `panel.Y+3`; internal label offsets 41/6, 82/20, 9/21, 10/90 | fixed pixel placement |
| Rarity colours | `TooltipView.cs:41-48` | 0xCCFF99 / 0x6699FF / 0x9900CC / 0xFFFF4D / 0xFFFFFF | tooltip title colour |
| Party bar geometry | `PartyView.cs:22-32` | x=10, y=92/99 + 27·i, width 82, height 8, name y=79 + 27·i | unanchored hardcoded positions |
| Editor preview size | `EditorUILayoutWindow.axaml.cs:39` | 800 × 608 | preview resolution |
| Editor preview refresh | `EditorUILayoutWindow.axaml.cs:45` | 33 ms | `DispatcherTimer` |
| Editor unit reference | `UIElementProperties.cs:82-127` | 800 / 608 | converts `Offset`/`Size` to pixels |
| Intent type ids | `Game.cs:118-145` | 1–25 | serialization ids for every intent the UI sends |

## 10. Extension Points

### 10.1 Add a new Iguina widget type to the layout system

1. Add a subclass of `Element` in `InterfaceDtos.cs` and register it with `[JsonDerivedType(typeof(X), "X")]` on `Element` (`InterfaceDtos.cs:10-25`).
2. Add `BuildX(UISystem, XElement)` and register it in `LayoutBuilder.Builders` (`LayoutBuilder.cs:13-30`).
3. Add an editor property model deriving `UIElementProperties` and register it in `ElementViewModelFactory` (`src/CryBits.Editors/Forms/UI/ViewModels/ElementViewModelFactory.cs`), plus a label in `BuildAddFlyout` (`EditorUILayoutWindow.axaml.cs:123-137`).
4. Author the element in the editor, Save, and consume it in a view through `UiContext.Get<X>("Name")`.

### 10.2 Add a new in-game view

1. Create `MyView : ViewBase` taking `UiContext` plus the dependencies it needs.
2. Implement `Bind` (subscribe widget events / `PostDraw`) and `Unbind` (mirror exactly).
3. Instantiate it in `GameScreen`'s constructor, add it to the `Views` list (`GameScreen.cs:77-98`), and — if it is a panel — to `ResetPanels` (`:133-145`) so it starts hidden.
4. Add the widget(s) to the `"Game"` screen of `Layout.json` with the exact names the view queries.
5. If it needs `IntentSender`, it is available through `session.IntentSender` in the constructor (`GameScreen.cs:54`).

### 10.3 Add a new view-model

1. Create a sealed class in `UI/Game/ViewModels`; subscribe with `world.Events.On<TComponent>().With<LocalPlayerTag>().OnChanged(handler)` and keep the `IDisposable`.
2. Expose plain properties (no change notification) read by the view's `PostDraw`.
3. Add intent-sending methods taking `IntentSender`.
4. Construct it in `GameSession`'s constructor (`GameSession.cs:67-73`) and pass it into `GameScreen` → the view.

### 10.4 Add a chat command

1. Implement `IChatCommand` (`Verb`, `HelpText`, `Execute(string[])`); send an intent via the injected `IntentSender` or write a line via the injected `Action<string, Color>`.
2. Register it in the fluent chain in the `Chat` constructor (`Chat.cs:26-29`).
3. `/help` automatically lists it (`ChatCommandDispatcher.cs:49-54`).

### 10.5 Add a new intent reachable from the UI

1. Define the intent struct under `CryBits.Simulation/Intents`.
2. Assign it an unused numeric id in `Game.RegisterIntentTypes` (`Game.cs:118-145`).
3. Send it via `IntentSender.Send(new XIntent(default, ...))` from a view or view-model.

### 10.6 Add a whole new screen

1. Add a `PanelElement` with a new `Name` to `UILayout.Screens`.
2. Either extend `ScreenType` and the `switch` in `UiContext.LoadScreen` (`:75-80`), or reuse an existing type.
3. Provide a screen class (mirroring `MenuScreen`/`GameScreen`) that calls `LoadScreen(name)` and binds its views.

## 11. Cross-Cutting Observations

**Duplicated view classes.** Two distinct `OptionsView` classes exist with near-identical checkbox persistence code: `src/CryBits.Client/UI/Menu/Views/OptionsView.cs` and `src/CryBits.Client/UI/Game/Views/OptionsView.cs`. Both write `Options.Instance` and call `OptionsRepository.Write()` per toggle (`Menu/Views/OptionsView.cs:46-62`, `Game/Views/OptionsView.cs:40-83`). The menu variant toggles music between `Musics.Menu`, the game variant between `world.CurrentMap.Music` and `Musics.Menu`.

**Repeated icon-drawing loops.** Five views implement the same "iterate grid slots, get rect, draw icon with amount" loop: `InventoryView.cs:122-135`, `HotbarView.cs:93-103`, `ShopView.cs:90-102`, `TradeView.cs:154-179` (twice), `CharacterView.cs:115-123` (via `EquipmentSlotRenderer.DrawSlot`). Each is guarded by a different visibility check (`InventoryPanel.Visible`, `HotbarPanel.Visible`, `Panel.Visible && OpenedShop != null`, `Panel.Visible`).

**Repeated tooltip placement.** Tooltip coordinates are computed inline at each call site with hardcoded offsets: `InventoryView.cs:118-119`, `HotbarView.cs:88-89`, `ShopView.cs:85-87`, `CharacterView.cs:81`, and again inside `TooltipView.Show` for the child labels (`TooltipView.cs:35-38`).

**Pseudo-immediate-mode polling.** Widgets are retained Iguina entities built once per screen load, but all dynamic content is pushed from `PostDraw` every frame: `CharacterView.OnPostDraw` rewrites 10 labels and 5 button visibilities (`CharacterView.cs:96-113`), `StatsView` rewrites 3 labels with interpolated strings (`StatsView.cs:31-33`), `MetricsView` rewrites 2 labels and 2 visibilities (`MetricsView.cs:22-29`), `MapNameView` rewrites text and colour (`MapNameView.cs:30-37`). `ChatView.OnPostDraw` creates `Paragraph` entities inside the draw callback (`ChatView.cs:49-67`).

**Per-frame allocations.** `GameScreen.Views` is an expression-bodied property returning a new `List<ViewBase>` each access; `Bind()` and `Unbind()` each call it (`GameScreen.cs:77-98`, `:100-112`). `StatsView.OnPostDraw` allocates three strings per frame (`:31-33`); `MetricsView` two (`:24-25`). `TooltipView.Show` allocates a `List<string>` per hover plus the joined string (`TooltipView.cs:54-76`). `ShopViewModel.Open` allocates the whole `SoldItems` list (`:33-40`). `TradeViewModel.UpdateOwnOffer/UpdateTheirOffer` allocate 30 objects per packet (`:75-103`). `TradeViewModel.RemoveOfferItem` runs `_world.Entities.All.FirstOrDefault(...)` on every right-click (`:42`). `DraggableSlotView` allocates a `System.Drawing.Point` per frame (`:22-25`).

**Views with no view-model.** `ChatView`, `DraggableSlotView`, `DropItemView`, `MenusView`, `MapNameView`, `MetricsView`, `OptionsView` (game), `PartyInvitationView`, `ShopSellView`, `TooltipView`, `TradeAmountView`, `TradeInvitationView`, plus all six menu views. Several of them hold their own mutable state instead (`ShopSellView._inventorySlot`, `DropItemView._inventorySlot`, `TradeAmountView._ownSlot/_inventorySlot`, `SelectCharacterView._characters/_currentCharacter`, `CreateCharacterView._currentClass/_currentTexture`).

**"MVVM" is partial.** No view-model implements `INotifyPropertyChanged`; views read properties by polling. View-models do own intent-sending (`InventoryViewModel.Swap/Use/Drop/Sell`, `HotbarViewModel.*`, `CharacterViewModel.*`, `ShopViewModel.*`, `TradeViewModel.*`), but four views bypass their view-model and send intents directly through `IntentSender` (`DropItemView.cs:42`, `TradeAmountView.cs:52`, `PartyInvitationView.cs:28,34`, `TradeInvitationView.cs:28,34`).

**View-models are never disposed.** All five `IDisposable` view-models are created in `GameSession`'s constructor (`GameSession.cs:67-73`) and `GameSession.Dispose` (`:148-160`) does not call `Dispose()` on them; no other caller exists (the only `.Dispose()` calls on their subscriptions are inside their own `Dispose` bodies). Their subscriptions therefore remain registered on the abandoned `World` instance after the session ends. `World.Clear()` clears entities and the spatial grid only (`src/CryBits.Simulation/Core/World.cs:57-61`); `WorldEvents` subscriptions are not cleared.

**Component subscription starts at "changed", not "added".** View-models subscribe with `OnChanged(...)` only — `InventoryViewModel.cs:36-38`, `HotbarViewModel.cs:39-45`, `CharacterViewModel.cs:50-64`, `StatsViewModel.cs:26-32`, `PartyViewModel.cs:29-33`. `World.Set` raises `Added` for a first-time component and `Changed` only for a subsequent differing value (`World.Entity.cs:53-55`); `ComponentObserver.OnAdded` is never used by the UI layer. A component that is added and never altered again therefore does not reach the corresponding view-model.

**Chat visibility state is written but never read.** `Chat.VisibilityTimer` is assigned in five places (`Chat.cs:42,60`, `GameScreen.cs:122`, `Game/Views/OptionsView.cs:64`, `ChatView.cs:30`) and read nowhere. Actual visibility is decided per frame from `UISystem.FocusedEntity` (`ChatView.cs:36-40`). `Chat.LinesVisible = 9` is unreferenced. `AddLine` uses the literal `10000` rather than `SleepTimer` (`Chat.cs:42`).

**Two chat-prefix schemes coexist.** `Chat.SendMessage` handles `'` (global), `!` (private) and no prefix (map) (`Chat.cs:81-103`), while `/`-prefixed input is intercepted by `ChatCommandDispatcher` before reaching `SendMessage` (`Chat.cs:77-78`, `ChatCommandDispatcher.cs:26`).

**Drag origin is not cleared on cross-grid drops.** `InventoryView.DragOrigin` is cleared only by `InventoryView.OnSlotLeftUp` (`InventoryView.cs:58-59`). Dropping into `HotbarView` (`HotbarView.cs:61-63`) or `TradeView` (`TradeView.cs:108-122`) reads it without clearing, and `InventoryView.ClearDrag()` (`:23`) has no callers. A drag that ends over a non-inventory grid therefore leaves `DragOrigin` set until the next inventory release.

**Self-swap on double-click.** Because the first click resolves as left-down + left-up before the second press is classified as a double-click, double-clicking an inventory item emits `InventorySwapIntent(slot, slot)` followed by `InventoryUseIntent(slot)` (`SlotGrid.cs:92-103`, `InventoryView.cs:56-65`, `:101-105`).

**Equipment grid is click-only.** `CharacterView` binds only right-click and hover on `CharEquipmentGrid` (`CharacterView.cs:37-39`); there is no drag path into or out of the equipment grid, and equipment intents are limited to removal (`EquipmentRemoveIntent`).

**Registry string coupling.** Widget names are string literals spread across the 25 view classes; `Get<T>` does not validate existence or type (`UiContext.cs:29`). Names are also reused across screens for different widget types (`"CharName"` is a `Label` in both menu `SelectCharacterView` and game `CharacterView`; `"Sounds"` is a menu `Checkbox` and a game `Checkbox` with different registry type names for music: `"Musics"` vs `"Music"`). A screen switch clears the registry, so cross-screen collisions are benign, but renames break silently at runtime only when the screen is next loaded.

**Layout root is unregistered.** `LayoutBuilder.BuildScreen` builds the screen `PanelElement` directly and never inserts it into the registry (`LayoutBuilder.cs:32-42`); screen roots can therefore only be reached through `UISystem.Root`.

**Unnamed elements collide.** `registry[el.Name] = entity` with a default empty name means every unnamed element overwrites the previous empty-string entry (`LayoutBuilder.cs:56`).

**Children under non-Panel parents are dropped.** `BuildElement` recurses only when `entity is Panel` (`LayoutBuilder.cs:65-67`), so `Element.Children` on a `Button`, `Label`, `SlotGrid`, etc. is silently ignored.

**`Layout.json` is not in the repository.** No `Layout.json` exists under `docs/`, `src/`, or `Build/`, yet the runtime requires it to render anything (`UiContext.cs:63-65`); the editor also no-ops when the file is missing (`EditorUILayoutViewModel.cs:44-45`). The layout is thus a build/deployment artifact rather than versioned source in this tree.

**Screen load reads and parses the layout file every time.** `LoadScreen` calls `InterfaceRepository.Load` from disk on each invocation (`UiContext.cs:63`) — once on menu open and once on game open per session.

**Editor edits only the first screen structurally.** Add/remove/reorder all operate on `Screens.FirstOrDefault()` (`EditorUILayoutViewModel.cs:68,77,94`), while the preview and screen selector use the screen chosen by name (`EditorUILayoutWindow.axaml.cs:77`).

**Editor preview never advances time.** `IguinaEditorPreview` has no `Update` call and uses `StubInputProvider`, so hover states, cursor changes, text-input commands and animated widgets are static in the editor (`IguinaEditorPreview.cs:19-49`, `StubInputProvider.cs:7-13`).

**`PostDraw` survives `Clear()`.** `Clear()` removes the screen entity and empties the registry but leaves the `PostDraw` multicast intact (`UiContext.cs:83-88`); the outcome depends on every view having unbound in `Unbind`.

**UI visibility state is treated as application state in two places.** `InventoryView.OnSlotRightClick` branches on `uiContext.Registry["Shop"].Visible` and `uiContext.Registry["Trade"].Visible` to decide between sell, drop, and no-op (`InventoryView.cs:75-98`); `MenusView` derives the three main panels' mutual exclusivity purely from `Panel.Visible` (`MenusView.cs:25-44`). Neither consults a server-confirmed mode.

**`TradeView` holds authoritative-looking flags.** `TradeViewModel.IsOpen` is set only from `TradeView.Open(bool)` (`TradeView.cs:31`, `ViewModels/TradeViewModel.cs:29`) and never read anywhere; the actual open state is the panel's `Visible` flag plus the view being bound.

**Server-owned vs client-owned shop data.** `ShopHandler` resolves the shop from `DefinitionCatalog.Shops`, which is populated from `ShopsPacket` content (`ContentHandler.cs:29-33`); the server sends only a shop id on open (`ShopOpenPacket`). Prices and stock shown in the UI therefore come from client-side definitions, and `ShopViewModel.SoldItems` is not refreshed by any later packet.

**`RemoveOfferItem` assumes the offer array is aligned with trade slots.** The slot argument indexes `OwnOffer` directly and then reads `inventory.Slots[offer.SlotNum]` (`TradeViewModel.cs:44-51`), while `UpdateOwnOffer` writes `SlotNum = i` for all 30 entries (`:75-88`); `TradeOfferPacket.Items` is assumed to contain at least `MaxInventory` entries.

**Chat message model is a mutable class, not a component.** `Chat.Structure` is mutated only through replacement of the whole `Order` list entries; `ChatView` keeps a parallel `List<Paragraph>` and reconciles by count only (`ChatView.cs:49-74`), so editing the text of an existing message would not propagate.

**Fixed size, no resize handling.** The UI render target is sized once from `window.Size` at `Game` construction (`Game.cs:38`), and the window style excludes `Styles.Resizable` (`SpriteBatch.cs:30-34`); there is no `Resized` handler anywhere in `CryBits.Client`.

## 12. Open Questions

1. Where is `Data/UI/Layout.json` produced/stored for a real build? The layout editor writes it to `Directories.UiTheme` (`EditorUILayoutViewModel.cs:44`), but the file is absent from the repository and from the examined build output. Answering file: the packaging script that populates `Content/Content/Data/UI` (not present in this tree).
2. What are the concrete screen names and element names in the shipped layout? The code assumes `"Menu"` and `"Game"` screens (`UiContext.cs:75-80`) and ~70 element names (§8.4 table). Answering file: the deployed `Layout.json`.
3. Why does `Chat` maintain `VisibilityTimer` and `LinesVisible` if nothing reads them? Possibly vestigial from the SFML-era chat (`Chat.cs:17-20`). Answering file: git history for `Chat.cs`.
4. Is `bind.`-type item behaviour (`BindOn.Pickup`, `BindOn.Equip`) enforced server-side as well as in the UI? The UI only suppresses the right-click action (`InventoryView.cs:73`, `CharacterView.cs:71-73`). Answering file: the server-side inventory/equipment intent handlers under `CryBits.Host`/`CryBits.Simulation`.
5. Does any code path dispose the per-session view-models? None found in `GameSession` (`GameSession.cs:148-160`). Answering file: a future `GameSession.Dispose` change or a DI container (none observed).
6. Which component drives the initial `InventoryState`/`HotbarState` population given the `OnChanged`-only subscriptions? `SnapshotApplier.SpawnPlayer` sets components at spawn (`SnapshotApplier.cs:153-159`), which raises `Added`. Answering file: `SnapshotApplier.SpawnPlayer` and whether a follow-up delta always rewrites the same components.
