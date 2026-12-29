using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Collections;

namespace CryBits.Contracts.Modules;

/// <summary>Everything a game is made of. Immutable once built.</summary>
public sealed class GameModel
{
    private readonly ImmutableArray<(
        string Name,
        ushort Number,
        Action<IComponentVisitor, string, ushort> Visit
    )> _visitors;
    private readonly Dictionary<Type, object> _parts = [];
    private readonly Dictionary<Type, Action<DefinitionLoad, string>> _loaders;
    private readonly List<string> _warnings = [];

    internal GameModel(
        (string Name, Type Type, ushort Number)[] components,
        (string Name, Type Type, ushort Number)[] commands,
        (string Name, Type Type, ushort Number)[] events,
        (string Name, Type Type, ushort Number)[] definitions,
        ImmutableArray<(string, ushort, Action<IComponentVisitor, string, ushort>)> visitors,
        Dictionary<Type, Action<DefinitionLoad, string>> loaders,
        Dictionary<Type, Action<IContractVisitor, string, ushort>> contracts,
        ContentVocabulary effects,
        ImmutableArray<EntityKindRule> entityKinds,
        ImmutableArray<ushort> saved,
        ImmutableArray<ushort> owned,
        ImmutableArray<ushort> shown,
        RefusalRegistry? refusals = null
    )
    {
        _commandVisitors = Visitors(commands, contracts);
        _eventVisitors = Visitors(events, contracts);
        SavedComponents = [.. saved.Order()];
        OwnerComponents = [.. owned.Order()];
        PublicComponents = [.. shown.Order()];
        _loaders = loaders;
        _definitionTypes = [.. definitions.OrderBy(d => d.Number).Select(d => (d.Name, d.Type))];
        EntityKinds = entityKinds;
        Components = new NameTable("component", components);
        Commands = new NameTable("command", commands);
        Events = new NameTable("event", events);
        Definitions = new NameTable("definition", definitions);
        Refusals = refusals ?? RefusalRegistry.Empty;
        _visitors = visitors;
        Effects = effects;
        Contract =
        [
            .. Describe(
                SavedComponents,
                OwnerComponents,
                PublicComponents,
                ("component", components),
                ("command", commands),
                ("event", events),
                ("definition", definitions)
            ),
            .. effects.Added(),
            .. Refusals.Entries.Select(entry => $"refusal {entry.Code} {entry.Name}"),
        ];
        ContractHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', Contract))));
    }

    private readonly ImmutableArray<(string Name, Type Type)> _definitionTypes;
    private readonly ImmutableArray<(string, ushort, Action<IContractVisitor, string, ushort>)> _commandVisitors;
    private readonly ImmutableArray<(string, ushort, Action<IContractVisitor, string, ushort>)> _eventVisitors;

    /// <summary>
    /// The entity kinds, in the order an entity is classified: a marker that another kind also requires comes
    /// last, so an entity with a marker of its own takes that kind.
    /// </summary>
    public ImmutableArray<EntityKindRule> EntityKinds { get; }

    /// <summary>The refusal reasons declared by the game's modules.</summary>
    public RefusalRegistry Refusals { get; }

    /// <summary>The components a spawn of <paramref name="kind"/> must carry, or an empty set.</summary>
    /// <param name="kind">The wire kind.</param>
    /// <returns>The required component numbers.</returns>
    public BitSet256 RequiredComponents(EntityKind kind)
    {
        for (var index = 0; index < EntityKinds.Length; index++)
        {
            if (EntityKinds[index].Kind == kind)
            {
                return EntityKinds[index].Required;
            }
        }

        return default;
    }

    /// <summary>The numbers of the components marked <c>Saved</c>, in ascending order.</summary>
    public ImmutableArray<ushort> SavedComponents { get; }

    /// <summary>The numbers of the components only their owner's client receives, in ascending order.</summary>
    public ImmutableArray<ushort> OwnerComponents { get; }

    /// <summary>The numbers of the components every client that sees the entity receives, in ascending order.</summary>
    public ImmutableArray<ushort> PublicComponents { get; }

    /// <summary>Visits every command with its type, in number order.</summary>
    public void VisitCommands(IContractVisitor visitor) => Visit(_commandVisitors, visitor);

    /// <summary>Visits every event with its type, in number order.</summary>
    public void VisitEvents(IContractVisitor visitor) => Visit(_eventVisitors, visitor);

    private static ImmutableArray<(string, ushort, Action<IContractVisitor, string, ushort>)> Visitors(
        (string Name, Type Type, ushort Number)[] entries,
        Dictionary<Type, Action<IContractVisitor, string, ushort>> contracts
    ) => [.. entries.OrderBy(e => e.Number).Select(e => (e.Name, e.Number, contracts[e.Type]))];

    private static void Visit(
        ImmutableArray<(string Name, ushort Number, Action<IContractVisitor, string, ushort> Visit)> visitors,
        IContractVisitor visitor
    )
    {
        ArgumentNullException.ThrowIfNull(visitor);
        foreach (var (name, number, visit) in visitors)
        {
            visit(visitor, name, number);
        }
    }

    /// <summary>The components.</summary>
    public NameTable Components { get; }

    /// <summary>The commands.</summary>
    public NameTable Commands { get; }

    /// <summary>The events.</summary>
    public NameTable Events { get; }

    /// <summary>The content definitions.</summary>
    public NameTable Definitions { get; }

    /// <summary>Every effect kind of the game: the engine's and the modules'.</summary>
    public ContentVocabulary Effects { get; }

    /// <summary>One line for each registration: kind, number, name, flags and every field. Same in equal builds.</summary>
    public ImmutableArray<string> Contract { get; }

    /// <summary>Changes when a name, a number or a field changes, so two programs can tell they differ.</summary>
    public string ContractHash { get; }

    /// <summary>Things that are allowed but probably mistakes. A program prints them at startup.</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>Records a warning. Called by the server and client parts while the game is built.</summary>
    public void Warn(string warning) => _warnings.Add(warning);

    /// <summary>Visits every component with its type, to build storage.</summary>
    public void VisitComponents(IComponentVisitor visitor)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        foreach (var (name, number, visit) in _visitors)
        {
            visit(visitor, name, number);
        }
    }

    /// <summary>
    /// Reads the definitions modules add: those the game bundle carries, or for content that carries none,
    /// <c>definitions/&lt;name&gt;/*.json</c> under the game folder, one definition per file.
    /// </summary>
    /// <param name="gameFolder">The folder that holds <c>definitions</c>.</param>
    /// <param name="content">The engine's definitions, which module definitions may refer to.</param>
    /// <returns>The engine's definitions plus the modules'.</returns>
    /// <exception cref="ModuleException">A file is wrong. The message lists every file, field and fix.</exception>
    public DefinitionSet LoadDefinitions(string gameFolder, DefinitionSet content)
    {
        ArgumentException.ThrowIfNullOrEmpty(gameFolder);
        ArgumentNullException.ThrowIfNull(content);
        var load = new DefinitionLoad(gameFolder, content);
        foreach (var (name, type) in _definitionTypes)
        {
            _loaders[type](load, name);
        }

        load.RefuseUnread(_definitionTypes.Select(definition => definition.Name));
        return load.Complete();
    }

    /// <summary>A frozen server or client part.</summary>
    public TPart Part<TPart>()
        where TPart : class =>
        _parts.TryGetValue(typeof(TPart), out var part)
            ? (TPart)part
            : throw new ModuleException($"This game has no {typeof(TPart).Name}: no module of that side was added.");

    /// <summary>The part of one side, or <see langword="null"/> when no module of that side was added.</summary>
    public TPart? FindPart<TPart>()
        where TPart : class => _parts.TryGetValue(typeof(TPart), out var part) ? (TPart)part : null;

    internal void Attach(object part) => _parts.Add(part.GetType(), part);

    private static ImmutableArray<string> Describe(
        ImmutableArray<ushort> saved,
        ImmutableArray<ushort> owned,
        ImmutableArray<ushort> shown,
        params (string Kind, (string Name, Type Type, ushort Number)[] Entries)[] tables
    )
    {
        var lines = ImmutableArray.CreateBuilder<string>();
        var text = new StringBuilder();
        foreach (var (kind, entries) in tables)
        {
            foreach (var (name, type, number) in entries)
            {
                text.Clear().Append(kind).Append(' ').Append(number).Append(' ').Append(name).Append(' ');

                // Definitions come from content files and may hold what the simulation must not.
                if (TypeShape.Describe(type, text) is { } field && kind != "definition")
                {
                    throw new ModuleException(
                        $"{kind} '{name}': field {field} is not an exact number. The server and the client must "
                            + "compute the same result on every machine, so use int or long (fixed point) instead."
                    );
                }

                if (kind == "component")
                {
                    if (saved.Contains(number))
                    {
                        text.Append(" saved");
                    }

                    if (owned.Contains(number))
                    {
                        text.Append(" owner");
                    }

                    if (shown.Contains(number))
                    {
                        text.Append(" everyone");
                    }

                    // Its bytes are the wire format, so its size is part of the contract.
                    if (owned.Contains(number) || shown.Contains(number))
                    {
                        var size = System.Runtime.CompilerServices.RuntimeHelpers.SizeOf(type.TypeHandle);
                        text.Append(" bytes ").Append(size.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    }
                }

                lines.Add(text.ToString());
            }
        }

        return lines.ToImmutable();
    }

    /// <summary>The first way another build of the game differs from this one, in words, or null when they match.</summary>
    /// <param name="theirs">The <see cref="Contract"/> of the other program.</param>
    public string? DescribeDifference(IReadOnlyList<string> theirs)
    {
        ArgumentNullException.ThrowIfNull(theirs);
        var mine = Contract.Except(theirs, StringComparer.Ordinal).FirstOrDefault();
        var other = theirs.Except(Contract, StringComparer.Ordinal).FirstOrDefault();
        return mine is null && other is null
            ? null
            : $"Update required. Here: {mine ?? "(nothing)"}. There: {other ?? "(nothing)"}.";
    }
}
