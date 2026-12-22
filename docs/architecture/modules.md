# Modules

A module is one feature: its data, its rules and its screens. Combat, items, spells
and quests are modules. So is anything a game adds. Both use the same API.

> Target design, waiting for the owner's approval; the engine projects do not have it yet.
> `prototypes/ModuleSpike` (E03-01) ran the registration model: `GameBuilder`, the module
> interfaces, commands, systems, scripts and client values and bindings. The examples on this
> page go further than the prototype: component options such as `Replicate` and `Save`,
> `LocalizedText`, `CryBitsServer.RunAsync`, `AddRpg()` and editor forms have not been built.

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

Shared, referenced by everything:

```csharp
[Definition("mygame.ore")]
public sealed record OreDefinition(LocalizedText Name, ContentId<ItemDefinition> Drop, int Level);

[Component("mygame.mining", Replicate = Replicate.Owner, Save = true)]
public readonly record struct Mining(int Level, int Experience);

[Component("mygame.ore_node")]
public readonly record struct OreNode(int Experience);

[Command("mygame.mine")]
public readonly record struct Mine(EntityHandle Node);

public sealed class MiningShared : IGameModule
{
    public void Configure(GameBuilder game) => game
        .AddDefinition<OreDefinition>()
        .AddComponent<Mining>()
        .AddComponent<OreNode>()
        .AddCommand<Mine>();
}
```

Server. The engine says who sent a command, so a system never trusts the client for it:

```csharp
[System(Reads = [typeof(Mining), typeof(OreNode)], Writes = [typeof(Mining)])]
public sealed class MiningSystem : ISystem
{
    public void Execute(in SystemContext context)
    {
        foreach (ref readonly var sent in context.Commands!.Get<PlayerCommand<Mine>>())
        {
            // sent.Actor is the player; sent.Command.Node still has to be checked.
        }
    }
}

public sealed class MiningServer : IServerModule
{
    public void Configure(ServerBuilder server) => server.AddSystem<MiningSystem>();
}
```

Client:

```csharp
public sealed class MiningClient : IClientModule
{
    public void Configure(ClientBuilder client) => client
        .AddValue("mining.level", (Mining mining) => mining.Level)
        .BindCommand("Mine", InputControl.E, input => new Mine(input.Target));
}
```

The mining window itself is drawn in the Gum tool, and a label shows `mining.level`. No
interface code is needed.

The game owns its programs:

```csharp
// MyGame.Server/Program.cs
return await CryBitsServer.RunAsync(args, game => game
    .AddRpg()
    .Add<MiningShared>()
    .AddServer<MiningServer>());
```

`Add` comes with the shared package. `AddServer` and `AddClient` are extensions from the server
and client packages, so a client program cannot reach server code.

Underneath, the same calls give a plain object, which is what tests use:

```csharp
GameModel model = new GameBuilder()
    .Add<MiningShared>()
    .AddServer<MiningServer>()
    .Build();

World world = model.CreateWorld();                        // every component registered
SystemGraph systems = model.Server().CreateSystems(world); // one set per zone
```

| Builder | Members |
|---|---|
| `GameBuilder` | `Add<TModule>`, `AddComponent<T>`, `AddCommand<T>`, `AddEvent<T>`, `AddDefinition<T>`, `AddServer<TModule>`, `AddClient<TModule>`, `AddScripts(Assembly)`, `Build` |
| `ServerBuilder` | `AddSystem<TSystem>` (an `ISystem` with a `[System]` attribute and no constructor arguments), `AddScripts` |
| `ClientBuilder` | `AddValue(name, Func<TComponent, TValue>)`, `BindCommand(action, InputControl, Func<InputContext, TCommand>)` |
| `GameModel` | `Components`, `Commands`, `Events`, `Definitions` (names and wire numbers), `ContractHash`, `CreateWorld`, `Server()`, `Client()` |

The editor starts the same way, so it knows `OreDefinition` and builds a form for it.

## What one registration replaces

| Register | The engine then handles |
|---|---|
| Definition | JSON loading, validation, bundle, references, editor form |
| Component | Storage, dirty tracking, snapshots, saving, state hash |
| Command | Serialization, rate limit, ownership check, routing |
| Event | Phase visibility, delivery to the right clients |
| System | Order, declared reads and writes, timing metrics |
| Condition or effect | Serialization, editor picker, handler lookup |

## Startup

```mermaid
sequenceDiagram
    participant P as Program.cs
    participant B as GameBuilder
    participant G as Generated code
    participant E as Engine
    P->>B: add modules
    B->>G: ask for serializers and metadata
    Note over B,G: not in the spike yet
    B->>B: sort by name, assign wire numbers
    B->>B: check duplicates, references, system order
    B->>E: frozen GameModel and contract hash
    Note over E: Errors stop startup and name the module
```

`GameModel` never changes after startup. Two games can run in one process, which
tests need, so nothing is registered in static state.

## Rules

- Names are `module.thing`, lowercase. The `crybits.` and `rpg.` prefixes are
  reserved.
- A module may depend on another module's shared part, never on its server part.
- Modules talk through events and components, not by calling each other's systems.
- Registration order has no effect. Systems declare what they run after.
- Adding a module twice, or reusing a name or a type, stops startup.

## Still open

- **Order between modules.** Two systems that write the same component must be ordered, and
  today `[System(After = ...)]` names a system type. A module that writes a built-in component
  would have to reference another module's server part. E03-03 needs ordering by name or stage.
- **Contract hash.** The spike hashes names only. E03-04 adds the field layout.
- **Declared access.** `Reads` and `Writes` order systems but nothing enforces them.
- **Reserved prefixes.** Built-in modules use the public API, so `rpg.` cannot be refused by it
  alone. The rule is not enforced.
- **Interface lookup.** Named values and bindings can only be read when the caller knows their
  types; the interface and input layers only have the name. They need to be listable.
- **Clashes.** Two modules can bind the same key without any report.
- **Settings.** Modules and systems need parameterless constructors, so they cannot take options.
- **Definitions.** Nothing shows yet how a system reads a definition from content.
- **Unregistered commands.** A system reading one starts cleanly and never receives anything.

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

The server loads the compiled assembly with `AddScripts`: every public static method marked
`[EventScript]` is registered by name, with the same duplicate errors as modules.

The API check prevents mistakes, not attacks. Only run projects you trust. Details are in
[ADR-074](../decisions/0074-three-levels-events-c-scripts-and-modules.md).
