# Modules

A module is one feature: its data, its rules and its screens. Combat, items, spells
and quests are modules. So is anything a game adds. Both use the same API.

> Target design. Names may change until the module API spike is done.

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

[Command("mygame.mine")]
public readonly record struct Mine(EntityHandle Node);

public sealed class MiningShared : IGameModule
{
    public void Configure(GameBuilder game) => game
        .AddDefinition<OreDefinition>()
        .AddComponent<Mining>()
        .AddCommand<Mine>();
}
```

Server:

```csharp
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
        .BindCommand("Mine", Key.E, input => new Mine(input.Target));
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

The API check prevents mistakes, not attacks. Only run projects you trust. Details are in
[ADR-074](../decisions/0074-three-levels-events-c-scripts-and-modules.md).
