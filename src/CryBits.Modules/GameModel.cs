using System.Collections.Immutable;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using CryBits.Content.Catalogs;

namespace CryBits.Modules;

/// <summary>Everything a game is made of. Immutable once built.</summary>
public sealed class GameModel
{
    private readonly ImmutableArray<(string Name, ushort Number, Action<IComponentVisitor, string, ushort> Visit)> _visitors;
    private readonly Dictionary<Type, object> _parts = [];
    private readonly Dictionary<Type, Action<DefinitionLoad, string>> _loaders;
    private readonly List<string> _warnings = [];

    internal GameModel(
        (string Name, Type Type, ushort Number)[] components,
        (string Name, Type Type, ushort Number)[] commands,
        (string Name, Type Type, ushort Number)[] events,
        (string Name, Type Type, ushort Number)[] definitions,
        ImmutableArray<(string, ushort, Action<IComponentVisitor, string, ushort>)> visitors,
        Dictionary<Type, Action<DefinitionLoad, string>> loaders)
    {
        _loaders = loaders;
        _definitionTypes = [.. definitions.OrderBy(d => d.Number).Select(d => (d.Name, d.Type))];
        Components = new NameTable("component", components);
        Commands = new NameTable("command", commands);
        Events = new NameTable("event", events);
        Definitions = new NameTable("definition", definitions);
        _visitors = visitors;
        ContractHash = Hash(components, commands, events, definitions);
    }

    private readonly ImmutableArray<(string Name, Type Type)> _definitionTypes;

    /// <summary>The components.</summary>
    public NameTable Components { get; }

    /// <summary>The commands.</summary>
    public NameTable Commands { get; }

    /// <summary>The events.</summary>
    public NameTable Events { get; }

    /// <summary>The content definitions.</summary>
    public NameTable Definitions { get; }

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
    /// Reads the definitions modules add from <c>definitions/&lt;name&gt;/*.json</c> under a game folder, one
    /// definition per file.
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

        return load.Complete();
    }

    /// <summary>A frozen server or client part.</summary>
    public TPart Part<TPart>()
        where TPart : class => _parts.TryGetValue(typeof(TPart), out var part)
        ? (TPart)part
        : throw new ModuleException($"This game has no {typeof(TPart).Name}: no module of that side was added.");

    internal void Attach(object part) => _parts.Add(part.GetType(), part);

    private static string Hash(params (string Name, Type Type, ushort Number)[][] tables)
    {
        var text = new StringBuilder();
        foreach (var table in tables)
        {
            foreach (var (name, type, number) in table)
            {
                text.Append(number).Append(' ').Append(name);
                foreach (var field in type
                    .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .OrderBy(f => f.MetadataToken))
                {
                    text.Append(' ').Append(field.FieldType.ToString());
                }

                text.Append('\n');
            }

            text.Append('\0');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
