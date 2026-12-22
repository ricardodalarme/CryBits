# Modules

A module is one feature: its data, its rules and its screens. Combat, items, spells
and quests are modules. So is anything a game adds. Both use the same API.

> The API is approved. The `Modules` folders of `CryBits.Contracts`, `CryBits.Simulation` and
> `CryBits.Client` hold it, and `samples/MiningModule` uses it. **The server, client and editor programs do not load
> modules yet**, so a module runs in tests only. [Still open](#still-open) lists what else is missing.

## Parts of a feature

```mermaid
flowchart TB
    shared["Shared part<br/>definitions, components,<br/>commands, events, save sections"]
    server["Server part<br/>systems, handlers"]
    client["Client part<br/>named values, widgets,<br/>input, visuals, sounds"]
    editor["Editor part, optional<br/>custom form"]
    server --> shared
    client --> shared
    editor --> shared
```

Server and client parts never see each other. This keeps server rules out of the
program players download.

## Example: a mining skill

The whole module is in `samples/MiningModule`, one project for each part.

Shared, referenced by everything:

```csharp
[Definition("mygame.ore")]
public sealed record OreDefinition : Definition<OreDefinition>, IValidatedDefinition
{
    public required int Experience { get; init; }
    public ContentId<ItemDefinition>? Drop { get; init; }

    public IEnumerable<string> Validate() =>
        Experience > 0 ? [] : ["field 'experience' must be above zero."];
}

[Component("mygame.mining")]
public readonly record struct MiningSkill(int Level, int Experience);

[Command("mygame.mine")]
public readonly partial record struct Mine(EntityHandle Node);

public sealed class MiningShared : IGameModule
{
    public void Configure(GameBuilder game) => game
        .AddDefinition<OreDefinition>()
        .AddComponent<MiningSkill>()
        .AddCommand<Mine>();
}
```

Server. The engine says who sent a command, so a system never trusts the client for it:

```csharp
[System(Name = "mygame.mining", Reads = [typeof(OreNode)], Writes = [typeof(MiningSkill)])]
[Handles(typeof(Mine))]
public sealed class MiningSystem(MiningOptions options) : ISystem
{
    public void Execute(in SystemContext context)
    {
        var ores = context.Content.Definitions.Get<OreDefinition>();
        foreach (ref readonly var sent in context.Commands!.Get<PlayerCommand<Mine>>())
        {
            // sent.Actor is the player; sent.Command.Node still has to be checked.
        }
    }
}

public sealed class MiningServer(MiningOptions options) : IServerModule
{
    public void Configure(ServerBuilder server) => server.AddSystem(() => new MiningSystem(options));
}
```

Client:

```csharp
public sealed class MiningClient : IClientModule
{
    public void Configure(ClientBuilder client) => client
        .AddValue("mining.level", (MiningSkill skill) => skill.Level)
        .BindCommand("mygame.mine", InputControl.E, input => new Mine(input.Target));
}
```

A program builds the game once:

```csharp
GameModel model = new GameBuilder()
    .Add<RpgShared>()                      // the engine's components
    .Add<MiningShared>()
    .AddServer(new MiningServer(new MiningOptions()))
    .Build();                              // print model.Warnings

World world = model.Server().CreateWorld();
SystemGraph systems = model.Server().CreateSystems(world, zoneServices); // one set per zone
```

`Add` comes with the shared package. `AddServer` and `AddClient` are extensions from the server
and client packages, so a client program cannot reach server code. A host with systems of its
own uses `RegisterComponents` and `CreateDescriptors` to build one graph from both.

| Builder | Members |
|---|---|
| `GameBuilder` | `Add`, `AddComponent<T>`, `AddCommand<T>`, `AddEvent<T>`, `AddDefinition<T>`, `AddServer`, `AddClient`, `Build` |
| `ServerBuilder` | `AddSystem<TSystem>`, with no argument, a factory for settings, or a factory that takes the zone's services |
| `ClientBuilder` | `AddValue(name, Func<TComponent, TValue>)`, `BindCommand(action, InputControl, Func<InputContext, TCommand>)` |
| `GameModel` | `Components`, `Commands`, `Events`, `Definitions` (names and numbers), `ContractHash`, `Warnings`, `VisitComponents`, `LoadDefinitions`, `Server()`, `Client()` |

The interface and input layers only have names, so `ClientModel.Values` and `Bindings` can be
listed. A value reads from an `IComponentSource`, and a binding sends to an `ICommandSink`.

## Contracts on the wire

A struct marked `[Command]`, `[Event]`, `[Message]` or `[Component]` and declared `partial` gets
its serializer generated. Commands, events and messages must be `partial`. A project that
declares them references the generator:

```xml
<ProjectReference Include=".../CryBits.CodeGen.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
```

| Travels | Does not |
|---|---|
| `bool`, integers, `char`, `string` (4096 bytes), `Guid`, enums | `float`, `double`, `object`, classes |
| Structs of these, such as `EntityHandle` and `ContentId<T>`, and `T?` | Structs with private state |
| `ImmutableArray<T>` (1024 entries), inline arrays | `List<T>`, arrays, dictionaries |

A member that cannot travel is a build error on its line. Reading never throws: cut off, extra or
impossible bytes make `WireContract.TryRead` return false. The network does not carry module
contracts yet.

## Order between modules

Two systems that write the same component must be ordered. A system names what it runs after or
before, so it never references the other module's server part:

```csharp
[System(Name = "mygame.bonus", Phase = SystemPhase.PostSimulation,
        RunsBefore = ["rpg.progression"], Writes = [typeof(Progression)])]
```

A name is one system or a stage, a group that systems join with `Stage = "..."` or when they are
added. Both ends must be in the same phase. An unknown name stops startup and lists the known
ones. When two modules do not know each other, the program orders them:

```csharp
builder.OrderSystems("fishing.catch", "mygame.mining");   // the first runs before the second
```

A module system that writes a component it did not list in `Writes` throws, and so does destroying
an entity that has one.

## Definitions

One definition per file, in `definitions/<definition name>/*.json` under the game folder.
`GameModel.LoadDefinitions` refuses unknown fields, a failed `Validate` and a `ContentId` that
points at nothing, also inside nested records, lists and dictionaries, naming every file and field. Systems read them with
`context.Content.Definitions.Get<T>()`.

## What one registration replaces

| Register | The engine handles today | Still to come |
|---|---|---|
| Definition | JSON loading, validation, references | Bundle, editor form |
| Component | Storage, number, dirty tracking, state hash | Snapshots, saving |
| Command | Number, serializer, unknown ones reported | Rate limit, ownership check, routing |
| Event | Number, serializer | Phase visibility, delivery to the right clients |
| System | Order, checked writes | Timing metrics |
| Condition or effect | Nothing | Serialization, editor picker, handler lookup |

## Startup

```mermaid
sequenceDiagram
    participant P as Program.cs
    participant B as GameBuilder
    participant E as Engine
    P->>B: add modules
    B->>B: sort by name, assign numbers
    B->>B: check duplicates, references, commands, system order
    B->>E: frozen GameModel, contract hash and warnings
    Note over E: Errors stop startup and name the module
```

`GameModel` never changes after startup. Two games can run in one process, which
tests need, so nothing is registered in static state. The order of systems that need zone
services is checked when the first zone is built.

## Rules

- Names are `module.thing`, lowercase. The `crybits.` and `rpg.` prefixes are reserved for
  assemblies of the engine.
- A module may depend on another module's shared part, never on its server part.
- Modules talk through events and components, not by calling each other's systems.
- Registration order has no effect. Systems declare what they run after.
- Module numbers start above the engine's. Names, not numbers, are what may be written to disk.
- Components, commands and events use integers, never `float` or `double`, at any depth. Startup
  refuses them.
- `GameModel.ContractHash` covers every name, number and nested field. `DescribeDifference` says
  what differs between two builds.
- Adding a module twice, or reusing a name or a type, stops startup. Two actions on one key are
  a warning.

## Still open

- **The programs.** Server composition still lists its systems and components by hand. It has to
  build the game model, call `RegisterComponents` and add `CreateDescriptors`, and register the
  engine's systems with names and stages. The client has to use `ClientModel`.
- **Built-in features.** `RpgShared` registers the engine's components only. No built-in system,
  command or event is a module yet, so there are no `rpg.` names to order against.
- **Commands and events over the network** (E03-04). Module ones have numbers and serializers,
  and nothing carries them. The handshake does not compare `ContractHash` yet. The engine's own
  messages still come from `protocol/*.cbs`.
- **Saving and replication** of module components (E03-06).
- **Definitions in the bundle** (E03-05). The compiler and `--game` output skip the module
  folders, and the editor has no forms for them.
- **Access.** Writes and destroys are checked. Reads, creating an empty entity and buffered
  structural commands are not.

## Scripts

Scripts are for people who use the downloaded engine and do not want a C# project. They
are C# files in the game folder:

```csharp
// scripts/MagicChest.cs
[EventScript("magic_chest")]
public static void Open(EventContext e)
{
    if (e.Player.Level < 10) { e.Say("The chest won't open."); return; }
    e.Player.Give("iron_sword");
}
```

```mermaid
flowchart LR
    src["scripts/*.cs"] --> comp["Roslyn, inside the editor"]
    comp --> check["Approved API check"]
    check -->|problems| ed["Editor: file, line, reason"]
    check --> dll["Compiled scripts"]
    dll --> server["Server loads them at startup"]
    dll --> export["Exported game"]
```

| | Script | Module |
|---|---|---|
| Needs the .NET SDK | no | yes |
| React to events, add effects and conditions | yes | yes |
| Add components, systems, network messages, widgets | no | yes |
| Runs on | server | server and client |

Changing screens and windows needs neither: that is done in the
[game interface](client.md#game-interface).

Not built. The spike showed that a compiled assembly can register every public static method
marked `[EventScript]` through the same builder, with the same duplicate errors as modules.

The API check prevents mistakes, not attacks. Only run projects you trust. Details are in
[ADR-074](../decisions/0074-three-levels-events-c-scripts-and-modules.md).
