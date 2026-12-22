using System.Collections.Immutable;
using System.Reflection;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace ModuleSpike.Api;

/// <summary>The server part of a feature. Lives in the server package; clients never see it.</summary>
public interface IServerModule
{
    void Configure(ServerBuilder server);
}

/// <summary>Marks a public static method of a script as an event script.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class EventScriptAttribute(string name) : Attribute
{
    public string Name => name;
}

/// <summary>A tiny stand-in for the script API.</summary>
public sealed class EventContext(int level)
{
    public int Level => level;

    public string? Said { get; private set; }

    public string? Given { get; private set; }

    public void Say(string text) => Said = text;

    public void Give(string item) => Given = item;
}

public sealed class ServerBuilder : GamePartBuilder
{
    private readonly Dictionary<Type, (Func<ISystem> Create, string Module)> _systems = [];
    private readonly Dictionary<string, (Action<EventContext> Run, string Module)> _scripts = new(StringComparer.Ordinal);
    private GameBuilder _game = null!;

    public ServerBuilder AddSystem<TSystem>()
        where TSystem : ISystem, new()
    {
        if (!_systems.TryAdd(typeof(TSystem), (static () => new TSystem(), _game.CurrentModule)))
        {
            throw new ModuleException(
                $"{_game.CurrentModule}: system {typeof(TSystem).Name} is already added by {_systems[typeof(TSystem)].Module}.");
        }

        return this;
    }

    /// <summary>Registers every [EventScript] method of a compiled script assembly.</summary>
    public ServerBuilder AddScripts(Assembly scripts)
    {
        var methods = scripts.GetExportedTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .OrderBy(m => $"{m.DeclaringType!.FullName}.{m.Name}", StringComparer.Ordinal);
        foreach (var method in methods)
        {
            if (method.GetCustomAttribute<EventScriptAttribute>() is not { } script)
            {
                continue;
            }

            var where = $"{method.DeclaringType!.Name}.{method.Name}";
            var parameters = method.GetParameters();
            if (method.ReturnType != typeof(void) || parameters.Length != 1 || parameters[0].ParameterType != typeof(EventContext))
            {
                throw new ModuleException($"Script {where} must be 'static void {method.Name}(EventContext e)'.");
            }

            if (!_scripts.TryAdd(script.Name, (method.CreateDelegate<Action<EventContext>>(), where)))
            {
                throw new ModuleException($"{where}: script name '{script.Name}' is already used by {_scripts[script.Name].Module}.");
            }
        }

        return this;
    }

    public override object Complete(GameModel model)
    {
        var server = new ServerModel(
            model,
            [.. _systems.OrderBy(s => s.Key.FullName, StringComparer.Ordinal).Select(s => s.Value.Create)],
            _scripts.ToDictionary(s => s.Key, s => s.Value.Run, StringComparer.Ordinal));
        try
        {
            // Fails at startup, not on the first zone.
            _ = server.CreateSystems(model.CreateWorld());
        }
        catch (SystemGraphException error)
        {
            var owners = _systems.Where(s => error.Message.Contains(s.Key.Name, StringComparison.Ordinal))
                .Select(s => s.Value.Module).Distinct().Order(StringComparer.Ordinal);
            throw new ModuleException($"{string.Join(", ", owners)}: {error.Message}", error);
        }

        return server;
    }

    internal static ServerBuilder For(GameBuilder game)
    {
        var server = game.Part<ServerBuilder>();
        server._game = game;
        return server;
    }
}

public sealed class ServerModel(
    GameModel game,
    ImmutableArray<Func<ISystem>> systems,
    IReadOnlyDictionary<string, Action<EventContext>> scripts)
{
    public GameModel Game => game;

    public IReadOnlyDictionary<string, Action<EventContext>> Scripts => scripts;

    /// <summary>Fresh system instances and their order, one set per zone world.</summary>
    public SystemGraph CreateSystems(World world) =>
        SystemGraph.Build(world.Components, systems.Select(create => SystemDescriptor.FromInstance(create())));
}

public static class ServerExtensions
{
    public static GameBuilder AddServer<TModule>(this GameBuilder game)
        where TModule : IServerModule, new()
    {
        var server = ServerBuilder.For(game);
        return game.Configure(typeof(TModule), () => new TModule().Configure(server));
    }

    public static GameBuilder AddScripts(this GameBuilder game, Assembly scripts)
    {
        ServerBuilder.For(game).AddScripts(scripts);
        return game;
    }

    public static ServerModel Server(this GameModel model) => model.Part<ServerModel>();
}
