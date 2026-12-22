# Build & Project Graph

## 1. Purpose & Scope

This document describes the physical build: the eleven C# projects under `src/`, their real `ProjectReference` edges, their NuGet dependencies and central versions, the MSBuild property set inherited from `Directory.Build.props` / `Directory.Packages.props`, the `Build/` output tree, the executable launch matrix, and the single GitHub Actions workflow that compiles the solution.

It is not responsible for describing runtime behavior inside any one project (see the subsystem documents), for design intent behind the layering, or for release packaging/publishing (no publish pipeline exists in the repository).

Scope of files read for this document: `CryBits.slnx`, `Directory.Build.props`, `Directory.Packages.props`, `global.json`, `.editorconfig`, `.gitignore`, `README.md`, `LICENSE`, all of `.github/**`, all eleven `src/**/*.csproj`, the `Build/` directory tree, and the entry points `src/CryBits.Server/Program.cs`, `src/CryBits.Client.Launcher/Program.cs`, `src/CryBits.Editors/Program.cs`.

## 2. Position in the Architecture

The build is a single solution (`CryBits.slnx`, slnx XML format) containing one folder, `/src/`, and eleven projects. There is no `Directory.Build.targets`, no `nuget.config`, no `.config/dotnet-tools.json`, no build script (`Makefile`/`.ps1`/`.sh`), and no test project. Every build fact in this document is therefore derived from MSBuild files plus the checked-in `.slnx`.

Runtime processes produced by this build:

| Process | Produced by | Runs |
|---|---|---|
| Server | `CryBits.Server` (Exe) | Authoritative world host, UDP listener, SQLite persistence, console REPL |
| Client | `CryBits.Client.Launcher` (Exe) hosting `CryBits.Client` (Library) | Online client (connects to a server) or offline client (embeds the host in-process) |
| Editors | `CryBits.Editors` (Exe) | Avalonia desktop shell + SFML map/content editors, connects to a server as a client |

## 3. Key Concepts & Vocabulary

| Term | Definition | Where defined |
|---|---|---|
| `.slnx` | XML-format solution file (successor to `.sln`) consumed by `dotnet build`/`dotnet sln`. Contains `<Project Path=…>` entries with optional `<BuildDependency>` hints. | `CryBits.slnx:1-46` |
| BuildDependency hint | Solution-level ordering hint. It is metadata in the solution, not a compilation reference; the compiler reference set comes only from `<ProjectReference>` in each csproj. | `CryBits.slnx:8-15` |
| CPM | Central Package Management: `<PackageReference>` entries omit `Version`; the version lives once in `Directory.Packages.props` as `<PackageVersion>`. | `Directory.Packages.props:3`, e.g. `src/CryBits.Protocol/CryBits.Protocol.csproj:14` |
| Transitive pinning | `CentralPackageTransitivePinningEnabled` makes centrally-declared versions apply to transitive dependencies too. | `Directory.Packages.props:4` |
| Lock file | `packages.lock.json` written per project because `RestorePackagesWithLockFile=true`. Eleven files exist, one per project. | `Directory.Build.props:6` |
| Shared output folder | Multiple projects set the same `OutputPath` (`Build/Client and Editors/`); MSBuild appends the TFM, so all three land in `Build/Client and Editors/net11.0/`. | `src/CryBits.Client/CryBits.Client.csproj:15`, `src/CryBits.Client.Launcher/CryBits.Client.Launcher.csproj:16`, `src/CryBits.Editors/CryBits.Editors.csproj:17` |
| TFM | Target framework moniker. All projects are `net11.0`, set once in `Directory.Build.props`. | `Directory.Build.props:3` |
| Apphost | Native launcher executable generated per `OutputType=Exe` (e.g. `Build/Server/net11.0/CryBits.Server`). | observed in `Build/` |
| Prerelease SDK | `global.json` pins an `-rc.2` .NET 11 SDK with `allowPrerelease: true`. | `global.json:3-5` |
| `Build/` | Repo-root artifact directory used as `OutputPath` for ten of eleven projects. Entirely git-ignored. | `.gitignore:26` |

## 4. Directory & File Map

### 4.1 Repository root

| File | Lines | Responsibility |
|---|---|---|
| `CryBits.slnx` | 46 | Solution: one `/src/` folder, eleven project entries, `BuildDependency` hints on five of them. |
| `Directory.Build.props` | 15 | Solution-wide `TargetFramework`, `Nullable`, `ImplicitUsings`, lock-file restore, company/copyright/description, Debug `DebugType=embedded`. |
| `Directory.Packages.props` | 59 | Central package versions in nine labelled `ItemGroup`s (Networking, Security, Database, Serialization, Host infrastructure, Logging, Client, Editor, Tooling). |
| `global.json` | 7 | SDK pin `11.0.100-rc.2.26504.105`, `rollForward: latestFeature`, `allowPrerelease: true`. |
| `.editorconfig` | 107 | Formatting/whitespace rules and two naming styles (`pascal_case`, `begins_with_i`). No `dotnet_diagnostic.*` severity entries. |
| `.gitignore` | 341 | VisualStudio.gitignore derivative plus `Build/` (line 26), `[Ll]og/` (25), `*.log` (81), `.DS_Store` (338), `.opencode` (341), `Dev/`, `*.cd`. |
| `README.md` | 30 | Project blurb, version badge `0.8.0`, build-status badges, contributing/donation links. States the engine is "powered by SFML and Lidgren.Network". |
| `LICENSE` | 20 | MIT, "Copyright (c) 2026 Ricardo Dalarme de Oliveira Filho". |

### 4.2 `.github/`

| File | Lines | Responsibility |
|---|---|---|
| `.github/workflows/build.yml` | 29 | The only workflow. Builds the solution on `windows-latest` for pushes to `main`/`stable` and for pull requests. |
| `.github/dependabot.yml` | 9 | Weekly NuGet updates, max 5 open PRs, label `dependencies`, ecosystem directory `/`. |
| `.github/FUNDING.yml` | 1 | `github: ricardodalarme`. |

### 4.3 `src/` project folders

| Folder | `.cs` files | `.cs` lines | Notes |
|---|---|---|---|
| `src/CryBits.Definitions` | 42 | 614 | Domain model only, no logic projects referenced. |
| `src/CryBits.Protocol` | 23 | 492 | Packets + MemoryPack serialization + type registries. |
| `src/CryBits.Transport` | 6 | 239 | Transport abstractions, LiteNetLib UDP server transport, in-process loopback pair. |
| `src/CryBits.Simulation` | 90 | 3,118 | ECS world, components, intents, events, systems, formulas, spawners. |
| `src/CryBits.Persistence` | 10 | 321 | SQLite/linq2db repositories, schema bootstrap, JSON config. |
| `src/CryBits.Host` | 31 | 1,973 | Server composition root library: tick loop, dispatch, services, replication. |
| `src/CryBits.Server` | 8 | 759 | Executable host: generic host, DI registration, console commands. |
| `src/CryBits.Client.Framework` | 19 | 1,174 | Shared client/editor infrastructure (assets, audio, transport, UI primitives). |
| `src/CryBits.Client` | 113 | 6,098 | Game client library: rendering, systems, spawners, screens/views, handlers. |
| `src/CryBits.Client.Launcher` | 3 | 262 | Client executable: window loop, online/offline bootstrap. |
| `src/CryBits.Editors` | 65 | 6,167 | Avalonia editor executable. |

### 4.4 `Build/` tree (generated, not tracked)

```
Build/
├── Client and Editors/          # CryBits.Client + CryBits.Client.Launcher + CryBits.Editors
│   ├── net10.0/                 # stale artifacts from a previous TFM
│   └── net11.0/                 # 119 top-level entries at time of writing
│       ├── Audio/{Musics,Sounds}/
│       ├── Content/{Audio,Content,Data,Graphics,Map}/
│       ├── Data/{Editors,Maps,Tiles,UI}/ , Data/Options.json, Data/Tools.json
│       ├── Graphics/{Characters,Faces,Fogs,Fonts,Interface,Items,Lights,Misc,Panoramas,Tiles}/
│       ├── runtimes/            # SQLite native assets (31 RID folders)
│       ├── CryBits.Client.Launcher(.dll|.pdb|.deps.json|.runtimeconfig.json)  # apphost = executable
│       ├── CryBits.Editors(.dll|.pdb|.deps.json|.runtimeconfig.json)          # apphost = executable
│       └── CryBits.*.dll/.pdb   # Client, Client.Framework, Definitions, Host, Persistence, Protocol, Simulation, Transport
├── Client.Framework/net{10.0,11.0}/     # CryBits.Client.Framework.dll
├── Definitions/net{10.0,11.0}/          # CryBits.Definitions.dll
├── Persistence/net{10.0,11.0}/          # CryBits.Persistence.dll
├── Protocol/net{10.0,11.0}/             # CryBits.Protocol.dll
├── Server/net{10.0,11.0}/               # CryBits.Server apphost + 54 support files, empty Content/
├── Simulation/net{10.0,11.0}/           # CryBits.Simulation.dll
└── Transport/net{10.0,11.0}/            # CryBits.Transport.dll
```

Facts about this tree:

- `CryBits.Host` is the only project without an `OutputPath` override, so it builds to its own `src/CryBits.Host/bin/Debug/net11.0/` and has no folder under `Build/`.
- Ten projects write under `Build/<Name>/`; the TFM subfolder is appended by MSBuild, which is why the csproj `OutputPath` values end in a trailing slash.
- Three projects (`Client`, `Client.Launcher`, `Editors`) share `Build/Client and Editors/net11.0/`, so that folder contains two apphosts, all client/editor packages (Avalonia, Dock, Nox, PanAndZoom, Iguina, SFML, LiteNetLib, SQLite, MemoryPack), and copies of every referenced project DLL.
- Both `net10.0` and `net11.0` folders exist for all eight `Build/` subdirectories; the `net10.0` trees predate the `net11.0` target in `Directory.Build.props:3`.
- `git ls-files Build` returns zero entries: the whole tree is untracked and matched by `.gitignore:26` (`Build/`).
- The asset trees inside `Build/Client and Editors/net11.0/` (`Audio/`, `Content/`, `Data/`, `Graphics/`) are not produced by MSBuild: no csproj in the repo declares `CopyToOutputDirectory`, `None Update`, or `Content Include` items. They are placed out-of-band. The only MSBuild content item in the repo is `<AvaloniaResource Include="Assets/**" />` in `src/CryBits.Editors/CryBits.Editors.csproj:53`, which embeds editor resources into the assembly.
- `Build/Client and Editors/net11.0/Content/` contains a nested `Content/Content/{Audio,Graphics,Data}` copy in addition to `Content/{Audio,Graphics,Map,Data}` (observed layout, no producing target in source).
- `Build/Server/net11.0/Content/` exists but is empty; `appsettings.json` is **not** present in the server output (no copy rule exists).

## 5. Core Types

In a build document the "core types" are the projects. Each row is one MSBuild project.

### 5.1 Project table

| # | Project (dir) | `AssemblyName` | `OutputType` | Output path (Debug\|AnyCPU) | One-line responsibility |
|---|---|---|---|---|---|
| 1 | `src/CryBits.Definitions` | `CryBits.Definitions` | `Library` (`:4`) | `Build/Definitions/` (`:10`) | Pure data model: `Map`/`MapChunk`/`TileData`, items, NPCs, classes, shops, characters, `Globals`, `ServerConfig`, `DefinitionCatalog`. |
| 2 | `src/CryBits.Protocol` | `CryBits.Protocol` | `Library` (`:4`) | `Build/Protocol/` (`:10`) | MemoryPack wire contract: `IClientPacket`/`IServerPacket` packet records, `PacketSerializer`, `PacketHandlerAttribute`, `ComponentTypeRegistry`, `IntentRegistry`. |
| 3 | `src/CryBits.Transport` | `CryBits.Transport` | `Library` (`:4`) | `Build/Transport/` (`:10`) | `ITransport`/`IClientTransport` abstractions, `DeliveryChannel`, LiteNetLib-based `UdpTransport`, `LoopbackPair`/`LoopbackTransport`. |
| 4 | `src/CryBits.Simulation` | `CryBits.Simulation` | `Library` (`:4`) | `Build/Simulation/` (`:10`) | Server-authoritative ECS: `World`, component records, `TickPipeline`, 16 ordered systems, `IntentRegistry`, `SimulationConstants`. |
| 5 | `src/CryBits.Persistence` | `CryBits.Persistence` | `Library` (`:4`) | `Build/Persistence/` (`:10`) | linq2db + Microsoft.Data.Sqlite persistence: `AccountRepository`, `CharacterRepository`, `ContentRepository`, `MapRepository`, `SchemaBootstrap`, `JsonConfig`, `Directories`. |
| 6 | `src/CryBits.Host` | `CryBits.Host` | none → `Library` | **none** → `src/CryBits.Host/bin/Debug/net11.0/` | Server-side composition library: `WorldHost`, `TickDriver`, instance `PacketDispatcher`, `HostPipelineBuilder`, senders, `DeltaEncoder`/`InterestManager`/`EventFanout`/`DeltaReplicator`, `AuthService`/`CharacterService`/`ContentService`/`PartyService`/`TradeService`, `DataLoader`, `WorldInitializer`, logging setup. |
| 7 | `src/CryBits.Server` | `CryBits.Server` | `Exe` (`:4`) | `Build/Server/` (`:16`) | Server process: `Host.CreateDefaultBuilder`, DI graph, `IHostedService` `Server`, console REPL with `CommandLineParser` verbs. |
| 8 | `src/CryBits.Client.Framework` | `CryBits.Client.Framework` | none → `Library` | `Build/Client.Framework/` (`:8`) | Shared client/editor infrastructure: asset caches, `AudioManager`, `Directories`, client tile metadata, `Connection`/`PacketDispatcher`/`UdpClientTransport`, `Options`, JSON repositories, Iguina `Picture`/`SlotGrid`/`LayoutBuilder`. |
| 9 | `src/CryBits.Client` | `CryBits.Client` (`:11`) | none → `Library` | `Build/Client and Editors/` (`:15`) | Game client library: `Game`, `GameSession`, `SpriteBatch`, render pipeline, client systems, spawners, `UiContext` screens/views, packet handlers/senders, `SnapshotApplier`. |
| 10 | `src/CryBits.Client.Launcher` | `CryBits.Client.Launcher` (`:12`) | `Exe` (`:4`) | `Build/Client and Editors/` (`:16`) | Client process: window creation, frame loop, online (`UdpClientTransport`) or `--offline` (`EmbeddedHostRunner`) bootstrap. |
| 11 | `src/CryBits.Editors` | `CryBits.Editors` (`:12`) | `Exe` (`:4`, `StartupObject` `:21`) | `Build/Client and Editors/` (`:17`) | Avalonia + SFML editors: map editor/canvas, tile attribute editor, item/NPC/class/shop editors, UI layout editor (`xmmp` + `Layout.json`). |

`AssemblyVersion` is `0.8.0` in `Client.csproj:6`, `Client.Launcher.csproj:7`, `Editors.csproj:7`, `Server.csproj:7` and `Host.csproj:6`. `Definitions`, `Protocol`, `Transport`, `Simulation`, `Persistence` and `Client.Framework` do not set a version.

### 5.2 Real dependency graph

Read from the `<ProjectReference>` items in every csproj. Arrow means "references".

```
CryBits.Server (exe)  [csproj:26-29]
 ├─► CryBits.Host ──────────────► CryBits.Simulation ──► CryBits.Protocol ──► CryBits.Definitions
 │        │                    └─► CryBits.Persistence ─► CryBits.Definitions
 │        ├────────────────────► CryBits.Transport      (no project refs)
 │        ├────────────────────► CryBits.Protocol
 │        └────────────────────► CryBits.Definitions
 ├─► CryBits.Definitions
 ├─► CryBits.Protocol
 └─► CryBits.Transport

CryBits.Client.Launcher (exe)  [csproj:29-36]
 ├─► CryBits.Client ───────────► CryBits.Client.Framework ──► CryBits.Persistence ─► CryBits.Definitions
 │        │                    │                          ├─► CryBits.Protocol
 │        │                    │                          ├─► CryBits.Transport
 │        │                    │                          └─► CryBits.Definitions
 │        ├────────────────────► CryBits.Simulation
 │        ├────────────────────► CryBits.Persistence
 │        ├────────────────────► CryBits.Protocol
 │        ├────────────────────► CryBits.Transport
 │        └────────────────────► CryBits.Definitions
 ├─► CryBits.Client.Framework
 ├─► CryBits.Definitions
 ├─► CryBits.Protocol
 ├─► CryBits.Transport
 ├─► CryBits.Persistence
 ├─► CryBits.Host ─────────────► CryBits.Simulation, CryBits.Persistence, CryBits.Protocol,
 │                              CryBits.Transport, CryBits.Definitions
 └─► CryBits.Simulation

CryBits.Editors (exe)  [csproj:46-49]
 ├─► CryBits.Client.Framework ─► CryBits.Persistence, CryBits.Protocol, CryBits.Transport, CryBits.Definitions
 ├─► CryBits.Definitions
 ├─► CryBits.Protocol
 └─► CryBits.Transport

CryBits.Host (library)  [csproj:24-28]
 └─► CryBits.Definitions, CryBits.Protocol, CryBits.Transport, CryBits.Simulation, CryBits.Persistence

CryBits.Simulation (library) [csproj:18-19]  ─► CryBits.Definitions, CryBits.Protocol
CryBits.Protocol (library)   [csproj:18]     ─► CryBits.Definitions
CryBits.Transport (library)  [csproj:14]     ─► (none)
CryBits.Definitions (library)                ─► (none)
```

### 5.3 Adjacency table

| Project | Direct `ProjectReference`s | Referenced by |
|---|---|---|
| `CryBits.Definitions` | _none_ | Protocol, Simulation, Persistence, Host, Client.Framework, Client, Client.Launcher, Editors, Server |
| `CryBits.Transport` | _none_ | Host, Client.Framework, Client, Client.Launcher, Editors, Server |
| `CryBits.Protocol` | Definitions | Simulation, Host, Client.Framework, Client, Client.Launcher, Editors, Server |
| `CryBits.Simulation` | Definitions, Protocol | Host, Client, Client.Launcher |
| `CryBits.Persistence` | Definitions | Host, Client.Framework, Client, Client.Launcher |
| `CryBits.Host` | Definitions, Protocol, Transport, Simulation, Persistence | Server, Client.Launcher |
| `CryBits.Client.Framework` | Definitions, Protocol, Transport, Persistence | Client, Client.Launcher, Editors |
| `CryBits.Client` | Definitions, Protocol, Transport, Client.Framework, Persistence, Simulation | Client.Launcher |
| `CryBits.Client.Launcher` | Client, Definitions, Protocol, Transport, Client.Framework, Persistence, Host, Simulation | _none_ |
| `CryBits.Editors` | Definitions, Protocol, Transport, Client.Framework | _none_ |
| `CryBits.Server` | Host, Definitions, Protocol, Transport | _none_ |

### 5.4 Cycles and layering edges

- **Cycles:** none. Every edge above points to a project that does not (directly or transitively) reference back. The graph is a DAG with `Definitions` as the unique sink-less root.
- **Solution vs project mismatch:** `CryBits.slnx:41-43` lists three `BuildDependency` entries for `CryBits.Server` (`Host`, `Definitions`, `Protocol`) while the csproj also references `CryBits.Transport` (`src/CryBits.Server/CryBits.Server.csproj:29`). All other `BuildDependency` lists match their csproj reference sets exactly.
- **`Client.Framework → Persistence`** (`src/CryBits.Client.Framework/CryBits.Client.Framework.csproj:23`): a presentation/asset library references the SQLite data layer. The only consumed member is `CryBits.Persistence.Serialization.JsonConfig` (`OptionsRepository.cs:2,19,27`; `TileRepository.cs:4,31,47`). Consequence: linq2db, `Microsoft.Data.Sqlite` and `SQLitePCLRaw.bundle_e_sqlite3` are compiled/restored into the client and editor outputs.
- **`Client → Simulation`** (`src/CryBits.Client/CryBits.Client.csproj:33`): the client library compiles the server ECS (`Game.cs:13`, `GameSession`, `SnapshotApplier`, all `UI/Game/ViewModels/*`).
- **`Client → Persistence`** (`src/CryBits.Client/CryBits.Client.csproj:32`): used at `Core/GameSession.cs:27` and `Network/Handlers/MapHandler.cs:7` (`MapRepository`).
- **`Client.Launcher (Exe) → Host (Library)` and `→ Simulation`** (`CryBits.Client.Launcher.csproj:35-36`): an executable that links the entire server host library for `--offline` mode.
- **`Server → Persistence` and `→ Simulation` are implicit.** `src/CryBits.Server/CryBits.Server.csproj:26-29` references only Host, Definitions, Protocol, Transport, yet the compiler resolves `CryBits.Persistence` (`Server.cs:5`, `Program.cs:13-14`, `Commands/SeedCommand.cs:10`) and `CryBits.Simulation` (`Server.cs:6`, `Program.cs:18-19`) through Host's transitive references. `CryBits.Simulation` is used for `ComponentTypes.RegisterDefault()` (`Server.cs:49`), `CryBits.Persistence` for `Directories`, `SchemaBootstrap`, repositories and `DataLoader`-adjacent types.
- **`Editors → Persistence` is implicit too.** `CryBits.Editors.csproj:46-49` does not reference Persistence; it arrives transitively through `Client.Framework`. Editors source contains no `using CryBits.Persistence` (grep over `src/CryBits.Editors`), so this edge is currently unused by editor code.
- **`Simulation → Protocol`** (`src/CryBits.Simulation/CryBits.Simulation.csproj:19`): the domain simulation assembly depends on the wire-contract assembly (`IntentRegistry`, `ComponentTypeRegistry`, `IntentPacket`/component payload types).
- **`InternalsVisibleTo`** in `src/CryBits.Host/CryBits.Host.csproj:19-20` grants `CryBits.Server` and `CryBits.Client.Launcher` access to Host internals. This is what allows the launcher to use the internal `HostPipelineBuilder` (`src/CryBits.Host/HostPipelineBuilder.cs:15`) and the internal instance `Host.Network.PacketDispatcher` (`src/CryBits.Host/Network/PacketDispatcher.cs:11`).

## 6. Execution Model / Control Flow

### 6.1 MSBuild evaluation

```
dotnet build CryBits.slnx
  ├─ read global.json            → SDK 11.0.100-rc.2.26504.105 (prerelease, latestFeature roll-forward)
  ├─ read Directory.Build.props  → TFM net11.0, Nullable, ImplicitUsings, lock-file restore, DebugType=embedded
  ├─ read Directory.Packages.props → CPM + transitive pinning, all versions
  ├─ restore                      → reads/writes src/*/packages.lock.json
  └─ for each project (Debug|AnyCPU default)
       ├─ compile → OutputPath/$(TargetFramework)/  (except Host: bin/Debug/net11.0/)
       └─ Exe    → apphost + .runtimeconfig.json + .deps.json
```

`Configuration` defaults to `Debug`. Every `OutputPath` override is guarded by `Condition="'$(Configuration)|$(Platform)'=='Debug|AnyCPU'"`, so a `Release` build ignores `Build/` entirely and falls back to the SDK default `bin/Release/net11.0/`.

### 6.2 CI pipeline (`dotnet build` only)

```
push → main|stable ─┐
pull_request → opened|synchronize|reopened|ready_for_review ─┤
                                                              ▼
jobs.build  runs-on: [windows-latest]
 1. actions/checkout@v6
 2. actions/setup-dotnet@v5  dotnet-version: 11.0.x, dotnet-quality: preview
 3. dotnet build CryBits.slnx
```

| Aspect | Value | Citation |
|---|---|---|
| Workflow name | `Build` | `.github/workflows/build.yml:1` |
| Push branches | `main`, `stable` | `:4-7` |
| PR activity types | opened, synchronize, reopened, ready_for_review | `:9-14` |
| Runner | `windows-latest` only (matrix of one) | `:18` |
| SDK selection | `11.0.x` with `dotnet-quality: preview` (not the exact `global.json` pin) | `:25-26` |
| Build command | `dotnet build CryBits.slnx` (no `-c`, no `--no-restore`, no lock-file mode) | `:29` |
| Tests | none — no test step, no test project exists | — |
| Publish/package | none | — |
| Formatting/analyzers gate | none | — |
| Artifacts uploaded | none | — |

### 6.3 Runtime launch matrix

All paths are relative to the repository root and assume a Debug build.

| Executable | Command | Entry point | Working directory dependence | Network | Args / verbs |
|---|---|---|---|---|---|
| Server | `Build/Server/net11.0/CryBits.Server` (apphost) or `dotnet Build/Server/net11.0/CryBits.Server.dll` | top-level statements, `src/CryBits.Server/Program.cs:32-170` | `Content/` and `data.db` are resolved from `AppContext.BaseDirectory` (`src/CryBits.Persistence/Directories.cs:6-10`), so CWD is irrelevant for data; `Host.CreateDefaultBuilder` reads `appsettings.json` from the **current directory**, and that file is not copied to the output | UDP listener on `Config.Port` (default `7001`), `Config.MaxPlayers` (default 15) (`Server.cs:53-54`) | Console REPL: `help`, `defineaccess <playerName> <accessLevel>`, `seed [-f]` (`Program.cs:163-165`, `Commands/*.cs`). Host CLI args are forwarded to `Host.CreateDefaultBuilder(args)`. |
| Client (online) | `Build/Client and Editors/net11.0/CryBits.Client.Launcher` | `src/CryBits.Client.Launcher/Program.cs:3-4` | assets from `AppContext.BaseDirectory` (`Data/`, `Graphics/`, `Audio/`) | `UdpClientTransport.Connect("localhost", Config.Port, Config.GameName)` (`LauncherApp.cs:45-47`) | none (argument parsed only for the literal `--offline`) |
| Client (offline) | `… CryBits.Client.Launcher --offline` | same | same, plus `Data/crybits.db` created next to the exe (`EmbeddedHostRunner.cs:57`) | no sockets; `LoopbackPair` channels (`EmbeddedHostRunner.cs:46`), server started with port `0`, `maxPlayers` `1` (`:86`) | `--offline` |
| Editors | `Build/Client and Editors/net11.0/CryBits.Editors` | `src/CryBits.Editors/Program.cs:20-54`, `StartupObject` in csproj `:21` | assets and `Data/UI` from `AppContext.BaseDirectory` (`Program.cs:22-23`, `Directories.cs:12-39`) | `UdpClientTransport.Connect("localhost", Config.Port, Config.GameName)` (`Program.cs:29-31`) | none (`StartWithClassicDesktopLifetime([])`, `:52`) |
| Client library | _not launchable_ | — | — | — | `CryBits.Client` has no `OutputType=Exe` and no `Main`; it is loaded by the launcher |

Server-side configuration is not read from disk: `Definitions.Globals.Config` is a default-initialised static (`src/CryBits.Definitions/Globals.cs:6`), and no code assigns it from `settings.json` (grep over `src/` finds only the doc comment in `ServerConfig.cs:5` and `Globals.cs:5`). Effective defaults are therefore always `GameName="CryBits"`, `Port=7001`, `MaxPlayers=15` (`src/CryBits.Definitions/ServerConfig.cs:9-12`).

## 7. Data Model

### 7.1 Package inventory (every `PackageReference`, mapped to central version)

| Concern | Package | Version (Directory.Packages.props) | Referenced by |
|---|---|---|---|
| Networking | `LiteNetLib` | `2.1.4` (`:8`) | Transport, Host, Client, Client.Launcher, Editors |
| Security | `BCrypt.Net-Next` | `4.2.1` (`:12`) | Host |
| Database | `linq2db` | `6.5.0` (`:16`) | Persistence |
| Database | `Microsoft.Data.Sqlite` | `11.0.0-rc.2.26504.105` (`:17`) | Persistence |
| Database | `SQLitePCLRaw.bundle_e_sqlite3` | `3.0.5` (`:18`) | Persistence |
| Serialization | `MemoryPack` | `1.21.4` (`:22`) | Definitions, Protocol, Simulation, Client.Framework |
| Host infrastructure | `Microsoft.Extensions.Hosting` | `11.0.0-rc.2.26504.105` (`:26`) | Host, Server |
| Logging | `ZLogger` | `2.5.10` (`:30`) | Host, Server |
| Client (graphics/audio/UI) | `Iguina` | `1.1.8` (`:34`) | Client.Framework, Client, Client.Launcher, Editors |
| Client | `Iguina.Drivers.Sfml` | `1.0.0` (`:35`) | Client, Client.Launcher, Editors |
| Client | `SFML.Audio` | `3.0.0` (`:36`) | Client.Framework, Client, Client.Launcher, Editors |
| Client | `SFML.Graphics` | `3.0.0` (`:37`) | Client.Framework, Client, Client.Launcher, Editors |
| Client | `SFML.Window` | `3.0.0` (`:38`) | Client.Framework, Client, Client.Launcher |
| Editor | `Avalonia` | `12.1.4` (`:42`) | Editors |
| Editor | `Avalonia.Desktop` | `12.1.4` (`:43`) | Editors |
| Editor | `Avalonia.Fonts.Inter` | `12.1.4` (`:44`) | Editors |
| Editor | `CommunityToolkit.Mvvm` | `8.4.2` (`:45`) | Editors |
| Editor | `Dock.Avalonia` | `12.1.0.12` (`:46`) | Editors |
| Editor | `Dock.Model.Avalonia` | `12.1.0.12` (`:47`) | Editors |
| Editor | `MessageBox.Avalonia` | `12.0.0` (`:48`) | Editors |
| Editor | `Nox.Avalonia` | `1.1.1` (`:49`) | Editors |
| Editor | `Nox.Avalonia.DataGrid` | `1.1.1` (`:50`) | Editors |
| Editor | `Nox.Avalonia.Dock` | `1.1.1` (`:51`) | Editors |
| Editor | `Nox.Avalonia.PropertyGrid` | `1.1.1` (`:52`) | Editors |
| Editor | `PanAndZoom` | `12.1.1` (`:53`) | Editors |
| Editor | `bodong.Avalonia.PropertyGrid` | `12.1.1.1` (`:54`) | Editors |
| Tooling | `CommandLineParser` | `2.9.1` (`:58`) | Server (console verbs only) |

Per-project reference lists (exact):

| Project | `PackageReference`s | Csproj lines |
|---|---|---|
| Definitions | MemoryPack | `:14` |
| Protocol | MemoryPack | `:14` |
| Transport | LiteNetLib | `:14` |
| Simulation | MemoryPack | `:14` |
| Persistence | linq2db, Microsoft.Data.Sqlite, SQLitePCLRaw.bundle_e_sqlite3 | `:14-16` |
| Host | BCrypt.Net-Next, LiteNetLib, Microsoft.Extensions.Hosting, ZLogger | `:12-15` |
| Server | CommandLineParser, Microsoft.Extensions.Hosting, ZLogger | `:20-22` |
| Client.Framework | Iguina, SFML.Audio, SFML.Graphics, SFML.Window, MemoryPack | `:12-16` |
| Client | Iguina, Iguina.Drivers.Sfml, LiteNetLib, SFML.Audio, SFML.Graphics, SFML.Window | `:19-24` |
| Client.Launcher | Iguina, Iguina.Drivers.Sfml, LiteNetLib, SFML.Audio, SFML.Graphics, SFML.Window | `:20-25` |
| Editors | Avalonia, Avalonia.Desktop, Avalonia.Fonts.Inter, CommunityToolkit.Mvvm, Dock.Avalonia, Dock.Model.Avalonia, Iguina, Iguina.Drivers.Sfml, LiteNetLib, MessageBox.Avalonia, Nox.Avalonia, Nox.Avalonia.DataGrid, Nox.Avalonia.Dock, Nox.Avalonia.PropertyGrid, PanAndZoom, SFML.Audio, SFML.Graphics, bodong.Avalonia.PropertyGrid | `:25-42` |

Notes:

- Every central `PackageVersion` is consumed by at least one project; there are no unused central versions.
- No `PackageReference` declares `Version`, `VersionOverride`, `PrivateAssets`, `IncludeAssets` or `ExcludeAssets`.
- Heavy UI/graphics carriers: `CryBits.Editors` (18 packages: Avalonia stack + SFML + Iguina + property grids), then `CryBits.Client` and `CryBits.Client.Launcher` (6 each, SFML + LiteNetLib + Iguina), then `CryBits.Client.Framework` (5, SFML + Iguina + MemoryPack).
- `CryBits.Server` carries `LiteNetLib` transitively (through Transport/Host) but declares none; it declares `Microsoft.Extensions.Hosting` and `ZLogger` directly because `Program.cs` uses `Host.CreateDefaultBuilder` and `logger.ZLogInformation`.
- `CryBits.Editors` declares `SFML.Audio`/`SFML.Graphics` but not `SFML.Window`, while `Client`, `Client.Launcher` and `Client.Framework` declare all three.

### 7.2 Lock files

One `packages.lock.json` per project, all checked in:

```
src/CryBits.Client.Framework/packages.lock.json    src/CryBits.Client/packages.lock.json
src/CryBits.Client.Launcher/packages.lock.json     src/CryBits.Definitions/packages.lock.json
src/CryBits.Editors/packages.lock.json             src/CryBits.Host/packages.lock.json
src/CryBits.Persistence/packages.lock.json         src/CryBits.Protocol/packages.lock.json
src/CryBits.Server/packages.lock.json              src/CryBits.Simulation/packages.lock.json
src/CryBits.Transport/packages.lock.json
```

`RestoreLockedMode` is not set anywhere, so `dotnet build` restores normally and may rewrite these files; CI does not check that they are unchanged.

### 7.3 Output artifact shapes

| Artifact | Producer | Contents |
|---|---|---|
| `Build/Server/net11.0/CryBits.Server` | Server (Exe) | Linux/macOS apphost (`-rwxr-xr-x` at time of writing) plus `CryBits.Server.dll`, `.deps.json`, `.runtimeconfig.json`, `.runtimeconfig.dev.json`, 54 dependency files, empty `Content/`, `runtimes/` (SQLite natives for 31 RIDs) |
| `Build/Client and Editors/net11.0/CryBits.Client.Launcher` | Client.Launcher (Exe) | apphost + dll + deps + runtimeconfig |
| `Build/Client and Editors/net11.0/CryBits.Editors` | Editors (Exe) | apphost + dll + deps + runtimeconfig |
| `Build/<Lib>/net11.0/*.dll` | six library projects | assembly + `.deps.json`; project references are copied beside it |
| `Build/Client.Framework/net11.0/*.dll` | Client.Framework (Library) | `CryBits.Client.Framework.dll/.pdb/.deps.json` plus the referenced project DLLs `Definitions`, `Protocol`, `Transport`, `Persistence`; no apphost, no `runtimeconfig.json`, no NuGet dependencies copied |

`runtimeconfig.json` for both executables declares `"tfm": "net11.0"` and framework version `11.0.0-rc.2.26504.105`.

## 8. Contracts & Boundaries

- **Assembly-level boundaries exposed to other projects:** `CryBits.Host` is the only project with `InternalsVisibleTo` (`csproj:19-20` → `CryBits.Server`, `CryBits.Client.Launcher`). No other project grants internals.
- **Public cross-project contracts:**
  - `CryBits.Transport.Abstractions.ITransport` (`src/CryBits.Transport/Abstractions/ITransport.cs:3-14`) — implemented by `UdpTransport` (server) and `LoopbackServerTransport` (offline host); consumed by `WorldHost`.
  - `CryBits.Transport.Abstractions.IClientTransport` (`IClientTransport.cs:3-17`) — implemented by `UdpClientTransport` (`Client.Framework`) and `LoopbackClientTransport` (Transport); consumed by `Client.Framework.Network.Connection`.
  - `CryBits.Protocol.Packets.Client.IClientPacket` / `Packets.Server.IServerPacket` — the only wire types crossing client/server.
  - `CryBits.Definitions.Catalog.DefinitionCatalog` — shared content index consumed by Host, Server, Client and Editors.
- **Executable-as-library edges:** `CryBits.Client.Launcher` and `CryBits.Server` are `Exe` projects referenced by nothing, so their public types (`LauncherApp`, `Server`) are effectively private to their own process. Conversely, `CryBits.Client` is a `Library` that is only meaningful inside `CryBits.Client.Launcher`.
- **No API abstraction in front of persistence:** `CryBits.Client.Framework` calls static `JsonSerializer` helpers in `CryBits.Persistence.Serialization.JsonConfig` directly; there is no interface seam.
- **Build-level boundary leak:** the `Editors` output folder also contains `CryBits.Host.dll`, `CryBits.Simulation.dll`, `CryBits.Persistence.dll` and the SQLite runtime, because it shares an output directory with a project that references them (`Client` is in the same folder but `Editors` does not reference `Client`).

## 9. Configuration & Tunables

### 9.1 MSBuild properties

| Setting | Value | Location | Effect |
|---|---|---|---|
| `TargetFramework` | `net11.0` | `Directory.Build.props:3` | Applies to all eleven projects; no project overrides it. |
| `Nullable` | `enable` | `:4` | Nullable reference analysis on everywhere. |
| `ImplicitUsings` | `enable` | `:5` | Implicit `System*` usings. |
| `RestorePackagesWithLockFile` | `true` | `:6` | Generates the eleven `packages.lock.json` files. |
| `Company` / `Copyright` / `Description` | `Ricardo Dalarme` / `Copyright (c) 2026 Ricardo Dalarme` / `ORPG Game Engine` | `:7-9` | Assembly metadata. |
| `DebugType` | `embedded` | `:13` (Debug only) | PDB embedded in assemblies; no separate `.pdb` copy needed by the debugger. |
| `ManagePackageVersionsCentrally` | `true` | `Directory.Packages.props:3` | Activates CPM. |
| `CentralPackageTransitivePinningEnabled` | `true` | `:4` | Central versions apply to transitives. |
| `TreatWarningsAsErrors` | **absent** | — | Warnings never fail a build. |
| `LangVersion` | **absent** | — | SDK default for `net11.0` (project uses C# 14-era syntax: primary constructors, collection expressions `[]`, `field`-free style). |
| `AnalysisLevel` / `EnableNETAnalyzers` / `<Analyzer>` | **absent** | — | No analyzer packages, no analyzer configuration, no `.globalconfig`. |
| `Directory.Build.targets` | **absent** | — | No solution-wide post-import targets. |
| `AvaloniaUseCompiledBindingsByDefault` | `true` | `src/CryBits.Editors/CryBits.Editors.csproj:18` | Compiled XAML bindings in the editor. |
| `StartupObject` | `CryBits.Editors.Program` | `Editors.csproj:21` | Explicit entry point (Avalonia `App` also exists in the project). |
| `RootNamespace` | project name | each csproj | Explicit in nine projects; `CryBits.Client.Framework` sets it to its own name (`:6`). |

`TreatWarningsAsErrors` absence is confirmed by grepping all `*.props`, `*.csproj`, `*.targets` and `.editorconfig`: no occurrence. `.editorconfig` contains formatting rules and two naming styles only — no `dotnet_diagnostic` severity overrides.

### 9.2 SDK pinning

```json
{
  "sdk": {
    "version": "11.0.100-rc.2.26504.105",
    "rollForward": "latestFeature",
    "allowPrerelease": true
  }
}
```

- Exact version: `11.0.100-rc.2.26504.105` (`global.json:3`). .NET 11 is a prerelease line; `allowPrerelease: true` is required for the pin to resolve.
- `rollForward: latestFeature` permits resolution to a higher feature band within `11.0.x00`.
- CI does not use this pin: `actions/setup-dotnet@v5` installs `11.0.x` with `dotnet-quality: preview` (`.github/workflows/build.yml:25-26`). The local build honours `global.json`; CI honours whatever preview 11.0 build the action resolves, subject to `global.json` at build time.
- Package versions track the same prerelease: `Microsoft.Data.Sqlite` and `Microsoft.Extensions.Hosting` are `11.0.0-rc.2.26504.105` (`Directory.Packages.props:17,26`).

### 9.3 Runtime tunables reachable from this build

| Setting | Location | Default | Effect |
|---|---|---|---|
| Server port | `src/CryBits.Definitions/ServerConfig.cs:11` | `7001` | UDP listen port (`Server.cs:54`) and client connect port (`Connection.cs:42`, `LauncherApp.cs:46`, `Editors/Program.cs:30`) |
| Game name / connection key | `ServerConfig.cs:9` | `"CryBits"` | LiteNetLib connection key; also window title (`Build/Client and Editors/…` client `SpriteBatch.cs:33`) |
| Max players | `ServerConfig.cs:12` | `15` | Rejects connections beyond this (`UdpTransport.Start`) |
| Tick rate | `src/CryBits.Simulation/SimulationConstants.cs:5` | `20` ticks/s | `PeriodicTimer` period in `src/CryBits.Host/Scheduling/TickDriver.cs:12` |
| Client frame rate | — | uncapped | `LauncherApp.Run()` loop has no delay/sleep (`LauncherApp.cs:59-85`) |
| Editor loop rate | `src/CryBits.Editors/Logic/Loop.cs:12` | 10 ms `PeriodicTimer` | Editor tick (`Poll`, fog, weather, music) |
| Server DB path | `src/CryBits.Persistence/Directories.cs:10` | `<BaseDir>/data.db` | SQLite database, WAL enabled (`src/CryBits.Server/Program.cs:71-81`) |
| Offline DB path | `src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:57` | `<BaseDir>/Data/crybits.db` | Offline-mode SQLite database (no WAL pragma applied) |
| Server content root | `src/CryBits.Persistence/Directories.cs:9` | `<BaseDir>/Content` | Definition/map JSON root for `DataLoader` |
| Client asset root | `src/CryBits.Client.Framework/Constants/Directories.cs:9` | `AppContext.BaseDirectory` | `Data/`, `Graphics/`, `Audio/` under the executable folder |

The server's `appsettings.json` (`src/CryBits.Server/appsettings.json`, 15 lines) only configures `Logging.LogLevel`; it has no copy-to-output rule and therefore is only found when the process current directory is `src/CryBits.Server`.

## 10. Extension Points

**Add a project**
1. Create `src/CryBits.<Name>/CryBits.<Name>.csproj` with `Sdk="Microsoft.NET.Sdk"`, `RootNamespace`, `AssemblyName`, and (for Debug) `<OutputPath>../../Build/<Name>/</OutputPath>`.
2. Do not set `TargetFramework` — inherit `net11.0` from `Directory.Build.props:3`.
3. Add `<Project Path="src/CryBits.<Name>/CryBits.<Name>.csproj" />` inside the `/src/` `<Folder>` of `CryBits.slnx:2-45`, plus `BuildDependency` hints if the solution should express ordering.
4. Add a `packages.lock.json` by running a restore (generated because of `Directory.Build.props:6`).

**Add a NuGet package**
1. Add `<PackageVersion Include="X" Version="x.y.z" />` to the correct labelled `ItemGroup` in `Directory.Packages.props`.
2. Add `<PackageReference Include="X" />` (no `Version`) to the consuming csproj(s).
3. Commit the updated `packages.lock.json` files for every affected project.

**Add an output folder**
- Set `<OutputPath>` inside the existing `Condition="'$(Configuration)|$(Platform)'=='Debug|AnyCPU'"` block; otherwise the Release build diverges. Target folders are not pre-created and are covered by `.gitignore:26` only if they live under `Build/`.

**Add a server console verb**
1. Implement `CryBits.Server.Commands.IConsoleCommand` with a `[Verb("name", HelpText=…)]` attribute (`Commands/SeedCommand.cs:23-25`, `Commands/DefineAccessCommand.cs:6`).
2. Register it in `src/CryBits.Server/Program.cs:163-165` via `dispatcher.Register<T>()`.
3. Register the DI dependencies the command constructor takes (`Program.cs:60-131`).

**Add a CI check**
- Only `.github/workflows/build.yml` exists; there is no job template, no reusable workflow, no `dotnet test` step, and no artifact upload. A new validation is added as a step after `:29`.

## 11. Cross-Cutting Observations

- **No test project exists.** Repo-wide search for `*Test*.csproj` returns nothing outside `.opencode/node_modules`; no `xunit`, `nunit`, `MSTest`, `coverlet` or `Microsoft.NET.Test.Sdk` string appears in any `*.csproj`, `*.props` or workflow file. CI therefore validates compilation only.
- **`Directory.Build.targets` does not exist**; `Directory.Build.props` and `Directory.Packages.props` are the only shared MSBuild inputs.
- **No analyzers configured anywhere**: no `<Analyzer>` item, no `AnalysisLevel`, no `EnableNETAnalyzers`, no `dotnet_diagnostic` entries in `.editorconfig`, and no `stylecop`/`roslynator` package.
- **`TreatWarningsAsErrors` is absent**, so warning-producing code cannot break the CI build.
- **Lock files are present but not enforced**: eleven `packages.lock.json` files are checked in, `RestorePackagesWithLockFile=true` (`Directory.Build.props:6`), but `RestoreLockedMode` is unset and the CI command does not pass `--locked-mode`.
- **`Build/` is fully ignored**: `.gitignore:26` ignores `Build/`; `git ls-files Build` returns 0 entries. Consequently both `net10.0` and `net11.0` artifact trees are untracked and local-only.
- **`logs/` is not itself ignored**: `.gitignore:25` is `[Ll]og/`, which does not match `logs/`. `git check-ignore logs/` returns no match while `git check-ignore logs/x.log` matches `.gitignore:81` (`*.log`). The directory exists locally with rolled ZLogger files (`logs/crybits-YYYY-MM-DD_0.log`) and zero tracked files.
- **`docs/` is untracked** at the time of writing (`git status --short` → `?? docs/`).
- **README and code disagree on the network stack**: `README.md:6` says the engine is powered by SFML and "Lidgren.Network"; the actual dependency is `LiteNetLib 2.1.4` (`Directory.Packages.props:8`) with no Lidgren package anywhere.
- **Two `TileData` types exist in different assemblies**: `CryBits.Definitions.Maps.TileData` (a `record`, map tile instance) and `CryBits.Client.Framework.Entities.Tile.TileData` (a class, tileset attribute cell). Editors alias the former as `DefinitionsTileData` in four files (`src/CryBits.Editors/Forms/Maps/EditorMapsWindow.axaml.cs:13`, `…/Panes/MapCanvasPane.axaml.cs:6`, `…/Panes/ToolbarPane.axaml.cs:16`, `…/Panes/ChunksPane.axaml.cs:7`).
- **`CryBits.Host` is the only project outside `Build/`**, and it is also the only one with `InternalsVisibleTo`.
- **Three projects write the same folder and one of them is a library** (`CryBits.Client`), so the client/editor output directory mixes two apphosts with a library that has no entry point.
- **The offline launcher reaches into server internals by assembly identity**: `EmbeddedHostRunner` news up `WorldHost`, `HostPipelineBuilder`, the internal `PacketDispatcher` and every service in the same order the server's DI graph would (`EmbeddedHostRunner.cs:66-134` vs `Program.cs:60-131`). The two compositions are independent code paths with different membership (see the offline-mode section of `11-client-framework-and-launcher.md`).
- **`CryBits.Server` compiles against `CryBits.Persistence` and `CryBits.Simulation` without declaring them** (`Server.cs:5-6`, `Program.cs:13-19`, `SeedCommand.cs:10` vs `csproj:26-29`). Removing either reference from `CryBits.Host` would break the server project.
- **The solution's `BuildDependency` list for `Server` omits `Transport`** (`CryBits.slnx:41-43`) although `CryBits.Server.csproj:29` references it.

## 12. Open Questions

- **Release output layout:** every `OutputPath` is conditioned on `Debug|AnyCPU`, so `dotnet build -c Release` writes to `bin/Release/net11.0/` per project rather than `Build/`. Whether this is intended cannot be determined from the files.
- **Asset provisioning into `Build/`:** no MSBuild item copies `Data/`, `Graphics/`, `Audio/` or `Content/`, yet those trees exist under `Build/Client and Editors/net11.0/` and `Build/Server/net11.0/Content/`. The mechanism (manual copy, external tooling, or a deleted target) is not visible in the repository; a `Dev/` folder name is ignored by `.gitignore:330` but does not exist.
- **`net10.0` artifacts:** both TFMs exist in every `Build/` subfolder while `Directory.Build.props:3` targets `net11.0` only. Whether the `net10.0` trees are still used by any local workflow is not recorded in the repo.
- **Host output path:** `src/CryBits.Host/CryBits.Host.csproj` has no `OutputPath` group, unlike the other ten projects. Whether that omission is deliberate is not stated.
- **CI SDK vs `global.json`:** CI installs `11.0.x` preview while `global.json` pins `11.0.100-rc.2.26504.105`. The resolved SDK in CI depends on what `setup-dotnet` publishes; the repository does not record the answer.
- **`settings.json` loader:** `ServerConfig` is documented as "loaded from `settings.json`" (`ServerConfig.cs:5`, `Globals.cs:5`) but no loader exists in `src/`. The file that would answer this is not present in the tree.
