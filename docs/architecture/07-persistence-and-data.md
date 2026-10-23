# Persistence & Data

## 1. Purpose & Scope

`CryBits.Persistence` is the engine's storage layer. It owns two unrelated storage mechanisms: a single SQLite database holding accounts and characters, and a file-based "content" tree holding definition records (`Class`, `Item`, `Npc`, `Shop`) and maps as JSON plus MemoryPack binary chunk files. It also owns the path constants both mechanisms use.

This document covers `src/CryBits.Persistence/**` (10 source files), the client-side persistence layer in `src/CryBits.Client.Framework/Persistence/**` (DTOs and three repositories), `src/CryBits.Client.Framework/Constants/Directories.cs`, and `src/CryBits.Client.Framework/Options.cs`. The process-level callers `CryBits.Host/DataLoader.cs`, `CryBits.Host/Services/CharacterService.cs`, `CryBits.Host/Services/ContentService.cs`, `CryBits.Server/Commands/SeedCommand.cs`, and the `DefinitionCatalog`/`ServerConfig`/`Globals` definitions are read for context because they determine when and how persistence is invoked.

The subsystem is not responsible for: runtime world simulation state, network packet framing, or editor UI. `MapRepository` persists maps but does not simulate them; `CharacterRepository` persists characters but does not own their runtime component state.

## 2. Position in the Architecture

`CryBits.Persistence` references only `CryBits.Definitions` (`src/CryBits.Persistence/CryBits.Persistence.csproj:19-21`) and packages `linq2db` 6.5.0, `Microsoft.Data.Sqlite` 11.0.0-rc.2.26504.105, and `SQLitePCLRaw.bundle_e_sqlite3` 3.0.5 (`Directory.Packages.props:15-19`).

Referenced by:

| Project | What it uses |
| --- | --- |
| `CryBits.Host` | `CharacterRepository`, `AccountRepository`, `ContentRepository`, `MapRepository`, `DataLoader` |
| `CryBits.Server` | Registers `DataConnection`/`SqliteConnection` singletons, calls `SchemaBootstrap`, `Directories.Create()` |
| `CryBits.Client` | `MapRepository` (map cache), `InterfaceRepository` (UI layout) |
| `CryBits.Client.Framework` | `CryBits.Persistence.Serialization.JsonConfig`, both client repositories |
| `CryBits.Client.Launcher` | Owns an offline `SqliteConnection` + `DataConnection`, calls `SchemaBootstrap` |
| `CryBits.Editors` | `OptionsRepository`, `TileRepository`, `InterfaceRepository` (via `Client.Framework`) |

Runtime processes and their storage roles:

```
Server (Build/Server/net11.0)             -> data.db, Content/
Client online (Build/Client and Editors)  -> Data/, Content/ (map cache only)
Editors (same folder as Client)           -> Data/ (Options, Tiles, UI)
Offline embedded host (Client Launcher)   -> Data/crybits.db, Content/
```

`CryBits.Host` exposes its internals to `CryBits.Server` and `CryBits.Client.Launcher` (`src/CryBits.Host/CryBits.Host.csproj:19-20`), which is why both processes can construct `CharacterService`/`AuthService` directly (`src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:98-116`).

## 3. Key Concepts & Vocabulary

| Term | Definition | Where defined |
| --- | --- | --- |
| Definition | Base `record` for all content entities; carries `Guid Id` generated in the parameterless constructor and `string Name` | `src/CryBits.Definitions/Common/Definition.cs:5-20` |
| Content root | `AppContext.BaseDirectory/Content`; parent of one directory per definition type plus `Map/` | `src/CryBits.Persistence/Directories.cs:9` |
| Definition type directory | `Content/<typeof(T).Name>/` — folder name is the C# type name (`Class`, `Item`, `Npc`, `Shop`) | `src/CryBits.Persistence/Repositories/ContentRepository.cs:45-46` |
| Chunk | A 32×32 tile block of a map, addressed by `ChunkCoord(X,Y)` and carrying its own `Version`, optional weather/fog/lighting overrides | `src/CryBits.Definitions/Maps/MapChunk.cs:6-19` |
| Chunk coordinate | Signed tile-chunk index; file name `{x}_{y}.chunk` in a map's `chunks/` folder | `src/CryBits.Definitions/Maps/ChunkCoord.cs:6-8`, `MapRepository.cs:101-102` |
| Manifest | `manifest.json` per map: the `Map` record with `Chunks` emptied | `MapRepository.cs:10,30-32` |
| `Data` column | Opaque JSON blob holding the entire `Character` object in `characters.Data` | `src/CryBits.Persistence/Models/CharacterModel.cs:11` |
| `character slot` | Summary struct (`Name`, `TextureNum`) sent to the client's character-select screen; persisted only as columns of `characters` | `src/CryBits.Host/Core/Account.cs:12-16` |
| WAL | SQLite write-ahead logging, enabled once per server process | `src/CryBits.Server/Program.cs:77` |
| Definition catalog | In-memory `Dictionary<Guid,T>` per content type, populated from storage at startup | `src/CryBits.Definitions/Catalog/DefinitionCatalog.cs:9-16` |
| Build root | `Build/<Project>/` output folders configured per csproj; the base directory of every running assembly | `src/CryBits.Server/CryBits.Server.csproj:16` |
| Offline host | The client launcher's in-process simulation host with its own loopback transport and its own SQLite file | `src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:37-65` |

## 4. Directory & File Map

### 4.1 `src/CryBits.Persistence/`

| File | Lines | Responsibility |
| --- | --- | --- |
| `Directories.cs` | 18 | Declares `Content` (`<BaseDir>/Content`) and `Database` (`<BaseDir>/data.db`); `Create()` makes the database directory and content directory |
| `SchemaBootstrap.cs` | 14 | `EnsureCreated(DataConnection)` calls `CreateTable<T>` for the two models with `TableOptions.CheckExistence` |
| `Models/AccountModel.cs` | 11 | linq2db-mapped `accounts` row: `Username` (PK), `PasswordHash`, `Access` |
| `Models/CharacterModel.cs` | 14 | linq2db-mapped `characters` row: composite PK `(Account, Name)`, `texture_num`, JSON `Data`, `created_at`, `updated_at` |
| `Repositories/AccountRepository.cs` | 14 | `Find(username)` and `Save(account)` (insert-or-replace) against `accounts` |
| `Repositories/CharacterRepository.cs` | 48 | Find/GetSlots/NameExists/Save/Delete against `characters`; serializes `Character` to the `Data` column |
| `Repositories/ContentRepository.cs` | 50 | Generic file repository for `Definition` subclasses: `Load`, `LoadAll`, `Save`, `SaveAll`, `DirectoryFor` |
| `Repositories/MapRepository.cs` | 103 | Map directory layout: `manifest.json` + `chunks/*.chunk`; `SaveMap`, `SaveAllMaps`, `LoadMap`, `LoadAllMaps` |
| `Serialization/JsonConfig.cs` | 15 | Shared `JsonSerializerOptions`: indented, camelCase, case-insensitive, `PointConverter` |
| `Serialization/JsonConverters.cs` | 34 | `PointConverter` — `System.Drawing.Point` as `{"x":…,"y":…}` |

### 4.2 `src/CryBits.Client.Framework/`

| File | Lines | Responsibility |
| --- | --- | --- |
| `Persistence/Dtos/InterfaceDtos.cs` | 138 | `UILayout` + `Element` hierarchy used by the UI layout editor; `[JsonPolymorphic]` with `$type` discriminator |
| `Persistence/Repositories/InterfaceRepository.cs` | 32 | Static `Load(path)`/`Save(path, UILayout)` using a private JSON options set |
| `Persistence/Repositories/OptionsRepository.cs` | 29 | `Read()`/`Write()` for `Options.Instance` to `Data/Options.json` via `JsonConfig.Options` |
| `Persistence/Repositories/TileRepository.cs` | 50 | Per-tileset tile metadata JSON at `Data/Tiles/{index}.json`; `ReadAll`, `WriteAll`, `Write` |
| `Constants/Directories.cs` | 72 | Client/editor asset and data paths under `AppContext.BaseDirectory`; `Create()` makes all 27 declared paths (25 public, 2 private) |
| `Options.cs` | 18 | Client option flags plus `static Options Instance` |

### 4.3 Context files read (not owned)

| File | Lines | Relevance |
| --- | --- | --- |
| `src/CryBits.Host/DataLoader.cs` | 35 | Loads maps/classes/npcs/items/shops into `DefinitionCatalog` at startup |
| `src/CryBits.Host/Services/CharacterService.cs` | 287 | Only character-save call sites in the engine |
| `src/CryBits.Host/Services/ContentService.cs` | 162 | Only content/map-save call sites driven by editor packets |
| `src/CryBits.Server/Commands/SeedCommand.cs` | 303 | Writes a starter content set directly through `ContentRepository`/`MapRepository` |
| `src/CryBits.Definitions/Catalog/DefinitionCatalog.cs` | 16 | In-memory shape the loaders fill |
| `src/CryBits.Definitions/ServerConfig.cs` | 20 | Config values whose `settings.json` loader was not found |
| `src/CryBits.Definitions/Globals.cs` | 45 | `Config` singleton and engine constants (`MaxInventory` 30, `MaxHotbar` 10) |

## 5. Core Types

### 5.1 `CryBits.Persistence.Directories` (static class)

```csharp
private static readonly string BaseDir = AppContext.BaseDirectory;
public static readonly DirectoryInfo Content = new(Path.Combine(BaseDir, "Content"));
public static readonly FileInfo Database = new(Path.Combine(BaseDir, "data.db"));
public static void Create();
```

`Create()` creates `Database.Directory` (which is `BaseDir` itself) and `Content` (`Directories.cs:12-17`). It does **not** create per-type subdirectories; those are created lazily by writers.

### 5.2 `CryBits.Persistence.SchemaBootstrap` (static class)

```csharp
public static void EnsureCreated(DataConnection db)
{
    db.CreateTable<AccountModel>(tableOptions: TableOptions.CheckExistence);
    db.CreateTable<CharacterModel>(tableOptions: TableOptions.CheckExistence);
}
```

`CheckExistence` means `CREATE TABLE IF NOT EXISTS` semantics: an existing table is never altered, no columns are added, no data is migrated (`SchemaBootstrap.cs:9-13`). Called from `Server.StartAsync` (`src/CryBits.Server/Server.cs:45`) and from the offline host (`EmbeddedHostRunner.cs:61`). Not called by the client, editors, or launcher-online path.

### 5.3 `AccountModel` (sealed class, linq2db entity)

| CLR member | Attribute | Column | SQLite type | Constraints |
| --- | --- | --- | --- | --- |
| `string Username` | `[PrimaryKey][NotNull]` | `Username` | `NVarChar(255)` | PK |
| `string PasswordHash` | `[Column][NotNull]` | `PasswordHash` | `NVarChar(255)` | NOT NULL |
| `byte Access` | `[Column][NotNull]` | `Access` | `TinyInt` | NOT NULL |

`AccountModel.cs:5-10`. `PasswordHash` holds a BCrypt hash produced at `AuthService.cs:128`.

### 5.4 `CharacterModel` (sealed class, linq2db entity)

| CLR member | Attribute | Column | SQLite type | Constraints |
| --- | --- | --- | --- | --- |
| `string Account` | `[PrimaryKey(1)][NotNull]` | `Account` | `NVarChar(255)` | composite PK #1 |
| `string Name` | `[PrimaryKey(2)][NotNull]` | `Name` | `NVarChar(255)` | composite PK #2 |
| `short TextureNum` | `[Column("texture_num")][NotNull]` | `texture_num` | `SmallInt` | NOT NULL |
| `string Data` | `[Column][NotNull]` | `Data` | `NVarChar(255)` | NOT NULL (holds JSON) |
| `string CreatedAt` | `[Column("created_at")][NotNull]` | `created_at` | `NVarChar(255)` | NOT NULL |
| `string UpdatedAt` | `[Column("updated_at")][NotNull]` | `updated_at` | `NVarChar(255)` | NOT NULL |

`CharacterModel.cs:5-13`. Column names are derived by linq2db convention for the un-annotated names (`Username`, `PasswordHash`, `Account`, `Name`, `Data`) and overridden explicitly for the others.

### 5.5 `AccountRepository` (sealed class, primary-constructor DI)

```csharp
public sealed class AccountRepository(DataConnection db)
{
    public AccountModel? Find(string username);
    public void Save(AccountModel account);
}
```

`Find` → `GetTable<AccountModel>().FirstOrDefault(a => a.Username == username)`; `Save` → `db.InsertOrReplace(account)` (`AccountRepository.cs:9-13`). Both synchronous.

### 5.6 `CharacterRepository` (sealed class)

```csharp
public sealed class CharacterRepository(DataConnection db)
{
    public Character? Find(string account, string name);
    public List<CharacterModel> GetSlots(string account);
    public bool NameExists(string name);
    public void Save(string account, Character data);
    public void Delete(string account, string name);
}
```

`Find` selects the row by `(Account, Name)` then `JsonSerializer.Deserialize<Character>(record.Data, JsonConfig.Options)` (`CharacterRepository.cs:12-17`). `GetSlots` returns raw `CharacterModel` rows for an account (`19-22`). `NameExists` is a global `Any` over `Name` — character names are unique across all accounts, not per account (`24-25`). `Save` reads the existing row to preserve `CreatedAt`, writes `UpdatedAt = DateTime.UtcNow.ToString("o")`, and does `InsertOrReplace` (`27-42`). `Delete` is `Where(...).Delete()` (`44-47`). All synchronous.

### 5.7 `ContentRepository` (class, not sealed, parameterless)

```csharp
public class ContentRepository
{
    public T? Load<T>(Guid id) where T : Definition;
    public IEnumerable<T> LoadAll<T>() where T : Definition;
    public void Save<T>(T entity) where T : Definition;
    public void SaveAll<T>(IEnumerable<T> entities) where T : Definition;
    public DirectoryInfo DirectoryFor<T>() where T : Definition;
    private string PathFor<T>(Guid id) where T : Definition;
}
```

`LoadAll` is a lazy `yield return` iterator over `DirectoryFor<T>().GetFiles("*.json")`; it does not recurse, does not cache, and does not validate that `Id` matches the file name (`ContentRepository.cs:19-29`). `Save` creates the type directory on demand and writes `{Id}.json` (`31-37`). `Load` and `PathFor` are private-use only — no call site for `Load` exists in `src` (`ContentRepository.cs:11-17,48-49`). Every method is synchronous; the type has no `async`/`Task` surface and no error handling for malformed JSON (an exception propagates out of `LoadAll`).

### 5.8 `MapRepository` (sealed class)

```csharp
public MapRepository();                                  // uses Directories.Content
public MapRepository(DirectoryInfo contentDirectory);    // uses <content>/Map
public DirectoryInfo MapsDirectory { get; }
public void SaveMap(Map map);
public void SaveAllMaps(IEnumerable<Map> maps);
public Map? LoadMap(Guid id);
public IEnumerable<Map> LoadAllMaps();
```

Constants: `ManifestName = "manifest.json"`, `ChunkFormat = ".chunk"`, `ChunksSubDir = "chunks"` (`MapRepository.cs:10-12`). `SaveMap` creates `<Map>/<Guid>/` and its `chunks/`, writes a manifest from `map with { Chunks = [] }`, then writes one MemoryPack file per chunk (`23-39`). `SaveAllMaps` writes every map and deletes any GUID-named subdirectory of `MapsDirectory` not in the incoming set (`41-55`). `LoadMap` reads the manifest, then reconstructs chunk coordinates from file names (`57-85`). `LoadAllMaps` enumerates GUID-named subdirectories (`87-96`). All synchronous.

### 5.9 `JsonConfig` / `PointConverter`

```csharp
public static readonly JsonSerializerOptions Options = new()
{
    WriteIndented = true,
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    Converters = { new PointConverter() }
};
```

`JsonConfig.cs:8-14`. `PointConverter` reads `x` and `y` integer properties with a manual reader loop and writes a two-property object; unknown properties are skipped, missing ones default to 0, and non-`x`/`y` values are not validated (`JsonConverters.cs:7-33`).

### 5.10 Client DTOs

`UILayout` holds `List<PanelElement> Screens` (`InterfaceDtos.cs:5-8`). `Element` is an abstract base with `Name`, `X`, `Y`, `Width`, `Height`, `Visible = true`, `Anchor = "TopLeft"`, `DraggableMode = "NotDraggable"`, `List<Element> Children` (`26-37`). The `[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]` attribute registers 15 derived types with string tags: `Panel`, `Label`, `Title`, `Paragraph`, `Button`, `Checkbox`, `RadioButton`, `TextInput`, `NumericInput`, `ProgressBar`, `Slider`, `Picture`, `SlotGrid`, `ListBox`, `DropDown` (`10-25`). `NumericInputElement` derives from `TextInputElement`; `DropDownElement` derives from `ListBoxElement` (`90`, `136`).

### 5.11 `Options` (sealed class)

`public static Options Instance { get; set; } = new();` plus ten flags: `SaveUsername` (true), `Username`, `Sounds` (true), `Musics` (true), `Chat` (true), `ShowMetrics` (false), `Party` (true), `Trade` (true), `PreMapGrid`, `PreMapView`, `PreMapAudio` (`Options.cs:5-17`).

## 6. Execution Model / Control Flow

### 6.1 Server startup

```
Program.Main
  builder.ConfigureServices                          Program.cs:60
    singleton SqliteConnection                       Program.cs:71-80
      Directories.Database.Directory.Create()        73
      new SqliteConnection("Data Source=<BaseDir>/data.db")  74
      conn.Open()                                    75
      "PRAGMA journal_mode=WAL;"                     77
    singleton DataConnection                         Program.cs:81-83
      new DataOptions().UseSQLite(<same connection string>, SQLiteProvider.Microsoft)
    singleton repositories + DataLoader              Program.cs:86-90
  app.Build(); ServerContext wiring                  Program.cs:133-142
  console thread started                             Program.cs:167-168
  app.RunAsync -> Server.StartAsync                  Program.cs:170
    Console banner                                   Server.cs:30-38
    Directories.Create()                             Server.cs:42
    SchemaBootstrap.EnsureCreated(dataConnection)    Server.cs:45
    ComponentTypes.RegisterDefault()                 Server.cs:49
    dataLoader.LoadAll()                             Server.cs:50
    worldInitializer.Initialize()                    Server.cs:51
    transport.Start(Config.Port, ...)                Server.cs:54
    dispatcher.Register(handler) for each service    Server.cs:57-58
    transport.OnConnected/OnDisconnected/OnDataReceived  61-63
    host.StartTickLoop(_cts.Token)                   Server.cs:68
```

`DataLoader.LoadAll()` reads maps first, then classes, NPCs, items, shops, materializing each sequence into a `Dictionary<Guid,T>` (`DataLoader.cs:20-33`). `WorldInitializer.Initialize()` then clears `World.MapDefs` and registers every catalog map plus spawns map NPCs (`src/CryBits.Host/Core/WorldInitializer.cs:10-16`).

### 6.2 Threads that touch storage

```
main thread ── app.RunAsync / host lifetime
console thread ── ConsoleLoop.Run -> CommandDispatcher.Dispatch (Program.cs:167-168, ConsoleLoop.cs:7-14)
tick loop ── WorldHost.StartTickLoop -> TickDriver.MainAsync (WorldHost.cs:40-43)
                Tick(): Transport.Poll() (WorldHost.cs:51) -> OnDataReceived -> PacketDispatcher
                        -> AuthService / CharacterService / ContentService -> repositories
```

- `WorldHost.Tick()` polls the transport, drains intents, and executes the pipeline (`WorldHost.cs:45-59`). Packet handlers therefore run synchronously on the tick loop; `ContentService.WriteMaps` (`ContentService.cs:39-63`) and `CharacterService.CreateCharacter` (`CharacterService.cs:42-108`) perform disk/database work inside that call.
- The console thread runs `SeedCommand`, which constructs its own `ContentRepository`/`MapRepository` and writes files (`SeedCommand.cs:291-297`). `DefineAccessCommand` mutates only in-memory session state (`DefineAccessCommand.cs:30`).
- Host shutdown (`Server.StopAsync`) iterates sessions and calls `characterService.Leave(entityId)` for each playing session before cancelling the tick loop (`Server.cs:73-87`).

### 6.3 Connection lifecycle

| Step | Code | Fact |
| --- | --- | --- |
| Connection string | `$"Data Source={Directories.Database.FullName}"` | `Program.cs:74` — absolute path resolved at process start from `AppContext.BaseDirectory` |
| Singleton connection | `SqliteConnection conn; conn.Open();` | `Program.cs:74-75`; opened once and left open for process lifetime |
| Journal mode | `PRAGMA journal_mode=WAL;` on that connection | `Program.cs:76-78`; WAL is a persistent database property, so the file stays in WAL mode |
| linq2db connection | `new DataConnection(new DataOptions().UseSQLite(<connection string>, SQLiteProvider.Microsoft))` | `Program.cs:81-83`; built from the *connection string*, not from the opened `SqliteConnection` instance, so linq2db manages its own physical connection |
| Sharing | Repositories receive the `DataConnection` singleton via DI | `AccountRepository.cs:7`, `CharacterRepository.cs:10` |
| Offline host | `new SqliteConnection("Data Source=<BaseDir>/Data/crybits.db")`, `Open()`, `new DataConnection(...)`; no `PRAGMA journal_mode=WAL` | `EmbeddedHostRunner.cs:57-61` |

Observed on-disk effect after running the server: `data.db`, `data.db-shm` (32 KB), and a 0-byte `data.db-wal` exist in `Build/Server/net11.0/`; `PRAGMA journal_mode` returns `wal`.

There is no transaction scope, no batching, and no lock around the shared `DataConnection` anywhere in `src` (no `BeginTransaction`, `BulkCopy`, or `InsertBulk` call was found). Repository calls are synchronous and are issued from the tick thread (packet handlers), the console thread (`SeedCommand` uses file storage only), and the shutdown path (`StopAsync`). linq2db `DataConnection` is documented by its package as not thread-safe; the code performs no explicit serialization of access.

### 6.4 Save flows

```
Character create  CharacterService.CreateCharacter (packet thread)
  -> characterRepository.Save(account, data)          CharacterService.cs:104
  -> Join(...)                                        CharacterService.cs:107

Character leave   Server.OnSessionDisconnected        Server.cs:95-104
                  or Server.StopAsync                 Server.cs:81
  -> CharacterService.Leave                           CharacterService.cs:149
     -> if IsAlive: WriteCharacterSave                CharacterService.cs:155-158
        -> rebuild Character from components          CharacterService.cs:177-225
        -> characterRepository.Save                    CharacterService.cs:227

Character delete  CharacterService.CharacterDelete    CharacterService.cs:136-147
  -> characterRepository.Delete                       CharacterService.cs:143
  -> session.Account.Characters.RemoveAt              CharacterService.cs:144

Account register  AuthService.Register                AuthService.cs:101-140
  -> accountRepository.Save(new AccountModel{Access=0}) AuthService.cs:130-135

Content write     ContentService.WriteClasses/WriteNpcs/
                  WriteItems/WriteShops               ContentService.cs:23-111
  -> catalog.X = packet.X
  -> contentRepository.SaveAll(catalog.X.Values)
  -> broadcast to other sessions

Map write         ContentService.WriteMaps            ContentService.cs:39-63
  -> catalog.Maps = packet.Maps
  -> mapRepository.SaveAllMaps(catalog.Maps.Values)   ContentService.cs:48
  -> worldInitializer.Initialize()                    ContentService.cs:49
  -> re-send maps to editors / players on that map    ContentService.cs:51-62

Client map cache  MapHandler.Map                      MapHandler.cs:49-70
  -> world.CurrentMap = map
  -> mapRepository.SaveMap(map)                       MapHandler.cs:61
```

## 7. Data Model

### 7.1 Root anchoring and on-disk layout

Both `Directories` classes anchor on `AppContext.BaseDirectory`, i.e. the folder containing the running assembly — not the process working directory and not the repository root (`src/CryBits.Persistence/Directories.cs:6`; `src/CryBits.Client.Framework/Constants/Directories.cs:9`). The comment in the client copy states this explicitly (`Constants/Directories.cs:8`).

Build output folders (all `Debug|AnyCPU` only):

| Output folder | Projects | What lands there |
| --- | --- | --- |
| `Build/Server/` | `CryBits.Server` (`CryBits.Server.csproj:16`) | Server exe/dll, `data.db`, `Content/`, `runtimes/`, and copies of every referenced assembly (`CryBits.Host.dll`, `CryBits.Persistence.dll`, `CryBits.Definitions.dll`, `linq2db.dll`, `BCrypt-Net-Next.dll`, `SQLitePCLRaw.*`, Microsoft.Extensions.*) |
| `Build/Definitions/` | `CryBits.Definitions` (`:10`) | `CryBits.Definitions.dll`, MemoryPack |
| `Build/Persistence/` | `CryBits.Persistence` (`:10`) | `CryBits.Persistence.dll`, `linq2db.dll`, `Microsoft.Data.Sqlite.dll`, `SQLitePCLRaw.*` |
| `Build/Protocol/` | `CryBits.Protocol` (`:10`) | Protocol assembly |
| `Build/Simulation/` | `CryBits.Simulation` (`:10`) | Simulation assembly |
| `Build/Transport/` | `CryBits.Transport` (`:10`) | Transport assembly |
| `Build/Client.Framework/` | `CryBits.Client.Framework` (`:8`) | Client framework assembly |
| `Build/Client and Editors/` | `CryBits.Client` (`:15`), `CryBits.Client.Launcher` (`:16`), `CryBits.Editors` (`:17`) | Three executables in one folder, plus `Data/`, `Graphics/`, `Audio/`, `Content/`, `runtimes/` |

`Directory.Build.props` sets `<TargetFramework>net11.0</TargetFramework>` for every project. Stale `net10.0` subfolders and a parallel `Build/Server/net10.0/Content` tree also exist in the working copy; they are not produced by the current target framework. `Build/` is git-ignored (`.gitignore:26`).

#### `CryBits.Persistence.Directories` paths

| Member | Absolute path (server assembly) | Kind | Creates |
| --- | --- | --- | --- |
| `Content` | `<BaseDir>/Content` | directory | yes (`Directories.cs:16`) |
| `Database` | `<BaseDir>/data.db` | file | parent dir yes (`Directories.cs:15`) |

#### `CryBits.Client.Framework.Constants.Directories` paths

Base: `<BaseDir>` = `Build/Client and Editors/net11.0` for client, launcher, and editors.

| Member | Relative path | Kind | Created by `Create()` |
| --- | --- | --- | --- |
| `Format` | `.json` (const) | — | — |
| `EditorOptions` | `Data/Editors/Options.json` | file | `Data/Editors` |
| `Sounds` | `Audio/Sounds` | directory | yes |
| `Musics` | `Audio/Musics` | directory | yes |
| `Fonts` | `Graphics/Fonts` | directory | yes |
| `Options` | `Data/Options.json` | file | `Data` |
| `UiTheme` | `Data/UI` | directory | yes |
| `ToolsData` (private) | `Data/Tools.json` | file | `Data` |
| `MapsData` (private) | `Data/Maps` | directory | yes |
| `Tiles` | `Data/Tiles` | directory | yes |
| `TexEquipments` | `Graphics/Interface/Equipments` | file | `Graphics/Interface` |
| `TexCharacters` | `Graphics/Characters` | directory | yes |
| `TexTiles` | `Graphics/Tiles` | directory | yes |
| `TexFaces` | `Graphics/Faces` | directory | yes |
| `TexPanoramas` | `Graphics/Panoramas` | directory | yes |
| `TexFogs` | `Graphics/Fogs` | directory | yes |
| `TexWeather` | `Graphics/Misc/Weather` | file | `Graphics/Misc` |
| `TexBlank` | `Graphics/Misc/Blank` | file | `Graphics/Misc` |
| `TexDirections` | `Graphics/Misc/Directions` | file | `Graphics/Misc` |
| `TexShadow` | `Graphics/Misc/Shadow` | file | `Graphics/Misc` |
| `TexBars` | `Graphics/Misc/Bars` | file | `Graphics/Misc` |
| `TexBarsPanel` | `Graphics/Misc/Bars_Panel` | file | `Graphics/Misc` |
| `TexLights` | `Graphics/Lights` | directory | yes |
| `TexItems` | `Graphics/Items` | directory | yes |
| `TexGrid` | `Graphics/Misc/Grid` | file | `Graphics/Misc` |
| `TexBlood` | `Graphics/Misc/Blood` | file | `Graphics/Misc` |
| `TexPartyBars` | `Graphics/Misc/Party_Bars` | file | `Graphics/Misc` |
| `TexTransparent` | `Graphics/Misc/Transparent` | file | `Graphics/Misc` |

`Constants/Directories.cs:12-39`; `Create()` at `42-71`. `Create()` is called by the client launcher (`LauncherApp.cs:27`), the editors (`src/CryBits.Editors/Program.cs:22`), and the server calls the *other* `Directories.Create()` (`Server.cs:42`).

Because the client and editors share one output folder, they share the same `Data/Options.json`, `Data/UI/`, and `Data/Tiles/`. The `Content/` folder under the client output is written by the client at runtime (`MapHandler.cs:61`) and is independent of the server's `Content/` folder.

### 7.2 SQLite schema

The schema is defined exclusively by linq2db mapping attributes on the two model classes (`AccountModel.cs:5-10`, `CharacterModel.cs:5-13`); there is no raw DDL in the repository and no fluent mapping. `SchemaBootstrap.EnsureCreated` creates the tables at startup (`SchemaBootstrap.cs:11-12`).

Actual schema as created by linq2db 6.5.0 against `Build/Server/net11.0/data.db` (whitespace reformatted; column types and constraints verbatim from `.schema`):

```sql
CREATE TABLE [accounts]
(
    [Username]     NVarChar(255) NOT NULL,
    [PasswordHash] NVarChar(255) NOT NULL,
    [Access]       TinyInt       NOT NULL,
    CONSTRAINT [PK_accounts] PRIMARY KEY ([Username])
);

CREATE TABLE [characters]
(
    [Account]     NVarChar(255) NOT NULL,
    [Name]        NVarChar(255) NOT NULL,
    [texture_num] SmallInt      NOT NULL,
    [Data]        NVarChar(255) NOT NULL,
    [created_at]  NVarChar(255) NOT NULL,
    [updated_at]  NVarChar(255) NOT NULL,
    CONSTRAINT [PK_characters] PRIMARY KEY ([Account], [Name])
);
```

#### `accounts`

| Column | Declared type | Null | Key | Written by | Read by |
| --- | --- | --- | --- | --- | --- |
| `Username` | `NVarChar(255)` | NOT NULL | PK | `AuthService.Register` (`AuthService.cs:130-135`) | `AuthService.Connect` (`AuthService.cs:33`) |
| `PasswordHash` | `NVarChar(255)` | NOT NULL | — | same | `AuthService.Connect` (`AuthService.cs:50,54`) |
| `Access` | `TinyInt` | NOT NULL | — | same, as `(byte)session.Account.AccessLevel` = 0 | read into `AccessLevel` (`AuthService.cs:51`) |

#### `characters`

| Column | Declared type | Null | Key | Content |
| --- | --- | --- | --- | --- |
| `Account` | `NVarChar(255)` | NOT NULL | PK (1) | owning account username; no FK constraint to `accounts` |
| `Name` | `NVarChar(255)` | NOT NULL | PK (2) | character name, globally unique by `NameExists` check |
| `texture_num` | `SmallInt` | NOT NULL | — | duplicated out of the JSON `Character.TextureNum` for slot listing |
| `Data` | `NVarChar(255)` | NOT NULL | — | full `Character` JSON (see 7.3) |
| `created_at` | `NVarChar(255)` | NOT NULL | — | ISO-8601 round-trip (`"o"`) UTC string, preserved across saves |
| `updated_at` | `NVarChar(255)` | NOT NULL | — | same format, set on every save |

Indexes: only the implicit primary-key indexes `sqlite_autoindex_accounts_1` and `sqlite_autoindex_characters_1` exist (confirmed via `sqlite_master`); no secondary indexes are declared in code or present in the created database. There are no foreign keys, no triggers, no views, and no `sqlite_sequence` (no autoincrement column). `Data` is declared `NVarChar(255)` because linq2db's default string mapping fixes length 255; SQLite does not enforce declared lengths, so the stored JSON is not truncated by the engine.

Character JSON is produced from `CryBits.Definitions.Characters.Character` (`Character.cs:3-24`), which is a plain class (not `[MemoryPackable]`), so `System.Text.Json` emits every public property:

```json
{
  "name": "Hero",
  "classId": "…guid…",
  "gender": 0,
  "textureNum": 1,
  "level": 1,
  "experience": 0,
  "points": 0,
  "attributes": [15, 10, 3, 6, 12],
  "mapId": "…guid…",
  "x": 12,
  "y": 9,
  "direction": 1,
  "hp": 200,
  "mp": 50,
  "inventoryIds": ["…guid…", "00000000-0000-0000-0000-000000000000", "…29 more…"],
  "inventoryAmounts": [3, 0, "…28 more…"],
  "equipment": ["…guid…", "…4 more…"],
  "hotbarTypes": [0],
  "hotbarSlots": [0]
}
```

Field order follows declaration order; array contents are abbreviated above, but arrays are always serialized at their fixed lengths (`MaxInventory` = 30, `Equipment.Count` = 5, `MaxHotbar` = 10, `Attribute.Count` = 5) as filled by `WriteCharacterSave` (`CharacterService.cs:205-225`). Enums (`Gender`) are numeric because no `JsonStringEnumConverter` is registered.

### 7.3 Content storage (generic JSON per definition type)

Definitions are stored as individual files, not in SQLite and not in one shared table:

```
<BaseDir>/Content/
    Class/<guid>.json
    Item/<guid>.json
    Npc/<guid>.json
    Shop/<guid>.json
    Map/<guid>/manifest.json
    Map/<guid>/chunks/<x>_<y>.chunk
```

- Folder name = `typeof(T).Name` (`ContentRepository.cs:45-46`). For the five catalog types that yields `Class`, `Item`, `Npc`, `Shop`, `Map`.
- File name = `entity.Id.ToString() + ".json"` (`ContentRepository.cs:48-49`).
- `LoadAll<T>` globs `*.json` in that folder, deserializes each with `JsonConfig.Options`, skips null results, and yields (`ContentRepository.cs:19-29`). Enumeration order is the filesystem order from `DirectoryInfo.GetFiles`.
- `Save<T>` writes a single file with `File.WriteAllText`, creating the type directory first (`31-37`). `SaveAll` loops `Save` with no transaction and no deletion of files whose entities were removed (`39-43`).
- The five loaded types are named explicitly in `DataLoader.LoadAll` (`DataLoader.cs:23-33`) and stored in `DefinitionCatalog` dictionaries (`DefinitionCatalog.cs:11-15`).

Sample item file (verbatim from an existing build output):

```json
{
  "description": "A sturdy sword forged from iron.",
  "texture": 2,
  "type": 1,
  "stackable": false,
  "bind": 0,
  "rarity": 0,
  "reqLevel": 0,
  "reqClassId": null,
  "potionExperience": 0,
  "potionVital": [
    0,
    0
  ],
  "equipType": 0,
  "equipAttribute": [
    0,
    0,
    0,
    0,
    0
  ],
  "weaponDamage": 15,
  "id": "5232b1a3-051d-453f-b1af-4739b09ee9df",
  "name": "Iron Sword"
}
```

Serialization consequences of `JsonConfig.Options`, exactly:

| Concern | Behaviour | Evidence |
| --- | --- | --- |
| Property naming | camelCase on write; case-insensitive on read | `JsonConfig.cs:11-12` |
| Formatting | indented, no trailing newline | `JsonConfig.cs:10` |
| Enums | integers (no string-enum converter) | `JsonConfig.cs:13` — converter list contains only `PointConverter` |
| `Guid` | canonical lowercase string (System.Text.Json default) | no custom converter |
| `Guid?` null | written as `null` (no ignore condition set) | sample `"reqClassId": null` |
| `System.Drawing.Point` | `{"x":int,"y":int}` | `JsonConverters.cs:27-33` |
| Polymorphism | none configured in `JsonConfig`; `[MemoryPackUnion]` on `TileAttributeUnion` governs binary only | `src/CryBits.Definitions/Maps/TileAttribute.cs:5-11` |
| Inheritance in `Map` | `Chunks` dictionary is excluded via `[JsonIgnore]` | `src/CryBits.Definitions/Maps/Map.cs:19` |
| Base record defaults | `Definition.Id` and `Name` are serialized last (inherited properties after derived ones) | sample above |

The only polymorphic JSON in the codebase is the client UI DTO layer, which uses its own `[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]` (`InterfaceDtos.cs:10-25`) and therefore writes a `"$type": "Panel"`-style discriminator; it is not used for content or maps.

### 7.4 Map storage

A map is a directory, not a row:

| Path | Format | Content |
| --- | --- | --- |
| `Content/Map/<mapGuid>/manifest.json` | JSON via `JsonConfig` | `Map` record with `Chunks` emptied (`MapRepository.cs:30-32`): `moral`, `panorama`, `music`, `colorArgb`, `defaultWeather`, `defaultFog`, `defaultLighting`, `npc[]`, `id`, `name` |
| `Content/Map/<mapGuid>/chunks/{x}_{y}.chunk` | MemoryPack binary | One `MapChunk` (`X`, `Y`, `Version`, dense `TileData[,]`, nullable weather/fog/lighting overrides) |

Sample manifest (verbatim, existing build output; the manifest contains no chunk key):

```json
{
  "moral": 1,
  "panorama": 0,
  "music": "",
  "colorArgb": -1,
  "defaultWeather": 1,
  "defaultFog": { "texture": 1, "speedX": 10, "speedY": 5, "alpha": 100 },
  "defaultLighting": 100,
  "npc": [
    { "npcId": "65ee1108-…", "zone": 0, "spawn": true, "x": 5, "y": 9 }
  ],
  "id": "97ac3fbd-fba6-460e-9b56-a61a59500330",
  "name": "Starting Village"
}
```

Tile encoding is **dense MemoryPack over the full 2D array — no run-length encoding, no compression, no per-layer split**. `SaveMap` calls `MemoryPackSerializer.Serialize(chunk)` (`MapRepository.cs:37`); the chunk's `Tiles` is `TileData[,]` (`MapChunk.cs:10`). A 32×32 chunk (1,024 tiles, `ChunkGrid.ChunkSize = 32` at `src/CryBits.Simulation/Spatial/ChunkGrid.cs:12`) occupies 19,493 bytes in existing build output (≈19 bytes/tile), and the leading bytes contain the version `1` and dimension prefixes `0x20,0x00,0x00,0x00` twice (32, 32). Empty/null `Tiles` is permitted (`MapChunk.cs:10`); such chunks produce a manifest-only map directory with an empty `chunks/`.

Loading derives chunk coordinates from file names, not from payload: the name is split on `_`, both parts parsed as `short`, and malformed names are skipped (`MapRepository.cs:71-82`). Deserialization failures yield `null` and are skipped (`79-81`).

Chunk files on the wire use the same binary shape: `ChunkPayload.TileData` is `MemoryPackSerializer.Serialize(mapChunk.Tiles)` (`src/CryBits.Host/Replication/ChunkPayloadBuilder.cs:27`), and the client deserializes `TileData[,]` from that byte array (`MapHandler.cs:87`). `MapChunk.Version` is incremented in the editors on every tile edit (`src/CryBits.Editors/Forms/Maps/Panes/MapCanvasPane.axaml.cs:174`, `MapChunk.WithNextVersion`, `MapChunk.cs:19`); it is carried on `ChunkPayload` and `ChunkRevisionPacket` but is not otherwise derived from a clock or hash.

### 7.5 Client-side and editor-side data

| Store | Path | Format | Written by | Read by |
| --- | --- | --- | --- | --- |
| Client/editor options | `Data/Options.json` | JSON (`JsonConfig`), camelCase | `OptionsRepository.Write()` on option toggles and login (`src/CryBits.Client/UI/Menu/Views/OptionsView.cs:50-58`, `src/CryBits.Client/UI/Game/Views/OptionsView.cs:44-82`, `src/CryBits.Client/UI/Menu/Views/LoginView.cs:52-58`, `ToolbarPane.axaml.cs:314,322`, `src/CryBits.Editors/Forms/Login/LoginViewModel.cs:41,46`) | `OptionsRepository.Read()` at launcher and editor startup (`LauncherApp.cs:28`, `Editors/Program.cs:23`) |
| UI layout | `Data/UI/Layout.json` | JSON DTO graph with `$type` | `InterfaceRepository.Save` from the UI layout editor (`EditorUILayoutViewModel.cs:108`) | `InterfaceRepository.Load` at client UI startup (`UiContext.cs:63`) and editor load (`EditorUILayoutViewModel.cs:47`) |
| Tile metadata | `Data/Tiles/{index}.json` | JSON of `Client.Framework.Entities.Tile.Tile` (`Width`, `Height`, `Data[,]` of `{attribute, block[]}`) | `TileRepository.WriteAll()` from the tile editor's Save command (`TileEditorViewModel.cs:42`) | `TileRepository.ReadAll()` — no caller in `src` |
| Map cache | `Content/Map/<guid>/…` | same manifest/chunk format as server | `MapHandler.Map` on every received map (`MapHandler.cs:61`) | `MapHandler.MapRevision` (`MapHandler.cs:34`) |
| Editor per-tool options | `Data/Editors/Options.json` | — | no writer found | no reader found |
| Legacy UI/tools layout | `Data/Tools.json` | older DTO shape (`type`, `textureNum`) | no writer found | no reader found |
| Legacy map scratch | `Data/Maps/` | — | no writer found | no reader found |

`InterfaceRepository` uses its own options, separate from `JsonConfig` (`InterfaceRepository.cs:10-16`): indented, camelCase, case-insensitive, and `DefaultIgnoreCondition = WhenWritingNull | WhenWritingDefault`. Consequences: null and default-valued members are omitted on write, and on read the C# property initializers supply defaults (e.g. `Visible = true`, `Anchor = "TopLeft"`), so a value equal to the CLR default is not round-tripped distinctly. This options set does **not** include `PointConverter`.

The tile JSON store is keyed by tileset index starting at 1; `ReadAll` allocates `Tile[Textures.Tiles.Count]` and reads indices `1..Count-1`, synthesizing and writing a fresh `Tile` when the file is missing (`TileRepository.cs:11-32`). `WriteAll` iterates `Tile.List` (`34-37`). Both `Directories.Tiles` and the generated files are absent from the current build output.

### 7.6 Data ownership summary

| Data type | Owner (project) | Storage medium | Format | Loaded by | Saved by | Save trigger |
| --- | --- | --- | --- | --- | --- | --- |
| Accounts | `CryBits.Host` (`AuthService`) | `data.db` / `accounts` table | SQLite row | `AccountRepository.Find` | `AccountRepository.Save` | Registration only |
| Password hashes | `CryBits.Host` (`AuthService`, BCrypt) | same row | BCrypt string | `AuthService.Connect` | `AuthService.Register` | Registration only |
| Access levels | `CryBits.Host` session | in-memory (DB column exists) | `Access` enum | `AuthService.Connect` (`AuthService.cs:51`) | never after insert | none |
| Characters | `CryBits.Host` (`CharacterService`) | `data.db` / `characters` table | row + JSON `Data` | `CharacterRepository.Find`/`GetSlots` | `CharacterRepository.Save` | Create, leave/disconnect, host shutdown, delete |
| Character list for select screen | `CryBits.Host` | in-memory `Account.Characters` | `CharacterSlot` structs | `AuthService.Connect` via `GetSlots` | `CharacterService.CharacterDelete` (removes in memory) | login/delete |
| Content definitions (classes, items, NPCs, shops) | `CryBits.Definitions` types, owned by server | `Content/<Type>/<guid>.json` | JSON | `ContentRepository.LoadAll<T>` at startup | `ContentRepository.SaveAll` | editor "write" packets |
| Maps (metadata + NPC placements) | `CryBits.Definitions.Maps.Map` | `Content/Map/<guid>/manifest.json` | JSON | `MapRepository.LoadMap`/`LoadAllMaps` | `MapRepository.SaveMap`/`SaveAllMaps` | editor `WriteMaps`, client map receipt, seed |
| Map tiles | `CryBits.Definitions.Maps.MapChunk` | `Content/Map/<guid>/chunks/{x}_{y}.chunk` | MemoryPack binary | `MapRepository.LoadMap` | `MapRepository.SaveMap` | same as maps |
| Server config (`ServerConfig`) | `CryBits.Definitions.Globals` | not read from disk during startup | defaults only | none | none | none |
| Client options | `CryBits.Client.Framework` | `Data/Options.json` | JSON | `OptionsRepository.Read` | `OptionsRepository.Write` | each option change / login |
| UI layout | `CryBits.Client.Framework` | `Data/UI/Layout.json` | JSON (`$type` polymorphic) | `InterfaceRepository.Load` | `InterfaceRepository.Save` | editor save |
| Tile metadata | `CryBits.Client.Framework` | `Data/Tiles/{i}.json` | JSON | `TileRepository.ReadAll` (no caller) | `TileRepository.WriteAll` | editor tile save |
| Client map cache | `CryBits.Client` | `Content/Map/<guid>/…` | JSON + MemoryPack | `MapRepository.LoadMap` | `MapRepository.SaveMap` | each received map |
| Runtime simulation state | `CryBits.Simulation` | memory only | components | — | — | — |

### 7.7 State that is not persisted

The following are absent from every storage medium and are lost on process restart:

- All `CryBits.Simulation` component state except the subset copied into `Character` on leave: position, level, experience, points, attributes, HP/MP, inventory, equipment, hotbar (`CharacterService.cs:177-225`). Aggro, cooldowns, active buffs/effects, movement animation state, and tick counters are never written.
- World entities, spawned NPC instances, ground items, and map runtime instances (`WorldInitializer.Initialize` rebuilds `World.MapDefs` from the catalog each start, `WorldInitializer.cs:10-16`).
- Party and trade state (`PartyService`, `TradeService` hold it in memory).
- `Access` changes made via `DefineAccessCommand` (`DefineAccessCommand.cs:30`); `AuthService.Connect` also overwrites `session.Account.AccessLevel` with `Access.Administrator` after reading the DB value (`AuthService.cs:61`).
- `ServerConfig` values: `Globals.Config` is initialized to `new()` defaults (`Globals.cs:6`) and no code loads `settings.json`, despite the XML comment (`ServerConfig.cs:5`). Effective defaults include `Port = 7001`, `MaxPlayers = 15`, `MaxCharacters = 3`.
- Client `Tile.List` contents and any tile edits unless the editor's Save command runs; `Data/Tiles` is empty in the current output.
- Chat history, combat logs, and metrics.
- Online/offline flags and reconnect tokens.

### 7.8 Server/client database sharing

The server database path is hard-coded to `<server BaseDir>/data.db` (`Directories.cs:10`, `Program.cs:74`); the offline host uses `<client BaseDir>/Data/crybits.db` (`EmbeddedHostRunner.cs:57`). No configuration setting, environment variable, or command-line option changes either path, and the two paths differ because the assemblies live in different output folders. A server and client launched from the same folder would therefore use the same file, but no code path does this. The content tree is likewise per-assembly: server writes `Build/Server/net11.0/Content`, client caches into `Build/Client and Editors/net11.0/Content`.

## 8. Contracts & Boundaries

Public surface consumed outside the project:

```csharp
// CryBits.Persistence
public static class Directories { Content; Database; Create(); }
public static class SchemaBootstrap { EnsureCreated(DataConnection db); }
public sealed class AccountModel { Username; PasswordHash; Access; }
public sealed class CharacterModel { Account; Name; TextureNum; Data; CreatedAt; UpdatedAt; }
public sealed class AccountRepository(DataConnection db);
public sealed class CharacterRepository(DataConnection db);
public class ContentRepository;
public sealed class MapRepository;
public static class JsonConfig { Options; }
public class PointConverter : JsonConverter<Point>;
```

```csharp
// CryBits.Client.Framework
public static class Constants.Directories { /* 25 public paths + 2 private */ Create(); }
public sealed class Options { static Instance; /* 10 flags */ }
public static class Persistence.Repositories.OptionsRepository { Read(); Write(); }
public static class Persistence.Repositories.InterfaceRepository { Load(path); Save(path, layout); }
public static class Persistence.Repositories.TileRepository { ReadAll(); WriteAll(); Write(byte); }
public sealed class Persistence.Dtos.UILayout { List<PanelElement> Screens; }
public abstract class Persistence.Dtos.Element { /* 15 registered subtypes */ }
```

Boundary notes:

- `ContentRepository` is unsealed and parameterless, so `SeedCommand` can `new ContentRepository()` without DI (`SeedCommand.cs:291`); `MapRepository` is sealed but has a public parameterless and a `DirectoryInfo` constructor (`MapRepository.cs:16-21`).
- `MapRepository` exposes `DirectoryInfo MapsDirectory` publicly; `ContentRepository` exposes `DirectoryFor<T>()` publicly, leaking the directory layout to callers.
- `JsonConfig.Options` is a mutable public `JsonSerializerOptions` singleton; any caller can mutate it process-wide.
- Only the server and offline host construct `DataConnection`; clients never reference `DataConnection` types except through project references.
- `CryBits.Persistence` references `System.Drawing` (`JsonConverters.cs:1`) and `MemoryPack` (through `MapRepository.cs:3`) even though `MemoryPack` is not a declared package of the project — it flows transitively from `CryBits.Definitions` (`CryBits.Definitions.csproj:15-17`).
- No interface abstracts the repositories; all consumers depend on concrete classes.

## 9. Configuration & Tunables

| Setting | Location | Default | Effect |
| --- | --- | --- | --- |
| Storage root | `Directories.cs:6` / `Constants/Directories.cs:9` | `AppContext.BaseDirectory` | All persistence paths; not overridable |
| Server DB file | `Directories.cs:10` | `<BaseDir>/data.db` | SQLite database location |
| Content root | `Directories.cs:9` | `<BaseDir>/Content` | Definitions and maps |
| Offline DB file | `EmbeddedHostRunner.cs:57` | `<BaseDir>/Data/crybits.db` | Offline account/character store |
| WAL mode | `Program.cs:77` | `journal_mode=WAL` | Persistent DB property; not set by offline host |
| Content file extension | `ContentRepository.cs:9` | `.json` | Glob filter for `LoadAll` |
| Map manifest name | `MapRepository.cs:10` | `manifest.json` | One per map dir |
| Chunk extension | `MapRepository.cs:11` | `.chunk` | One per chunk |
| Chunk directory | `MapRepository.cs:12` | `chunks` | Chunk file container |
| Client data extension | `Constants/Directories.cs:6` | `.json` | Options/Tiles suffix |
| UI layout file | `UiContext.cs:63`, `EditorUILayoutViewModel.cs:44` | `Data/UI/Layout.json` | UI screen definitions |
| Timestamp format | `CharacterRepository.cs:29` | `DateTime.UtcNow.ToString("o")` | `created_at`/`updated_at` text |
| Inventory size | `Globals.cs:12` | 30 | Array length in persisted `Character` |
| Hotbar size | `Globals.cs:14` | 10 | Array length in persisted `Character` |
| Chunk size | `ChunkGrid.cs:12`, `MapMath.cs:7` | 32 tiles | Chunk grid dimension; duplicated constant |
| SQLite provider | `Program.cs:82-83` | `SQLiteProvider.Microsoft` | linq2db provider |
| Package versions | `Directory.Packages.props:15-19` | linq2db 6.5.0, Microsoft.Data.Sqlite 11.0.0-rc.2.26504.105, SQLitePCLRaw 3.0.5 | Driver stack |
| Port / player limits | `ServerConfig.cs:11-19` | 7001 / 15 / 3 characters | Effective values are the C# defaults (no `settings.json` loader) |

## 10. Extension Points

**Add a new persisted definition type**

1. Create a `record` deriving from `CryBits.Definitions.Common.Definition` with `[MemoryPackable]`.
2. Add a `Dictionary<Guid,T>` property to `DefinitionCatalog` (`DefinitionCatalog.cs:11-15`).
3. Add `catalog.X = contentRepository.LoadAll<X>().ToDictionary(x => x.Id, x => x);` to `DataLoader.LoadAll` (`DataLoader.cs:23-33`).
4. Add a `WriteXPacket`/`RequestXPacket` handler pair in `ContentService` mirroring `WriteItems`/`RequestItems` (`ContentService.cs:82-95,151-155`), calling `contentRepository.SaveAll(catalog.X.Values)`.
5. Keep the type name free of characters invalid in a directory name — the folder is `Content/<typeof(T).Name>/` (`ContentRepository.cs:46`).

No schema change is needed; new content types are new directories automatically.

**Add a new SQLite table**

1. Add a model class in `CryBits.Persistence/Models` with `[Table("…")]`, `[PrimaryKey]`, `[Column]`, `[NotNull]` as in `CharacterModel.cs:5-13`.
2. Add `db.CreateTable<NewModel>(tableOptions: TableOptions.CheckExistence);` to `SchemaBootstrap.EnsureCreated` (`SchemaBootstrap.cs:11-12`).
3. Add a repository taking `DataConnection` in its primary constructor (pattern: `AccountRepository.cs:7`).
4. Register it with `services.AddSingleton<NewRepository>();` in `Program.cs:86-89`.
5. For the offline host, construct it manually alongside `AccountRepository`/`CharacterRepository` (`EmbeddedHostRunner.cs:63-64`).

**Add a new client-side data file**

1. Add a `FileInfo`/`DirectoryInfo` to `Constants/Directories` and a creation call in `Create()` (`Constants/Directories.cs:12-71`).
2. Add a static repository that serializes through either `JsonConfig.Options` or a private options set, following `OptionsRepository` (`OptionsRepository.cs:10-28`) or `InterfaceRepository` (`InterfaceRepository.cs:18-31`).
3. Call it from `LauncherApp` (`LauncherApp.cs:27-28`) and/or `Editors/Program.cs` (`22-23`) if it must exist at startup.

**Add a new UI element type to the layout format**

1. Add a subclass of `Element` in `InterfaceDtos.cs`.
2. Register it with `[JsonDerivedType(typeof(NewElement), "NewElement")]` on `Element` (`InterfaceDtos.cs:10-25`); the string tag is the persisted `$type` value.

## 11. Cross-Cutting Observations

1. **Two `Directories` classes with the same simple name.** `CryBits.Persistence.Directories` (`Persistence/Directories.cs:3`) and `CryBits.Client.Framework.Constants.Directories` (`Constants/Directories.cs:3`) both anchor on `AppContext.BaseDirectory` but declare disjoint path sets and separate `Create()` methods. The client has no `Content` member, yet client code writes content through `CryBits.Persistence.Directories.Content` via `MapRepository`'s default constructor (`MapRepository.cs:16`), so the client's content root is defined by the Persistence class.
2. **Content root is per-assembly, not per-repository.** The same `ContentRepository` type reads `Build/Server/net11.0/Content` in the server and `Build/Client and Editors/net11.0/Content` in the offline host, because `AppContext.BaseDirectory` differs (`Directories.cs:6`).
3. **Three executables share one output directory.** `CryBits.Client`, `CryBits.Client.Launcher`, and `CryBits.Editors` all target `../../Build/Client and Editors/` (`CryBits.Client.csproj:15`, `CryBits.Client.Launcher.csproj:16`, `CryBits.Editors.csproj:17`), so `Data/Options.json`, `Data/UI/Layout.json`, and `Data/Tiles` are shared by the client and the editors.
4. **Save cadence is event-driven only.** Characters are saved on create, on `Leave`, and on host shutdown — never on a timer (`CharacterService.cs:104,157,227`; `Server.cs:81`). A process kill loses every change since the last leave. Accounts are written once at registration (`AuthService.cs:130`).
5. **There is no migration system.** Schema creation is `CREATE TABLE IF NOT EXISTS` via `TableOptions.CheckExistence` (`SchemaBootstrap.cs:11-12`); there are no migration files, no version table, no `ALTER TABLE` path, and no schema hash. A pre-existing `accounts`/`characters` table is used as-is regardless of column drift.
6. **No transactions or batching anywhere.** `SaveAll` issues one `File.WriteAllText` per entity (`ContentRepository.cs:39-43`); `SaveAllMaps` one manifest plus one `WriteAllBytes` per chunk per map (`MapRepository.cs:41-55`); linq2db calls are single statements. No `BeginTransaction`/`BulkCopy` call exists in `src`.
7. **Repository calls run on the tick thread.** Packet handlers are invoked from `Transport.Poll()` inside `WorldHost.Tick()` (`WorldHost.cs:51`), so `ContentService.WriteMaps` (`ContentService.cs:48`) and `CharacterService.CreateCharacter` (`CharacterService.cs:104`) block the simulation tick for the duration of disk/database I/O. The console thread separately runs `SeedCommand`, which writes files with no coordination (`SeedCommand.cs:291-297`).
8. **One `DataConnection` instance is shared by all repositories** (`Program.cs:81-83`, `Program.cs:86-87`), with no lock, queue, or transaction around it.
9. **The WAL `SqliteConnection` instance and the linq2db connection are distinct.** The singleton `SqliteConnection` is opened only to execute `PRAGMA journal_mode=WAL` (`Program.cs:71-80`); `DataConnection` is constructed from its connection string (`Program.cs:81-83`), so linq2db opens a separate physical connection.
10. **`characters.Data` is declared `NVarChar(255)` while holding multi-kilobyte JSON.** The declared length comes from linq2db's default string mapping; SQLite does not enforce it, and `WriteCharacterSave` fills 30 inventory slots, 10 hotbar slots, and equipment arrays (`CharacterService.cs:205-225`).
11. **`Access` is written but never updated.** `AuthService.Register` inserts `Access = 0` (`AuthService.cs:130-135`); `DefineAccessCommand` mutates only the live session (`DefineAccessCommand.cs:30`); `AuthService.Connect` reads the column and then unconditionally sets `AccessLevel = Access.Administrator` (`AuthService.cs:51,61`).
12. **`ContentRepository.SaveAll` never deletes removed entities, but `MapRepository.SaveAllMaps` does.** Stale definition JSON survives a save (`ContentRepository.cs:39-43`), whereas stale map directories are deleted recursively (`MapRepository.cs:50-54`).
13. **`SaveMap` does not prune stale chunk files.** Removing a chunk from a map leaves its `.chunk` file on disk; `LoadMap` re-adds every parseable file (`MapRepository.cs:23-39,69-82`).
14. **Two independent JSON option sets with different semantics.** `JsonConfig.Options` (case-insensitive, indented, `PointConverter`, no ignore condition) versus `InterfaceRepository.JsonOptions` (adds `WhenWritingNull | WhenWritingDefault`, no `PointConverter`) — `JsonConfig.cs:8-14`, `InterfaceRepository.cs:10-16`.
15. **`ContentRepository.Load(Guid)` and `TileRepository.ReadAll()` have no callers in `src`.** Both are fully implemented (`ContentRepository.cs:11-17`, `TileRepository.cs:11-16`).
16. **`Tile.List` is never populated by production code.** It is a public static array (`Entities/Tile/Tile.cs:12`) that editors index (`TileRenderer.cs:53-79`) and only assign into via the tile editor's Clear command (`TileEditorViewModel.cs:51`); `TileRepository.ReadAll`, which would populate it, is unreferenced. `Data/Tiles` is empty in the current build.
17. **Two path constants are defined but unused by any reader or writer:** `Data/Maps` and `Data/Tools.json` are created by `Create()` (`Constants/Directories.cs:18,20,50,52`) but have no producer or consumer in `src`. `Data/Tools.json` on disk still contains the older `{ "screens": [ { "type": "Panel", "textureNum": … } ] }` shape, whereas the live reader loads `Data/UI/Layout.json`.
18. **`Data/Editors/Options.json` is declared and its directory created but no code writes it** (`Constants/Directories.cs:12,44`).
19. **The client persists server maps locally on receipt.** `MapHandler.Map` calls `mapRepository.SaveMap(map)` (`MapHandler.cs:61`) on the tick thread, and `MapRevision` reloads from that cache before requesting the authoritative copy (`MapHandler.cs:34-45`).
20. **`ServerConfig`/`settings.json` is documented but not wired.** The XML comment claims `settings.json` load/persist (`ServerConfig.cs:5`), and `Directories` has no `settings.json` path; no loader or writer exists, so `Globals.Config` remains at defaults (`Globals.cs:6`). `Server.cs:53` reads those defaults for the listen port.
21. **`ChunkSize = 32` is duplicated** in `CryBits.Simulation.Spatial.ChunkGrid` (`ChunkGrid.cs:12`) and in the editors' `MapMath` (`src/CryBits.Editors/Forms/Maps/MapMath.cs:7`); the definitions layer itself carries no chunk-size constant.
22. **`Character` is the only major persisted aggregate that is not `[MemoryPackable]`**, so its storage format is JSON while maps and content wire payloads are MemoryPack (`Character.cs:3`, `MapChunk.cs:5`, `Definition.cs:5`).
23. **Timestamps are strings, not SQLite date types** (`CharacterModel.cs:12-13`, `CharacterRepository.cs:29,40`), stored in ISO-8601 round-trip form and compared only by `FirstOrDefault` on the composite key, never sorted server-side.
24. **The offline host does not enable WAL.** `EmbeddedHostRunner.cs:57-61` opens the SQLite file and creates the schema but issues no `PRAGMA journal_mode=WAL`, unlike the server path.

## 12. Open Questions

- **Was `settings.json` loading removed or never added?** `ServerConfig.cs:5` and `Globals.cs:5` describe a loader; no `File.ReadAllText`/`JsonSerializer` call in `src` references a settings file. `src/CryBits.Server/Program.cs` and `src/CryBits.Host` would be the places to confirm intent.
- **Is the client map cache intended to be durable?** `MapHandler.Map` writes into the shared `Content/Map` tree (`MapHandler.cs:61`), which is also the server's content layout but under a different base directory; nothing marks these as temporary, and no cleanup prunes them.
- **How should map deletions propagate to the client cache?** `SaveAllMaps` deletes stale map directories on the server (`MapRepository.cs:50-54`); no equivalent client-side pruning exists.
- **Is `Access` supposed to persist?** The column exists and is read (`AuthService.cs:51`) but is overwritten in memory at login (`61`) and never updated after registration; whether `DefineAccessCommand` was intended to write it is not answerable from `src`.
- **What initializes `Tile.List` in a shipping client?** No call to `TileRepository.ReadAll` exists; `src/CryBits.Client.Launcher/LauncherApp.cs` and `src/CryBits.Client/Core/GameSession.cs` are the plausible sites.
- **Are `Data/Tools.json`, `Data/Maps`, and `Data/Editors/Options.json` vestigial?** They are created and, in the `Tools.json` case, present on disk with an older schema, but no code in `src` reads or writes them.
- **Should the offline host use the same database file as the server?** It uses `Data/crybits.db` (`EmbeddedHostRunner.cs:57`) while the server uses `data.db` (`Directories.cs:10`); the reason for the divergence is not recorded in code.
