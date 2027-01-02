---
title: "Modules"
---

A module is one feature: its data, its rules and its screens. Combat, items, spells
and quests are modules. So is anything a game adds. Both use the same API.

> The API is approved. The `Modules` folders of `CryBits.Contracts`, `CryBits.Simulation` and
> `CryBits.Client` hold it, and `samples/StarterGame/modules/MiningModule` uses it. The server and
> client programs load a game folder's `modules` folder at startup and run its module systems and
> handlers; the editor reads module effects and generates forms from the module's definition types.
> [Still open](#still-open) lists what else is missing.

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

| Part of a module | References | For built-in features, also |
|---|---|---|
| Shared | `CryBits.Contracts` | `CryBits.Gameplay.Shared`: their components, commands and events |
| Server | `CryBits.Simulation` | `CryBits.Gameplay.Server`: their systems, effect handlers and conditions |
| Client | `CryBits.Client` | nothing more; it brings `CryBits.Gameplay.Shared` |

The built-in features have the same shape: `Gameplay.Shared` and `Gameplay.Server`. A program without a
server skips a module assembly that references `CryBits.Gameplay.Server`.

## Example: a mining skill

The whole module is in `samples/StarterGame/modules/MiningModule`, one project for each part.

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
            // sent.Actor is the player and sent.Sequence is the client sequence; sent.Command.Node
            // still has to be checked. A refusal is a rejection fact, never a silent skip.
            if (!context.World.Entities.IsAlive(sent.Actor))
            {
                ModuleCommands.Reject(context, sent, CommandRejectionReason.InvalidState);
                continue;
            }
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
        .BindCommand(
            "mygame.mine",
            InputControl.E,
            input => new Mine(input.Target),
            when: input => input.TargetNpc == MiningContent.NodeDefinition)
        .HandleEvent<Mined>((mined, events) => events.Log(events.NameOf(mined.Ore)));
}
```

A program builds the game once:

```csharp
GameModel model = new GameBuilder()
    .Add<RpgShared>()                      // the built-in gameplay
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
| `GameBuilder` | `Add`, `AddComponent<T>`, `AddCommand<T>`, `AddEvent<T>`, `AddDefinition<T>`, `AddEffect<T>`, `AddCondition<T>`, `AddEventCommand<T>`, `AddRefusal`, `AddWindowValue`, `AddWindowAction`, `AddServer`, `AddClient`, `Build` |
| `ServerBuilder` | `AddSystem<TSystem>`, with no argument, a factory for settings, or a factory that takes the zone's services; `AddEffectHandler`, `AddConditionHandler`, `AddEventCommandHandler`, `AddPlace` |
| `ClientBuilder` | `AddValue`, `BindCommand`, `HandleEvent`, `AddWindow`, `AddEntityVisual`, `AddEventSound` |
| `GameModel` | `Components`, `Commands`, `Events`, `Definitions`, `Refusals` (names, numbers and fallback texts), `ContractHash`, `Warnings`, `VisitComponents`, `LoadDefinitions`, `Server()`, `Client()` |

A handler gets `IClientEventSink`: `Log`, `Text(key)` for the game's translated text and `NameOf(id)` for the
name of any definition. The editor labels a module's fields with the standard `[DisplayName]`,
`[Description]` and `[Range]` annotations, and shows what `IValidatedDefinition.Validate` reports.

The interface and input layers only have names, so `ClientModel.Values`, `Bindings` and
`EventHandlers` can be listed. A value reads from an `IComponentSource`, a binding sends to an
`ICommandSink`, and an event handler logs through an `IClientEventSink`. The optional `when`
filter on a binding lets a module key (such as mining's `E` on an ore node) claim the key only for
its own target, so the built-in interaction still runs for other targets.

## Words a game adds

The content build, the editor, the server and the client all read the shared part, so a new name is
declared there once and never in an engine list.

| A game adds | Shared part | Server or client part |
|---|---|---|
| Effect, condition, event command | a record and `AddEffect`, `AddCondition` or `AddEventCommand` | its handler |
| Refusal | `AddRefusal(name, textKey, fallbackText)` and an entry in localization | `ModuleCommands.Reject(context, sent, name)` |
| Screen value or action | `AddWindowValue`, `AddWindowAction` | `AddValue`, `BindCommand` under the same name |
| Client event | nothing | a record derived from `ClientEvent`, published from `HandleEvent` |

An event command handler names the components it writes. A module system that writes one of them
too needs an order against `rpg.events`, or a place in the pre-simulation phase. An event command
handler returns an `EventCommandResult`: `Next`, `End`, `Ask`, or `Wait(state)` to pause with a
small state string saved in the feature's `EventStateStore` so it resumes across a reconnect or restart.

Effects, conditions and event commands can implement `IValidatedDefinition` to report their own
content problems in `crybits validate`, `crybits build` and the editor. A place a player can open
at an NPC or from an event (a shop, bank, crafting station or a game's own counter) implements
`IPlaceHandler` and is registered with `ServerBuilder.AddPlace`; `FightRules`, `DialogueSystem`
and the event commands ask that registry instead of naming session components directly.

The server checks a command once, as it arrives: a command record that implements `ICheckedCommand`
refuses bad input there, and systems read `PlayerCommand<T>`.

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
impossible bytes make `WireContract.TryRead` return false.

Module commands and events travel in the shared `ModuleCommand` and `ModuleEvent` envelopes, keyed
by the command or event number of the game's `GameModel`. The handshake compares the engine
contract plus the game's module lines (`NetworkContract.HashFor(model)`), so two peers with
different modules refuse each other with `SchemaMismatch`; a game with no modules still matches the
engine hash. Commands carry the server-resolved actor and the frame sequence, and an unresolved
target alias is rejected as `UnknownTarget`, exactly like an engine command. A module event carries
an audience (`ModuleEventAudience.Zone` or `ModuleEventAudience.Player`), a tick and the encoded
event; the server skips an event whose entity handle is not visible to that observer and the
emitter refuses an envelope over the control-channel limit. The client runs the registered
`HandleEvent` handlers and falls back to a system chat line when none is registered.

The built-in spells are built this way: `SpellsModule` adds the commands and the event, `SpellsServer`
adds the system, and the client handles `SpellEvent` like any module's event.

A component is declared once, on its struct, and saving, sending and hashing read that declaration:

```csharp
[Component("mygame.mining", Saved = true, SeenBy = Audience.Owner)]
public readonly record struct MiningSkill(int Level, int Experience);
```

`Saved = true` keeps it with the character, in a section under its name; a `Tick` in it is saved as the
ticks left. A component whose memory is not what should be stored implements `ISavedForm<T>`: the
built-in stats, custom vitals and statuses are stored by content key that way, so moving a definition
moves nothing a character owns. A property of a stored object that the component no longer writes is
kept.

A stored section is in players' databases. When its shape changes, raise `Version` and implement
`ISaveUpgrade<T>`, which rewrites one version into the next; the game does not start without it.
`SeenBy` sends it to nobody (the default), to the owning player or to everyone who sees the
entity; the client reads the same struct (its bytes, trailing zeros left out, so the struct size is part
of the contract). `EveryPlayer = true` gives each player an empty one at spawn. A module event that names an entity
the observer cannot alias is skipped rather than sent with `EntityHandle.None`.

Every component reaches clients by this one route. Three optional parts change what travels:

- **Client form.** A component that clients may see only in part implements `IClientForm<T>`: clients
  receive what `ForClients` returns, so server-only fields are cleared there. `NpcState` sends its
  definition only, and `GroundItem` its item and amount. A seen component that holds an
  `EntityHandle` must have one, or the game does not start: handles are the server's own.
- **Client view.** When what clients see needs content or other components, the server part registers
  `View<T>((in ViewContext context) => ...)`; returning `null` sends nothing. Worn items that change no
  look are hidden from others this way, and the owner's attributes include the class base. An update is
  projected when `T` changes; `ResendWhenChanged<TChanged, TResent>()` adds other causes.
- **Codec.** A component that would be too large as its bytes implements `IClientCodec<T>`, which the
  server and client both use. One that returns `SendsChanges` gives its owner only the changed parts,
  as the inventory does with its slots.

## Effects

A module adds an effect kind in its **shared** part, so every program can read content that uses it,
and its handler in its server part. `AddEffectHandler` comes from `CryBits.Gameplay.Server`:

```csharp
game.AddEffect<KnockbackEffect>("mygame.knockback");          // IGameModule
server.AddEffectHandler(new KnockbackHandler(), reads: [typeof(Position)], writes: [typeof(Position)]);
```

The server, the client, the editor (opening a project with `modules/*.dll`) and `crybits build` take
the effect kinds from the shared parts.

The effect record is its own format. Content files and the built game hold its constructor parameters
and public `init` properties in camel case, so `KnockbackEffect(int Tiles)` is written
`{ "type": "mygame.knockback", "tiles": 2 }`. There is no converter to write.

## Trust

Module DLLs run with **full trust**: whatever the program loading them can do, they can do
([ADR-074](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0074-three-levels-events-c-scripts-and-modules.md)). That includes the editor
and `crybits build` opening someone else's project, not only the server and the client. Only use
modules whose source you trust.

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

`crybits validate`, `crybits build` and the editor's Play check the same files (also those a `--modules` folder
brings) and put them in the game bundle, so a built game folder needs no loose definition files. A folder under
`definitions/` that no module of the game reads is an error, and so is a bundle that carries definitions of a
module the program did not load.

## What one registration replaces

| Register | The engine handles today | Still to come |
|---|---|---|
| Definition | JSON loading, validation, references, game bundle, editor form | |
| Component | Storage, number, dirty tracking, state hash, saving when `Saved`, sending when `SeenBy` | |
| Command | Number, serializer, decoder, ownership check, sequence, target aliases, rate limit, dead check | |
| Event | Number, serializer, audience, observer alias filtering, client handler | Phase visibility |
| System | Order, checked writes, zone service factory | Timing metrics |
| Effect | Serialization, validation, editor picker and rows, handler lookup | |
| Condition | Serialization, validation, editor picker and rows, handler lookup | |
| Event command | Serialization, validation, editor picker and forms, handler lookup, waiting state | |
| Place | Open/close at NPCs or events, busy protection in `FightRules` | |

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
services is checked when the first zone is built, with the server's service provider.

At startup the server loads `modules/*.dll` and skips assemblies that reference the client or
rendering packages; the client loads the same folder and skips assemblies that reference the
simulation, server or persistence packages. Skipped assemblies and model warnings are printed to
stderr. A missing `modules` folder is allowed and runs the engine alone; a `modules` path that is a
file, cannot be read, or contains a bad assembly stops startup with a `ModuleException` naming the
path or file. `crybits build --modules <folder>` copies the folder's DLLs into the game's `modules` folder. The
`definitions` and `localization` files in that folder are compiled into the bundle with the game's own, so a
module can bring items, text and definitions of its own. Without `--modules`, the game source's own
`modules/*.dll` are used. A rebuild replaces only the files an earlier build copied, listed in the game folder's
`.crybits-build`, and `build` refuses an output folder that overlaps a source folder.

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

- **Built-in features** register their components, commands, events, refusals, sounds, systems and handlers
  like any module, in `<Feature>Module` and `<Feature>Server`. `RpgShared` and `RpgServer` only list the
  features in explicit registration order, and feature modules resolve zone dependencies through
  `ZoneServices` / `ZoneServiceLookup` (which fails startup with a `ModuleException` naming any missing
  required service). Feature-owned per-character runtime data lives in saved components (`DeathLocation`,
  `RespawnLocation`, `NameStyle`) or dedicated `ICharacterSaveState` / `ITickUndo` stores
  (`CharacterSectionStore`) rather than in `VariableStore`, which rejects the `sys.` and `rpg.` prefixes.
  `[Command]` can declare `PerSecond` and `WorksWhileDead`, and `ServerBuilder.SendEvent` gives an event its
  own audience. Movement stays an engine message, for prediction (E34-10). A module's client part has no
  audience or rate declaration of its own, and `ModuleEvent` only says "one player" or "the zone".
- **Systems that write what built-in systems write.** A module system cannot write `InventoryState` in
  the simulation phase: it has no order against the built-in inventory system, so startup fails. The
  sample uses the pre-simulation phase.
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
[game interface](/architecture/client/#game-interface).

**Scripts cannot be run yet.** A compiler and an API check exist in `CryBits.Content.Pipeline`, but no
program calls them, so files in `scripts/` do nothing. The spike showed that a compiled assembly can register every public static method
marked `[EventScript]` through the same builder, with the same duplicate errors as modules.

The API check prevents mistakes, not attacks. Only run projects you trust. Details are in
[ADR-074](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0074-three-levels-events-c-scripts-and-modules.md).
